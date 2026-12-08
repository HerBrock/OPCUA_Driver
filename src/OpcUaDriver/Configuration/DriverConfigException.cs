namespace OpcUaDriver.Configuration;

/// <summary>
/// Se lanza cuando un JSON de configuración o de estación no es válido.
/// <see cref="Errors"/> trae todos los problemas encontrados, no solo el primero,
/// para que la aplicación pueda corregirlos de una vez.
/// </summary>
public sealed class DriverConfigException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public DriverConfigException(string source, IReadOnlyList<string> errors, Exception? inner = null)
        : base($"Configuración no válida ({source}):{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", errors)}", inner)
    {
        Errors = errors;
    }
}
