using Opc.Ua;
using OpcUaDriver.Configuration;

namespace OpcUaDriver.Internal;

/// <summary>
/// Small conversions between our types and the OPC Foundation types.
/// They have no side effects, so they are easy to unit test.
/// </summary>
internal static class OpcUaMapping
{
    public static MessageSecurityMode ToMessageSecurityMode(MessageSecurity mode) => mode switch
    {
        MessageSecurity.None => MessageSecurityMode.None,
        MessageSecurity.Sign => MessageSecurityMode.Sign,
        MessageSecurity.SignAndEncrypt => MessageSecurityMode.SignAndEncrypt,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    /// <summary>"Basic256Sha256" becomes "http://opcfoundation.org/UA/SecurityPolicy#Basic256Sha256".</summary>
    public static string ToSecurityPolicyUri(string policyName) =>
        SecurityPolicies.BaseUri + policyName;

    public static Quality ToQuality(StatusCode status)
    {
        if (StatusCode.IsGood(status)) return Quality.Good;
        if (StatusCode.IsUncertain(status)) return Quality.Uncertain;
        return Quality.Bad;
    }

    /// <summary>
    /// Name of the status code, for example "BadNodeIdUnknown".
    /// StatusCode.SymbolicId is not reliable (it is lost when the value arrives from the server),
    /// so we look the name up in the official table using only the code bits.
    /// </summary>
    public static string ToStatusName(StatusCode status)
    {
        var name = StatusCodes.GetBrowseName(status.CodeBits);
        return string.IsNullOrEmpty(name) ? $"0x{status.Code:X8}" : name;
    }

    /// <summary>OPC UA uses DateTime.MinValue for "no timestamp"; we use null.</summary>
    public static DateTime? ToTimestamp(DateTime value) =>
        value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>
    /// Servers often report their endpoints with a host name the client cannot resolve
    /// (for example the bare machine name). We keep the path and port from the server
    /// but use the host from our own configuration, which we know is reachable.
    /// </summary>
    public static string UseConfiguredHost(string serverEndpointUrl, string configuredEndpointUrl)
    {
        var server = new UriBuilder(serverEndpointUrl);
        var configured = new Uri(configuredEndpointUrl);
        server.Host = configured.Host;
        return server.Uri.ToString();
    }

    /// <summary>
    /// Picks the server endpoint that matches the security mode and policy from the configuration.
    /// Returns null if the server offers no such endpoint.
    /// </summary>
    public static EndpointDescription? SelectEndpoint(
        IEnumerable<EndpointDescription> endpoints, SecurityOptions security)
    {
        var mode = ToMessageSecurityMode(security.SecurityMode);
        var policyUri = ToSecurityPolicyUri(security.SecurityPolicy);

        return endpoints
            .Where(e => e.EndpointUrl.StartsWith("opc.tcp://", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(e => e.SecurityMode == mode && e.SecurityPolicyUri == policyUri);
    }

    /// <summary>
    /// Splits a list into chunks of at most <paramref name="size"/> items (0 = no limit).
    /// An empty list gives no chunks: the server rejects an empty request with BadNothingToDo.
    /// </summary>
    public static IEnumerable<List<T>> Chunk<T>(IReadOnlyList<T> items, uint size)
    {
        if (items.Count == 0)
            yield break;

        if (size == 0 || items.Count <= size)
        {
            yield return items.ToList();
            yield break;
        }

        for (var i = 0; i < items.Count; i += (int)size)
            yield return items.Skip(i).Take((int)size).ToList();
    }
}
