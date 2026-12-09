using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using OpcUaDriver.Configuration;

namespace OpcUaDriver.Internal;

/// <summary>
/// Implementation of <see cref="IOpcUaDriver"/> on top of the OPC Foundation .NET library.
/// The application never sees this class directly; it uses the interface.
/// </summary>
internal sealed class OpcUaClientDriver : IOpcUaDriver
{
    private readonly DriverConfig _config;
    private readonly ILogger _logger;
    private readonly ITelemetryContext _telemetry;

    // Only one Connect or Disconnect at a time.
    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    private ISession? _session;
    private DriverState _state = DriverState.Disconnected;

    // Reconnection: the OPC Foundation helper retries in the background, waiting longer after
    // each failure (up to reconnect.maxDelayMs). _reconnectLock protects these two fields,
    // because keep-alive events arrive on background threads.
    private readonly Lock _reconnectLock = new();
    private SessionReconnectHandler? _reconnectHandler;

    public OpcUaClientDriver(DriverConfig config, ILoggerFactory loggerFactory)
    {
        _config = config;
        _logger = loggerFactory.CreateLogger<OpcUaClientDriver>();
        _telemetry = new DriverTelemetry(loggerFactory);
    }

    public DriverState State => _state;

    public event EventHandler<DriverState>? StateChanged;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await _connectionLock.WaitAsync(ct);
        try
        {
            // Already connected (or reconnecting by itself): nothing to do.
            if (_session is not null && _state is DriverState.Connected or DriverState.Reconnecting)
                return;

            // A session left over from a lost connection (with reconnect disabled) is thrown away.
            ReleaseSession();

            SetState(DriverState.Connecting);
            _logger.LogInformation("Connecting to {Endpoint}", _config.EndpointUrl);

            var appConfig = await CreateApplicationConfigurationAsync(ct);
            var endpoint = await SelectEndpointAsync(appConfig, ct);
            var identity = CreateUserIdentity();

            var session = await new DefaultSessionFactory(_telemetry).CreateAsync(
                appConfig,
                endpoint,
                updateBeforeConnect: false,
                checkDomain: false,
                sessionName: _config.ApplicationName,
                sessionTimeout: (uint)_config.Timeouts.SessionTimeoutMs,
                identity: identity,
                preferredLocales: null,
                ct: ct);

            // The keep-alive pings the server every few seconds and tells us if the connection is lost.
            session.KeepAliveInterval = _config.Timeouts.KeepAliveIntervalMs;
            session.KeepAlive += OnKeepAlive;

            _session = session;
            SetState(DriverState.Connected);
            _logger.LogInformation("Connected to {Endpoint} ({Mode}, {Policy})",
                endpoint.EndpointUrl, _config.Security.SecurityMode, _config.Security.SecurityPolicy);
        }
        catch
        {
            SetState(DriverState.Disconnected);
            throw;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await _connectionLock.WaitAsync(ct);
        try
        {
            StopReconnecting();
            if (_session is null)
                return;

            _session.KeepAlive -= OnKeepAlive;
            try
            {
                await _session.CloseAsync(ct);
            }
            catch (Exception ex)
            {
                // The server may already be gone. We are disconnecting anyway.
                _logger.LogWarning(ex, "Error while closing the session");
            }

            ReleaseSession();
            SetState(DriverState.Disconnected);
            _logger.LogInformation("Disconnected");
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task<StationReadResult> ReadStationAsync(StationDefinition station, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(station);

        var session = _session;
        if (session is null || _state != DriverState.Connected)
            throw new DriverNotConnectedException(_state);

        var readAt = DateTime.UtcNow;
        var results = new VariableValue?[station.Variables.Count];

        // 1. Turn each NodeId text into an OPC UA NodeId. A NodeId that cannot be
        //    parsed is marked Bad here and is not sent to the server.
        var toRead = new List<(int Index, ReadValueId Request)>();
        for (var i = 0; i < station.Variables.Count; i++)
        {
            var variable = station.Variables[i];
            try
            {
                var nodeId = ExpandedNodeId.ToNodeId(ExpandedNodeId.Parse(variable.NodeId), session.NamespaceUris);
                if (nodeId is null)
                    throw new ServiceResultException(StatusCodes.BadNodeIdUnknown);
                toRead.Add((i, new ReadValueId { NodeId = nodeId, AttributeId = Attributes.Value }));
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Station {Station}: NodeId '{NodeId}' is not valid: {Error}",
                    station.StationId, variable.NodeId, ex.Message);
                results[i] = BadValue(variable, StatusCodes.BadNodeIdInvalid);
            }
        }

        // 2. Send the reads. Some servers limit how many nodes fit in one request
        //    (MaxNodesPerRead), so we split the list if needed.
        var maxPerRead = session.OperationLimits?.MaxNodesPerRead ?? 0;
        foreach (var chunk in OpcUaMapping.Chunk(toRead, maxPerRead))
        {
            var request = new ReadValueIdCollection(chunk.Select(c => c.Request));
            var response = await session.ReadAsync(
                requestHeader: null,
                maxAge: 0,
                timestampsToReturn: TimestampsToReturn.Both,
                nodesToRead: request,
                ct: ct);

            // 3. Turn each OPC UA DataValue into our VariableValue.
            for (var j = 0; j < chunk.Count; j++)
            {
                var index = chunk[j].Index;
                var variable = station.Variables[index];
                var dataValue = j < response.Results.Count ? response.Results[j] : null;
                results[index] = dataValue is null
                    ? BadValue(variable, StatusCodes.BadUnexpectedError)
                    : new VariableValue(
                        variable.Name,
                        variable.NodeId,
                        dataValue.Value,
                        OpcUaMapping.ToTimestamp(dataValue.SourceTimestamp),
                        OpcUaMapping.ToTimestamp(dataValue.ServerTimestamp),
                        OpcUaMapping.ToQuality(dataValue.StatusCode),
                        OpcUaMapping.ToStatusName(dataValue.StatusCode));
            }
        }

        return new StationReadResult(station.StationId, readAt, results.Select(r => r!).ToList());
    }

    public async Task<BrowseNode> BrowseAsync(string? startNodeId = null, int maxDepth = 3, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDepth);

        var session = _session;
        if (session is null || _state != DriverState.Connected)
            throw new DriverNotConnectedException(_state);

        NodeId start;
        try
        {
            start = startNodeId is null
                ? ObjectIds.ObjectsFolder
                : ExpandedNodeId.ToNodeId(ExpandedNodeId.Parse(startNodeId), session.NamespaceUris)
                  ?? throw new ArgumentException($"Unknown namespace in '{startNodeId}'.");
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException($"'{startNodeId}' is not a valid NodeId.", nameof(startNodeId), ex);
        }

        _logger.LogInformation("Browsing from {Start}, max depth {Depth}", start, maxDepth);
        return await new NodeBrowser(session, _logger).BrowseAsync(start, maxDepth, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _connectionLock.Dispose();
    }

    private static VariableValue BadValue(VariableDefinition variable, StatusCode status) =>
        new(variable.Name, variable.NodeId, null, null, null, Quality.Bad, OpcUaMapping.ToStatusName(status));

    private void SetState(DriverState state)
    {
        if (_state == state)
            return;
        _state = state;
        StateChanged?.Invoke(this, state);
    }

    /// <summary>
    /// Called by the OPC Foundation library after every keep-alive. A bad status means
    /// the connection is lost: we start reconnecting (or report the loss if reconnect is disabled).
    /// </summary>
    private void OnKeepAlive(ISession session, KeepAliveEventArgs e)
    {
        if (ServiceResult.IsGood(e.Status))
            return;

        lock (_reconnectLock)
        {
            if (!ReferenceEquals(session, _session) || _reconnectHandler is not null)
                return; // an old session, or already reconnecting

            if (!_config.Reconnect.Enabled)
            {
                _logger.LogWarning("Keep-alive failed: {Status}. Connection lost; reconnect is disabled.", e.Status);
                SetState(DriverState.Disconnected);
                return;
            }

            _logger.LogWarning("Keep-alive failed: {Status}. Reconnecting...", e.Status);
            SetState(DriverState.Reconnecting);

            _reconnectHandler = new SessionReconnectHandler(_telemetry, reconnectAbort: false, maxReconnectPeriod: _config.Reconnect.MaxDelayMs);
            _reconnectHandler.BeginReconnect(session, _config.Reconnect.InitialDelayMs, OnReconnectComplete);
        }
    }

    /// <summary>Called by the reconnect helper when the connection is back.</summary>
    private void OnReconnectComplete(object? sender, EventArgs e)
    {
        lock (_reconnectLock)
        {
            if (!ReferenceEquals(sender, _reconnectHandler))
                return; // a reconnect that was cancelled by DisconnectAsync

            // If the server forgot our session (for example after a restart), the helper
            // created a new one. Then we swap the old session for the new one.
            var newSession = _reconnectHandler!.Session;
            if (newSession is not null && !ReferenceEquals(newSession, _session))
            {
                if (_session is not null)
                {
                    _session.KeepAlive -= OnKeepAlive;
                    _session.Dispose();
                }

                newSession.KeepAlive += OnKeepAlive;
                _session = newSession;
            }

            _reconnectHandler.Dispose();
            _reconnectHandler = null;
        }

        _logger.LogInformation("Reconnected to {Endpoint}", _config.EndpointUrl);
        SetState(DriverState.Connected);
    }

    private void StopReconnecting()
    {
        lock (_reconnectLock)
        {
            if (_reconnectHandler is null)
                return;
            _reconnectHandler.CancelReconnect();
            _reconnectHandler.Dispose();
            _reconnectHandler = null;
        }
    }

    private void ReleaseSession()
    {
        if (_session is null)
            return;
        _session.KeepAlive -= OnKeepAlive;
        _session.Dispose();
        _session = null;
    }

    /// <summary>
    /// Builds the OPC Foundation configuration from our JSON configuration.
    /// Certificates live in folders under certificateStorePath, so it works on Windows and Linux.
    /// </summary>
    private async Task<ApplicationConfiguration> CreateApplicationConfigurationAsync(CancellationToken ct)
    {
        var pki = Path.GetFullPath(_config.Security.CertificateStorePath);
        var appName = _config.ApplicationName;

        var appConfig = new ApplicationConfiguration(_telemetry)
        {
            ApplicationName = appName,
            ApplicationUri = $"urn:{Utils.GetHostName()}:{appName}",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "own"),
                    SubjectName = $"CN={appName}, DC={Utils.GetHostName()}"
                },
                TrustedIssuerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "issuer")
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "trusted")
                },
                RejectedCertificateStore = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "rejected")
                },
                AutoAcceptUntrustedCertificates = _config.Security.AutoAcceptUntrustedCertificates
            },
            TransportConfigurations = [],
            TransportQuotas = new TransportQuotas { OperationTimeout = _config.Timeouts.OperationTimeoutMs },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = _config.Timeouts.SessionTimeoutMs }
        };

        await appConfig.ValidateAsync(ApplicationType.Client, ct);

        // With security, the driver needs its own certificate. The first time, it is created
        // in pki/own. The server must trust it (in Prosys: Certificates tab, "Trust").
        if (_config.Security.SecurityMode != MessageSecurity.None)
        {
            var app = new ApplicationInstance(appConfig, _telemetry);
            var ok = await app.CheckApplicationInstanceCertificatesAsync(silent: true, lifeTimeInMonths: null, ct: ct);
            if (!ok)
                throw new InvalidOperationException("Could not create or load the application certificate.");
        }

        return appConfig;
    }

    /// <summary>Asks the server for its endpoints and picks the one that matches our security settings.</summary>
    private async Task<ConfiguredEndpoint> SelectEndpointAsync(ApplicationConfiguration appConfig, CancellationToken ct)
    {
        EndpointDescriptionCollection endpoints;
        using (var discovery = await DiscoveryClient.CreateAsync(
                   appConfig, new Uri(_config.EndpointUrl), DiagnosticsMasks.None, ct))
        {
            endpoints = await discovery.GetEndpointsAsync(null, ct);
        }

        var selected = OpcUaMapping.SelectEndpoint(endpoints, _config.Security)
            ?? throw new InvalidOperationException(
                $"The server does not offer securityMode {_config.Security.SecurityMode} with securityPolicy " +
                $"{_config.Security.SecurityPolicy}. It offers: " +
                string.Join(", ", endpoints.Select(e => $"{e.SecurityMode}/{e.SecurityPolicyUri.Split('#').Last()}")));

        selected.EndpointUrl = OpcUaMapping.UseConfiguredHost(selected.EndpointUrl, _config.EndpointUrl);

        var endpointConfiguration = EndpointConfiguration.Create(appConfig);
        endpointConfiguration.OperationTimeout = _config.Timeouts.OperationTimeoutMs;
        return new ConfiguredEndpoint(null, selected, endpointConfiguration);
    }

    private IUserIdentity CreateUserIdentity() => _config.Authentication.Type switch
    {
        AuthenticationType.Anonymous => new UserIdentity(),
        // Decrypting passwordEncrypted (ASP.NET Core Data Protection) comes in a later version.
        AuthenticationType.UserName => throw new NotSupportedException(
            "UserName authentication is not implemented yet. Use Anonymous for now."),
        _ => throw new ArgumentOutOfRangeException()
    };

    /// <summary>Lets the OPC Foundation library log through the application's ILoggerFactory.</summary>
    private sealed class DriverTelemetry(ILoggerFactory loggerFactory) : TelemetryContextBase(loggerFactory);
}
