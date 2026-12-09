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

    /// <summary>
    /// Returns the server's node tree, to find the NodeIds for the station JSON files.
    /// Only Objects and Variables are included.
    /// </summary>
    /// <param name="startNodeId">Where to start. Null means the Objects folder (i=85).</param>
    /// <param name="maxDepth">How many levels below the start node. Large trees can take a while.</param>
    /// <exception cref="DriverNotConnectedException">The driver is not connected.</exception>
    /// <exception cref="ArgumentException">The start node does not exist or is not a valid NodeId.</exception>
    Task<BrowseNode> BrowseAsync(string? startNodeId = null, int maxDepth = 3, CancellationToken ct = default);
}

public enum DriverState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}
