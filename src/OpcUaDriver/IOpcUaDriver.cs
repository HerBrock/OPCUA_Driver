using OpcUaDriver.Configuration;

namespace OpcUaDriver;

/// <summary>
/// The only interface the application uses. Create it with <see cref="OpcUaDriverFactory"/>.
/// </summary>
public interface IOpcUaDriver : IAsyncDisposable
{
    /// <summary>Current connection state.</summary>
    DriverState State { get; }

    /// <summary>Raised every time <see cref="State"/> changes.</summary>
    event EventHandler<DriverState>? StateChanged;

    /// <summary>Opens the session with the server configured in <see cref="DriverConfig"/>.</summary>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>Closes the session. Safe to call when already disconnected.</summary>
    Task DisconnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Reads every variable of a station. A variable that fails does not fail the station:
    /// it comes back with <see cref="Quality.Bad"/> and its status code.
    /// </summary>
    /// <exception cref="DriverNotConnectedException">The driver is not connected.</exception>
    Task<StationReadResult> ReadStationAsync(StationDefinition station, CancellationToken ct = default);
}

public enum DriverState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}
