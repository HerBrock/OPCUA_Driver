namespace OpcUaDriver.Configuration;

/// <summary>
/// Configuración de la comunicación con el servidor OPC UA.
/// La escribe la aplicación en un JSON y el driver la lee con <see cref="ConfigLoader"/>.
/// </summary>
public sealed class DriverConfig
{
    /// <summary>Versión del formato del JSON. Permite cambiar el formato en el futuro sin romper ficheros antiguos.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Dirección del servidor, por ejemplo <c>opc.tcp://192.168.1.50:4840</c>.</summary>
    public string EndpointUrl { get; set; } = "";

    /// <summary>Nombre con el que el driver se presenta ante el servidor.</summary>
    public string ApplicationName { get; set; } = "OpcUaDriver";

    /// <summary>Leer la lista de variables o explorar el árbol de nodos.</summary>
    public DriverMode Mode { get; set; } = DriverMode.ReadList;

    public SecurityOptions Security { get; set; } = new();
    public AuthenticationOptions Authentication { get; set; } = new();
    public TimeoutOptions Timeouts { get; set; } = new();
    public ReconnectOptions Reconnect { get; set; } = new();
}

public enum DriverMode
{
    ReadList,
    Browse
}

public sealed class SecurityOptions
{
    /// <summary>Si los mensajes van firmados y/o cifrados.</summary>
    public MessageSecurity SecurityMode { get; set; } = MessageSecurity.None;

    /// <summary>
    /// Algoritmos de cifrado. Debe coincidir con lo que ofrece el servidor.
    /// Valores válidos en <see cref="ConfigLoader.KnownSecurityPolicies"/>.
    /// </summary>
    public string SecurityPolicy { get; set; } = "None";

    /// <summary>Aceptar certificados de servidor no confiables. Solo para pruebas.</summary>
    public bool AutoAcceptUntrustedCertificates { get; set; }

    /// <summary>Carpeta donde se guardan los certificados (funciona igual en Windows y Linux).</summary>
    public string CertificateStorePath { get; set; } = "pki";
}

public enum MessageSecurity
{
    None,
    Sign,
    SignAndEncrypt
}

public sealed class AuthenticationOptions
{
    public AuthenticationType Type { get; set; } = AuthenticationType.Anonymous;
    public string? UserName { get; set; }

    /// <summary>Contraseña cifrada. El descifrado se añadirá en un PR posterior.</summary>
    public string? PasswordEncrypted { get; set; }
}

public enum AuthenticationType
{
    Anonymous,
    UserName
}

public sealed class TimeoutOptions
{
    public int SessionTimeoutMs { get; set; } = 60_000;
    public int OperationTimeoutMs { get; set; } = 15_000;
    public int KeepAliveIntervalMs { get; set; } = 5_000;
}

public sealed class ReconnectOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Espera antes del primer reintento. Se dobla en cada fallo.</summary>
    public int InitialDelayMs { get; set; } = 2_000;

    /// <summary>Espera máxima entre reintentos.</summary>
    public int MaxDelayMs { get; set; } = 60_000;
}
