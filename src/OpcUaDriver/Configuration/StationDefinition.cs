namespace OpcUaDriver.Configuration;

/// <summary>
/// Lista de variables de una estación. Hay un JSON de este tipo por estación,
/// porque cada estación puede tener NodeIds distintos.
/// </summary>
public sealed class StationDefinition
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Identificador corto de la estación, por ejemplo <c>EST01</c>.</summary>
    public string StationId { get; set; } = "";

    public string? Description { get; set; }

    public List<VariableDefinition> Variables { get; set; } = [];
}

/// <summary>Una variable a leer.</summary>
public sealed class VariableDefinition
{
    /// <summary>Nombre que verá la aplicación, por ejemplo <c>NivelDeposito</c>.</summary>
    public string Name { get; set; } = "";

    /// <summary>Dirección exacta en el servidor, por ejemplo <c>ns=2;s=EST01.Nivel</c>.</summary>
    public string NodeId { get; set; } = "";
}
