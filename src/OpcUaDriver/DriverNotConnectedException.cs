namespace OpcUaDriver;

/// <summary>Thrown when a read is requested while the driver has no open session.</summary>
public sealed class DriverNotConnectedException : InvalidOperationException
{
    public DriverNotConnectedException(DriverState state)
        : base($"The driver is not connected (state: {state}). Call ConnectAsync first.")
    {
    }
}
