namespace OpcUaDriver;

/// <summary>Simplified OPC UA quality.</summary>
public enum Quality
{
    Good,
    Uncertain,
    Bad
}

/// <summary>One variable as read from the server.</summary>
/// <param name="Name">Friendly name from the station JSON.</param>
/// <param name="NodeId">NodeId from the station JSON.</param>
/// <param name="Value">The value, or null if it could not be read.</param>
/// <param name="SourceTimestamp">Time of the value at the source device (UTC), if the server sends it.</param>
/// <param name="ServerTimestamp">Time at the OPC UA server (UTC), if the server sends it.</param>
/// <param name="Quality">Good, Uncertain or Bad.</param>
/// <param name="StatusCode">Original OPC UA status code name, for example "Good" or "BadNodeIdUnknown".</param>
public sealed record VariableValue(
    string Name,
    string NodeId,
    object? Value,
    DateTime? SourceTimestamp,
    DateTime? ServerTimestamp,
    Quality Quality,
    string StatusCode);

/// <summary>Result of reading one station.</summary>
public sealed record StationReadResult(
    string StationId,
    DateTime ReadAtUtc,
    IReadOnlyList<VariableValue> Values);
