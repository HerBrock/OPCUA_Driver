using OpcUaDriver.Configuration;

namespace OpcUaDriver.Tests;

// Cada [Fact] es una prueba. Se lee como: "dado este JSON, espero este resultado".
public class ConfigLoaderTests
{
    // Busca la carpeta examples/ subiendo desde la carpeta donde se ejecutan las pruebas.
    private static string ExamplesPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "examples")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine([dir.FullName, "examples", .. parts]);
    }

    private const string MinimalConfig = """{ "endpointUrl": "opc.tcp://localhost:4840" }""";

    // ---------- JSON de configuración ----------

    [Fact]
    public void Ejemplo_de_configuracion_es_valido()
    {
        var config = ConfigLoader.LoadDriverConfig(ExamplesPath("config.json"));

        Assert.Equal(DriverMode.ReadList, config.Mode);
        Assert.Equal(MessageSecurity.None, config.Security.SecurityMode);
        Assert.Equal(AuthenticationType.Anonymous, config.Authentication.Type);
    }

    [Fact]
    public void Configuracion_minima_usa_valores_por_defecto()
    {
        var config = ConfigLoader.ParseDriverConfig(MinimalConfig);

        Assert.Equal("opc.tcp://localhost:4840", config.EndpointUrl);
        Assert.Equal("None", config.Security.SecurityPolicy);
        Assert.Equal(15_000, config.Timeouts.OperationTimeoutMs);
        Assert.True(config.Reconnect.Enabled);
    }

    [Fact]
    public void Sin_endpoint_da_error()
    {
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig("{}"));
        Assert.Contains(ex.Errors, e => e.Contains("endpointUrl"));
    }

    [Theory]
    [InlineData("http://localhost:4840")]
    [InlineData("localhost:4840")]
    public void Endpoint_que_no_es_opc_tcp_da_error(string url)
    {
        var json = $$"""{ "endpointUrl": "{{url}}" }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("opc.tcp://"));
    }

    [Fact]
    public void Campo_con_errata_da_error()
    {
        // "endpointUlr" está mal escrito: mejor avisar que ignorarlo en silencio.
        var json = """{ "endpointUlr": "opc.tcp://localhost:4840" }""";
        Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
    }

    [Fact]
    public void JSON_mal_formado_da_error()
    {
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig("{ endpointUrl: "));
        Assert.Contains(ex.Errors, e => e.StartsWith("JSON mal formado"));
    }

    [Fact]
    public void Cifrado_sin_politica_da_error()
    {
        var json = """
        {
          "endpointUrl": "opc.tcp://localhost:4840",
          "security": { "securityMode": "SignAndEncrypt", "securityPolicy": "None" }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("securityPolicy no puede ser None"));
    }

    [Fact]
    public void Politica_obsoleta_da_error()
    {
        var json = """
        {
          "endpointUrl": "opc.tcp://localhost:4840",
          "security": { "securityMode": "Sign", "securityPolicy": "Basic256" }
        }
        """;
        Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
    }

    [Fact]
    public void Usuario_sin_contrasena_da_error()
    {
        var json = """
        {
          "endpointUrl": "opc.tcp://localhost:4840",
          "authentication": { "type": "UserName", "userName": "operador" }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("passwordEncrypted"));
    }

    [Fact]
    public void Devuelve_todos_los_errores_a_la_vez()
    {
        var json = """
        {
          "timeouts": { "sessionTimeoutMs": 0, "operationTimeoutMs": 1, "keepAliveIntervalMs": 1 },
          "reconnect": { "initialDelayMs": 5000, "maxDelayMs": 1000 }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Equal(3, ex.Errors.Count); // endpoint, sessionTimeout y maxDelay < initialDelay
    }

    [Fact]
    public void Seccion_a_null_da_error()
    {
        var json = """{ "endpointUrl": "opc.tcp://localhost:4840", "security": null }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("security es obligatorio"));
    }

    [Fact]
    public void Fichero_inexistente_da_error()
    {
        Assert.Throws<DriverConfigException>(() => ConfigLoader.LoadDriverConfig("no-existe.json"));
    }

    // ---------- JSON de estación ----------

    [Fact]
    public void Ejemplo_de_estacion_es_valido()
    {
        var station = ConfigLoader.LoadStation(ExamplesPath("estaciones", "EST01.json"));

        Assert.Equal("EST01", station.StationId);
        Assert.Equal(4, station.Variables.Count);
        Assert.Equal("ns=2;i=1042", station.Variables[2].NodeId);
    }

    [Fact]
    public void Estacion_sin_variables_da_error()
    {
        var json = """{ "stationId": "EST02", "variables": [] }""";
        Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
    }

    [Fact]
    public void Nombre_de_variable_repetido_da_error()
    {
        var json = """
        {
          "stationId": "EST02",
          "variables": [
            { "name": "Nivel", "nodeId": "ns=2;s=A" },
            { "name": "nivel", "nodeId": "ns=2;s=B" }
          ]
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
        Assert.Contains(ex.Errors, e => e.Contains("repetido"));
    }

    [Theory]
    [InlineData("ns=2;s=EST01.Nivel")]
    [InlineData("ns=0;i=2258")]
    [InlineData("i=85")]
    [InlineData("nsu=http://ejemplo.com/;s=Nivel")]
    [InlineData("ns=3;g=09087e75-8e5e-499b-954f-f2a9603db28a")]
    public void NodeIds_validos(string nodeId)
    {
        var json = $$"""{ "stationId": "X", "variables": [ { "name": "V", "nodeId": "{{nodeId}}" } ] }""";
        ConfigLoader.ParseStation(json); // no lanza excepción
    }

    [Theory]
    [InlineData("Nivel")]
    [InlineData("ns=2;Nivel")]
    [InlineData("ns=x;s=Nivel")]
    [InlineData("ns=2;i=abc")]
    public void NodeIds_no_validos(string nodeId)
    {
        var json = $$"""{ "stationId": "X", "variables": [ { "name": "V", "nodeId": "{{nodeId}}" } ] }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
        Assert.Contains(ex.Errors, e => e.Contains("formato de NodeId"));
    }
}
