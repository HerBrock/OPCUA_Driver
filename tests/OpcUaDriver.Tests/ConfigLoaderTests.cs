using OpcUaDriver.Configuration;

namespace OpcUaDriver.Tests;

// Each [Fact] is a test. Read it as: "given this JSON, I expect this result".
public class ConfigLoaderTests
{
    // Finds the examples/ folder by walking up from the folder where the tests run.
    private static string ExamplesPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "examples")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine([dir.FullName, "examples", .. parts]);
    }

    private const string MinimalConfig = """{ "endpointUrl": "opc.tcp://localhost:4840" }""";

    // ---------- Configuration JSON ----------

    [Fact]
    public void Example_config_is_valid()
    {
        var config = ConfigLoader.LoadDriverConfig(ExamplesPath("config.json"));

        Assert.Equal(DriverMode.ReadList, config.Mode);
        Assert.Equal(MessageSecurity.None, config.Security.SecurityMode);
        Assert.Equal(AuthenticationType.Anonymous, config.Authentication.Type);
    }

    [Fact]
    public void Minimal_config_uses_defaults()
    {
        var config = ConfigLoader.ParseDriverConfig(MinimalConfig);

        Assert.Equal("opc.tcp://localhost:4840", config.EndpointUrl);
        Assert.Equal("None", config.Security.SecurityPolicy);
        Assert.Equal(15_000, config.Timeouts.OperationTimeoutMs);
        Assert.True(config.Reconnect.Enabled);
    }

    [Fact]
    public void Missing_endpoint_is_an_error()
    {
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig("{}"));
        Assert.Contains(ex.Errors, e => e.Contains("endpointUrl"));
    }

    [Theory]
    [InlineData("http://localhost:4840")]
    [InlineData("localhost:4840")]
    public void Endpoint_that_is_not_opc_tcp_is_an_error(string url)
    {
        var json = $$"""{ "endpointUrl": "{{url}}" }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("opc.tcp://"));
    }

    [Fact]
    public void Misspelled_field_is_an_error()
    {
        // "endpointUlr" is misspelled: better to complain than to ignore it silently.
        var json = """{ "endpointUlr": "opc.tcp://localhost:4840" }""";
        Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
    }

    [Fact]
    public void Malformed_json_is_an_error()
    {
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig("{ endpointUrl: "));
        Assert.Contains(ex.Errors, e => e.StartsWith("Malformed JSON"));
    }

    [Fact]
    public void Encryption_without_policy_is_an_error()
    {
        var json = """
        {
          "endpointUrl": "opc.tcp://localhost:4840",
          "security": { "securityMode": "SignAndEncrypt", "securityPolicy": "None" }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("securityPolicy cannot be None"));
    }

    [Fact]
    public void Deprecated_policy_is_an_error()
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
    public void User_without_password_is_an_error()
    {
        var json = """
        {
          "endpointUrl": "opc.tcp://localhost:4840",
          "authentication": { "type": "UserName", "userName": "operator" }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("passwordEncrypted"));
    }

    [Fact]
    public void Reports_all_errors_at_once()
    {
        var json = """
        {
          "timeouts": { "sessionTimeoutMs": 0, "operationTimeoutMs": 1, "keepAliveIntervalMs": 1 },
          "reconnect": { "initialDelayMs": 5000, "maxDelayMs": 1000 }
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Equal(3, ex.Errors.Count); // endpoint, sessionTimeout and maxDelay < initialDelay
    }

    [Fact]
    public void Section_set_to_null_is_an_error()
    {
        var json = """{ "endpointUrl": "opc.tcp://localhost:4840", "security": null }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseDriverConfig(json));
        Assert.Contains(ex.Errors, e => e.Contains("security is required"));
    }

    [Fact]
    public void Missing_file_is_an_error()
    {
        Assert.Throws<DriverConfigException>(() => ConfigLoader.LoadDriverConfig("does-not-exist.json"));
    }

    // ---------- Station JSON ----------

    [Fact]
    public void Example_station_is_valid()
    {
        var station = ConfigLoader.LoadStation(ExamplesPath("stations", "EST01.json"));

        Assert.Equal("EST01", station.StationId);
        Assert.Equal(4, station.Variables.Count);
        Assert.Equal("ns=2;i=1042", station.Variables[2].NodeId);
    }

    [Fact]
    public void Station_without_variables_is_an_error()
    {
        var json = """{ "stationId": "EST02", "variables": [] }""";
        Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
    }

    [Fact]
    public void Duplicated_variable_name_is_an_error()
    {
        var json = """
        {
          "stationId": "EST02",
          "variables": [
            { "name": "Level", "nodeId": "ns=2;s=A" },
            { "name": "level", "nodeId": "ns=2;s=B" }
          ]
        }
        """;
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
        Assert.Contains(ex.Errors, e => e.Contains("duplicated"));
    }

    [Theory]
    [InlineData("ns=2;s=EST01.Level")]
    [InlineData("ns=0;i=2258")]
    [InlineData("i=85")]
    [InlineData("nsu=http://example.com/;s=Level")]
    [InlineData("ns=3;g=09087e75-8e5e-499b-954f-f2a9603db28a")]
    public void Valid_node_ids(string nodeId)
    {
        var json = $$"""{ "stationId": "X", "variables": [ { "name": "V", "nodeId": "{{nodeId}}" } ] }""";
        ConfigLoader.ParseStation(json); // does not throw
    }

    [Theory]
    [InlineData("Level")]
    [InlineData("ns=2;Level")]
    [InlineData("ns=x;s=Level")]
    [InlineData("ns=2;i=abc")]
    public void Invalid_node_ids(string nodeId)
    {
        var json = $$"""{ "stationId": "X", "variables": [ { "name": "V", "nodeId": "{{nodeId}}" } ] }""";
        var ex = Assert.Throws<DriverConfigException>(() => ConfigLoader.ParseStation(json));
        Assert.Contains(ex.Errors, e => e.Contains("not a valid NodeId format"));
    }
}
