using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpcUaDriver.Configuration;

/// <summary>
/// Reads and validates the driver's two JSON files: the configuration file and one file per station.
/// If anything is wrong, it throws <see cref="DriverConfigException"/> with the list of errors.
/// </summary>
public static partial class ConfigLoader
{
    /// <summary>Format version understood by this version of the driver.</summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>Accepted security policies (deprecated ones, such as Basic256, are rejected).</summary>
    public static readonly IReadOnlyList<string> KnownSecurityPolicies =
        ["None", "Basic256Sha256", "Aes128_Sha256_RsaOaep", "Aes256_Sha256_RsaPss"];

    // JSON reader options:
    // - camelCase in the file ("endpointUrl"), PascalCase in C# (EndpointUrl).
    // - Enums are written as text ("SignAndEncrypt"), not as numbers.
    // - Comments and trailing commas are allowed, which helps when editing by hand.
    // - An unknown field is an error, so typos such as "endpointUlr" are caught.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    public static DriverConfig LoadDriverConfig(string path) =>
        ParseDriverConfig(ReadFile(path), path);

    public static StationDefinition LoadStation(string path) =>
        ParseStation(ReadFile(path), path);

    public static DriverConfig ParseDriverConfig(string json, string source = "json")
    {
        var config = Deserialize<DriverConfig>(json, source);
        var errors = ValidateDriverConfig(config);
        if (errors.Count > 0)
            throw new DriverConfigException(source, errors);
        return config;
    }

    public static StationDefinition ParseStation(string json, string source = "json")
    {
        var station = Deserialize<StationDefinition>(json, source);
        var errors = ValidateStation(station);
        if (errors.Count > 0)
            throw new DriverConfigException(source, errors);
        return station;
    }

    private static string ReadFile(string path)
    {
        if (!File.Exists(path))
            throw new DriverConfigException(path, [$"File '{path}' does not exist."]);
        return File.ReadAllText(path);
    }

    private static T Deserialize<T>(string json, string source) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                   ?? throw new DriverConfigException(source, ["The JSON is empty (null)."]);
        }
        catch (JsonException ex)
        {
            throw new DriverConfigException(source, [$"Malformed JSON: {ex.Message}"], ex);
        }
    }

    private static List<string> ValidateDriverConfig(DriverConfig c)
    {
        var errors = new List<string>();

        if (c.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"schemaVersion {c.SchemaVersion} is not supported; expected {SupportedSchemaVersion}.");

        if (string.IsNullOrWhiteSpace(c.EndpointUrl))
            errors.Add("endpointUrl is required.");
        else if (!Uri.TryCreate(c.EndpointUrl, UriKind.Absolute, out var uri) || uri.Scheme != "opc.tcp")
            errors.Add($"endpointUrl '{c.EndpointUrl}' is not valid; it must start with opc.tcp://");

        if (string.IsNullOrWhiteSpace(c.ApplicationName))
            errors.Add("applicationName must not be empty.");

        // A section set to null in the JSON ("security": null) is treated as an error.
        if (c.Security is null) errors.Add("security is required.");
        else ValidateSecurity(c.Security, errors);

        if (c.Authentication is null) errors.Add("authentication is required.");
        else ValidateAuthentication(c.Authentication, errors);

        if (c.Timeouts is null) errors.Add("timeouts is required.");
        else
        {
            RequirePositive(c.Timeouts.SessionTimeoutMs, "timeouts.sessionTimeoutMs", errors);
            RequirePositive(c.Timeouts.OperationTimeoutMs, "timeouts.operationTimeoutMs", errors);
            RequirePositive(c.Timeouts.KeepAliveIntervalMs, "timeouts.keepAliveIntervalMs", errors);
        }

        if (c.Reconnect is null) errors.Add("reconnect is required.");
        else
        {
            RequirePositive(c.Reconnect.InitialDelayMs, "reconnect.initialDelayMs", errors);
            RequirePositive(c.Reconnect.MaxDelayMs, "reconnect.maxDelayMs", errors);
            if (c.Reconnect.MaxDelayMs < c.Reconnect.InitialDelayMs)
                errors.Add("reconnect.maxDelayMs must be greater than or equal to reconnect.initialDelayMs.");
        }

        return errors;
    }

    private static void ValidateSecurity(SecurityOptions s, List<string> errors)
    {
        if (!KnownSecurityPolicies.Contains(s.SecurityPolicy))
        {
            errors.Add($"security.securityPolicy '{s.SecurityPolicy}' is not valid. Allowed values: {string.Join(", ", KnownSecurityPolicies)}.");
            return;
        }

        // Mode and policy go together: no security means no policy, and security needs a policy.
        var policyIsNone = s.SecurityPolicy == "None";
        if (s.SecurityMode == MessageSecurity.None && !policyIsNone)
            errors.Add("When security.securityMode is None, securityPolicy must be None.");
        if (s.SecurityMode != MessageSecurity.None && policyIsNone)
            errors.Add($"When security.securityMode is {s.SecurityMode}, securityPolicy cannot be None.");

        if (string.IsNullOrWhiteSpace(s.CertificateStorePath))
            errors.Add("security.certificateStorePath must not be empty.");
    }

    private static void ValidateAuthentication(AuthenticationOptions a, List<string> errors)
    {
        if (a.Type != AuthenticationType.UserName)
            return;
        if (string.IsNullOrWhiteSpace(a.UserName))
            errors.Add("authentication.userName is required when type is UserName.");
        if (string.IsNullOrWhiteSpace(a.PasswordEncrypted))
            errors.Add("authentication.passwordEncrypted is required when type is UserName.");
    }

    private static List<string> ValidateStation(StationDefinition s)
    {
        var errors = new List<string>();

        if (s.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"schemaVersion {s.SchemaVersion} is not supported; expected {SupportedSchemaVersion}.");

        if (string.IsNullOrWhiteSpace(s.StationId))
            errors.Add("stationId is required.");

        if (s.Variables is null || s.Variables.Count == 0)
        {
            errors.Add("variables must contain at least one variable.");
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < s.Variables.Count; i++)
        {
            var v = s.Variables[i];
            var where = $"variables[{i}]";
            if (v is null)
            {
                errors.Add($"{where} is empty (null).");
                continue;
            }

            if (string.IsNullOrWhiteSpace(v.Name))
                errors.Add($"{where}.name is required.");
            else if (!seen.Add(v.Name))
                errors.Add($"{where}.name '{v.Name}' is duplicated.");

            if (string.IsNullOrWhiteSpace(v.NodeId))
                errors.Add($"{where}.nodeId is required.");
            else if (!NodeIdPattern().IsMatch(v.NodeId))
                errors.Add($"{where}.nodeId '{v.NodeId}' is not a valid NodeId format (examples: ns=2;s=Level, ns=2;i=1042).");
        }

        return errors;
    }

    private static void RequirePositive(int value, string name, List<string> errors)
    {
        if (value <= 0)
            errors.Add($"{name} must be greater than 0.");
    }

    // NodeId text format: optional namespace (ns=2; or nsu=http://...;)
    // followed by a numeric (i=), string (s=), GUID (g=) or opaque (b=) identifier.
    [GeneratedRegex(@"^(ns=\d+;|nsu=[^;]+;)?(i=\d+|s=.+|g=[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}|b=.+)$")]
    private static partial Regex NodeIdPattern();
}
