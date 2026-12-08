namespace OpcUaDriver.Configuration;

/// <summary>
/// Communication settings for the OPC UA server.
/// The application writes them to a JSON file and the driver reads it with <see cref="ConfigLoader"/>.
/// </summary>
public sealed class DriverConfig
{
    /// <summary>JSON format version. Lets the format change in the future without breaking older files.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Server address, for example <c>opc.tcp://192.168.1.50:4840</c>.</summary>
    public string EndpointUrl { get; set; } = "";

    /// <summary>Name the driver uses to identify itself to the server.</summary>
    public string ApplicationName { get; set; } = "OpcUaDriver";

    /// <summary>Read the variable list or browse the node tree.</summary>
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
    /// <summary>Whether messages are signed and/or encrypted.</summary>
    public MessageSecurity SecurityMode { get; set; } = MessageSecurity.None;

    /// <summary>
    /// Encryption algorithms. Must match what the server offers.
    /// Valid values are in <see cref="ConfigLoader.KnownSecurityPolicies"/>.
    /// </summary>
    public string SecurityPolicy { get; set; } = "None";

    /// <summary>Accept untrusted server certificates. Testing only.</summary>
    public bool AutoAcceptUntrustedCertificates { get; set; }

    /// <summary>Folder where certificates are stored (works the same on Windows and Linux).</summary>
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

    /// <summary>Encrypted password. Decryption will be added in a later PR.</summary>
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

    /// <summary>Wait before the first retry. Doubles after each failure.</summary>
    public int InitialDelayMs { get; set; } = 2_000;

    /// <summary>Maximum wait between retries.</summary>
    public int MaxDelayMs { get; set; } = 60_000;
}
