namespace OpcUaDriver.Configuration;

/// <summary>
/// Variable list for one station. There is one JSON file like this per station,
/// because each station can have different NodeIds.
/// </summary>
public sealed class StationDefinition
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Short station identifier, for example <c>EST01</c>.</summary>
    public string StationId { get; set; } = "";

    public string? Description { get; set; }

    public List<VariableDefinition> Variables { get; set; } = [];
}

/// <summary>A variable to read.</summary>
public sealed class VariableDefinition
{
    /// <summary>Name the application sees, for example <c>TankLevel</c>.</summary>
    public string Name { get; set; } = "";

    /// <summary>Exact address on the server, for example <c>ns=2;s=EST01.Level</c>.</summary>
    public string NodeId { get; set; } = "";
}
