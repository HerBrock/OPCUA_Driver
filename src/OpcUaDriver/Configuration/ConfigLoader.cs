using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpcUaDriver.Configuration;

/// <summary>
/// Lee y valida los dos JSON del driver: el de configuración y el de cada estación.
/// Si algo está mal, lanza <see cref="DriverConfigException"/> con la lista de errores.
/// </summary>
public static partial class ConfigLoader
{
    /// <summary>Versión de formato que entiende esta versión del driver.</summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>Políticas de seguridad aceptadas (las obsoletas, como Basic256, no se admiten).</summary>
    public static readonly IReadOnlyList<string> KnownSecurityPolicies =
        ["None", "Basic256Sha256", "Aes128_Sha256_RsaOaep", "Aes256_Sha256_RsaPss"];

    // Opciones del lector JSON:
    // - camelCase en el fichero ("endpointUrl") y PascalCase en C# (EndpointUrl).
    // - Los enums se escriben como texto ("SignAndEncrypt"), no como números.
    // - Se permiten comentarios y comas finales, que son cómodos al editar a mano.
    // - Un campo desconocido es un error: así se detectan erratas como "endpointUlr".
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
            throw new DriverConfigException(path, [$"No existe el fichero '{path}'."]);
        return File.ReadAllText(path);
    }

    private static T Deserialize<T>(string json, string source) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                   ?? throw new DriverConfigException(source, ["El JSON está vacío (null)."]);
        }
        catch (JsonException ex)
        {
            throw new DriverConfigException(source, [$"JSON mal formado: {ex.Message}"], ex);
        }
    }

    private static List<string> ValidateDriverConfig(DriverConfig c)
    {
        var errors = new List<string>();

        if (c.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"schemaVersion {c.SchemaVersion} no soportada; se esperaba {SupportedSchemaVersion}.");

        if (string.IsNullOrWhiteSpace(c.EndpointUrl))
            errors.Add("endpointUrl es obligatorio.");
        else if (!Uri.TryCreate(c.EndpointUrl, UriKind.Absolute, out var uri) || uri.Scheme != "opc.tcp")
            errors.Add($"endpointUrl '{c.EndpointUrl}' no es válido; debe empezar por opc.tcp://");

        if (string.IsNullOrWhiteSpace(c.ApplicationName))
            errors.Add("applicationName no puede estar vacío.");

        // Una sección puesta a null en el JSON ("security": null) se trata como error.
        if (c.Security is null) errors.Add("security es obligatorio.");
        else ValidateSecurity(c.Security, errors);

        if (c.Authentication is null) errors.Add("authentication es obligatorio.");
        else ValidateAuthentication(c.Authentication, errors);

        if (c.Timeouts is null) errors.Add("timeouts es obligatorio.");
        else
        {
            RequirePositive(c.Timeouts.SessionTimeoutMs, "timeouts.sessionTimeoutMs", errors);
            RequirePositive(c.Timeouts.OperationTimeoutMs, "timeouts.operationTimeoutMs", errors);
            RequirePositive(c.Timeouts.KeepAliveIntervalMs, "timeouts.keepAliveIntervalMs", errors);
        }

        if (c.Reconnect is null) errors.Add("reconnect es obligatorio.");
        else
        {
            RequirePositive(c.Reconnect.InitialDelayMs, "reconnect.initialDelayMs", errors);
            RequirePositive(c.Reconnect.MaxDelayMs, "reconnect.maxDelayMs", errors);
            if (c.Reconnect.MaxDelayMs < c.Reconnect.InitialDelayMs)
                errors.Add("reconnect.maxDelayMs debe ser mayor o igual que reconnect.initialDelayMs.");
        }

        return errors;
    }

    private static void ValidateSecurity(SecurityOptions s, List<string> errors)
    {
        if (!KnownSecurityPolicies.Contains(s.SecurityPolicy))
        {
            errors.Add($"security.securityPolicy '{s.SecurityPolicy}' no es válida. Valores: {string.Join(", ", KnownSecurityPolicies)}.");
            return;
        }

        // Modo y política van de la mano: sin seguridad no hay política, y con seguridad hace falta una.
        var policyIsNone = s.SecurityPolicy == "None";
        if (s.SecurityMode == MessageSecurity.None && !policyIsNone)
            errors.Add("Con security.securityMode None, securityPolicy debe ser None.");
        if (s.SecurityMode != MessageSecurity.None && policyIsNone)
            errors.Add($"Con security.securityMode {s.SecurityMode}, securityPolicy no puede ser None.");

        if (string.IsNullOrWhiteSpace(s.CertificateStorePath))
            errors.Add("security.certificateStorePath no puede estar vacío.");
    }

    private static void ValidateAuthentication(AuthenticationOptions a, List<string> errors)
    {
        if (a.Type != AuthenticationType.UserName)
            return;
        if (string.IsNullOrWhiteSpace(a.UserName))
            errors.Add("authentication.userName es obligatorio cuando type es UserName.");
        if (string.IsNullOrWhiteSpace(a.PasswordEncrypted))
            errors.Add("authentication.passwordEncrypted es obligatorio cuando type es UserName.");
    }

    private static List<string> ValidateStation(StationDefinition s)
    {
        var errors = new List<string>();

        if (s.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"schemaVersion {s.SchemaVersion} no soportada; se esperaba {SupportedSchemaVersion}.");

        if (string.IsNullOrWhiteSpace(s.StationId))
            errors.Add("stationId es obligatorio.");

        if (s.Variables is null || s.Variables.Count == 0)
        {
            errors.Add("variables debe tener al menos una variable.");
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < s.Variables.Count; i++)
        {
            var v = s.Variables[i];
            var where = $"variables[{i}]";
            if (v is null)
            {
                errors.Add($"{where} está vacía (null).");
                continue;
            }

            if (string.IsNullOrWhiteSpace(v.Name))
                errors.Add($"{where}.name es obligatorio.");
            else if (!seen.Add(v.Name))
                errors.Add($"{where}.name '{v.Name}' está repetido.");

            if (string.IsNullOrWhiteSpace(v.NodeId))
                errors.Add($"{where}.nodeId es obligatorio.");
            else if (!NodeIdPattern().IsMatch(v.NodeId))
                errors.Add($"{where}.nodeId '{v.NodeId}' no tiene formato de NodeId (ejemplos: ns=2;s=Nivel, ns=2;i=1042).");
        }

        return errors;
    }

    private static void RequirePositive(int value, string name, List<string> errors)
    {
        if (value <= 0)
            errors.Add($"{name} debe ser mayor que 0.");
    }

    // Formato de NodeId en texto: espacio de nombres opcional (ns=2; o nsu=http://...;)
    // y un identificador numérico (i=), de texto (s=), GUID (g=) u opaco (b=).
    [GeneratedRegex(@"^(ns=\d+;|nsu=[^;]+;)?(i=\d+|s=.+|g=[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}|b=.+)$")]
    private static partial Regex NodeIdPattern();
}
