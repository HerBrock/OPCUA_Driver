using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpcUaDriver.Configuration;
using OpcUaDriver.Internal;

namespace OpcUaDriver;

/// <summary>Creates drivers. This is the entry point of the library.</summary>
public static class OpcUaDriverFactory
{
    /// <param name="config">Configuration, usually from <see cref="ConfigLoader.LoadDriverConfig"/>.</param>
    /// <param name="loggerFactory">
    /// Where log messages go. The application decides (console, file...).
    /// If null, nothing is logged.
    /// </param>
    public static IOpcUaDriver Create(DriverConfig config, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new OpcUaClientDriver(config, loggerFactory ?? NullLoggerFactory.Instance);
    }
}
