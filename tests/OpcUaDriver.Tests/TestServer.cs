using System.Net;
using System.Net.Sockets;
using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;

namespace OpcUaDriver.Tests;

/// <summary>
/// A real OPC UA server that runs inside the test process, so the driver can be tested
/// end to end without Prosys or any other external server (also on GitHub Actions).
/// It only has the standard address space, e.g. Server_ServerStatus_CurrentTime (ns=0;i=2258).
/// xUnit creates it once for all tests in a class that uses IClassFixture&lt;TestServer&gt;.
/// </summary>
public sealed class TestServer : IAsyncLifetime
{
    private readonly string _pki = Path.Combine(Path.GetTempPath(), "opcua-driver-tests", Guid.NewGuid().ToString("N"));
    private ApplicationInstance? _application;

    public string EndpointUrl { get; private set; } = "";

    public async Task InitializeAsync()
    {
        var port = GetFreePort();
        EndpointUrl = $"opc.tcp://localhost:{port}/TestServer";

        var telemetry = DefaultTelemetry.Create(_ => { });
        var config = new ApplicationConfiguration(telemetry)
        {
            ApplicationName = "OpcUaDriverTestServer",
            ApplicationUri = $"urn:{Utils.GetHostName()}:OpcUaDriverTestServer",
            ApplicationType = ApplicationType.Server,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(_pki, "own"),
                    SubjectName = "CN=OpcUaDriverTestServer"
                },
                TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pki, "issuer") },
                TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pki, "trusted") },
                RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pki, "rejected") },
                AutoAcceptUntrustedCertificates = true
            },
            TransportConfigurations = [],
            TransportQuotas = new TransportQuotas { OperationTimeout = 15_000 },
            ServerConfiguration = new ServerConfiguration
            {
                BaseAddresses = [EndpointUrl],
                SecurityPolicies =
                [
                    new ServerSecurityPolicy { SecurityMode = MessageSecurityMode.None, SecurityPolicyUri = SecurityPolicies.None }
                ],
                UserTokenPolicies = [new UserTokenPolicy(UserTokenType.Anonymous)]
            }
        };
        await config.ValidateAsync(ApplicationType.Server);

        _application = new ApplicationInstance(config, telemetry);
        await _application.CheckApplicationInstanceCertificatesAsync(true, null);
        await _application.StartAsync(new StandardServer());
    }

    public async Task DisposeAsync()
    {
        if (_application is not null)
            await _application.StopAsync();
        try { Directory.Delete(_pki, recursive: true); } catch { /* temp folder, ignore */ }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
