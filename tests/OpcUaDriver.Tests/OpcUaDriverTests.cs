using OpcUaDriver.Configuration;

namespace OpcUaDriver.Tests;

/// <summary>
/// End-to-end tests: the real driver against the in-process <see cref="TestServer"/>.
/// </summary>
public class OpcUaDriverTests : IClassFixture<TestServer>
{
    private readonly TestServer _server;

    public OpcUaDriverTests(TestServer server) => _server = server;

    private DriverConfig Config(string? endpoint = null) => ConfigLoader.ParseDriverConfig($$"""
        {
          "endpointUrl": "{{endpoint ?? _server.EndpointUrl}}",
          "security": { "certificateStorePath": "{{Path.Combine(Path.GetTempPath(), "opcua-driver-tests", "client-pki").Replace("\\", "\\\\")}}" },
          "timeouts": { "sessionTimeoutMs": 60000, "operationTimeoutMs": 5000, "keepAliveIntervalMs": 5000 }
        }
        """);

    // Standard nodes that every OPC UA server has.
    private static StationDefinition Station() => new()
    {
        StationId = "TEST",
        Variables =
        [
            new() { Name = "CurrentTime", NodeId = "i=2258" },       // Server_ServerStatus_CurrentTime
            new() { Name = "ServerState", NodeId = "ns=0;i=2259" },  // Server_ServerStatus_State
            new() { Name = "Missing", NodeId = "ns=0;i=99999999" }   // does not exist
        ]
    };

    [Fact]
    public async Task Connects_reads_a_station_and_disconnects()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        var states = new List<DriverState>();
        driver.StateChanged += (_, s) => states.Add(s);

        await driver.ConnectAsync();
        Assert.Equal(DriverState.Connected, driver.State);

        var result = await driver.ReadStationAsync(Station());

        Assert.Equal("TEST", result.StationId);
        Assert.Equal(3, result.Values.Count);

        var time = result.Values[0];
        Assert.Equal("CurrentTime", time.Name);
        Assert.Equal(Quality.Good, time.Quality);
        Assert.IsType<DateTime>(time.Value);

        Assert.Equal(Quality.Good, result.Values[1].Quality);

        // A variable that fails does not fail the station.
        var missing = result.Values[2];
        Assert.Equal(Quality.Bad, missing.Quality);
        Assert.Equal("BadNodeIdUnknown", missing.StatusCode);
        Assert.Null(missing.Value);

        await driver.DisconnectAsync();
        Assert.Equal(DriverState.Disconnected, driver.State);
        Assert.Equal([DriverState.Connecting, DriverState.Connected, DriverState.Disconnected], states);
    }

    [Fact]
    public async Task Station_where_no_NodeId_can_be_resolved_returns_all_bad()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await driver.ConnectAsync();

        // The namespace URI is not on the server, so the NodeId cannot be resolved and nothing is sent.
        var station = new StationDefinition
        {
            StationId = "NONE",
            Variables = [new() { Name = "X", NodeId = "nsu=http://not-on-this-server/;s=X" }]
        };
        var result = await driver.ReadStationAsync(station);

        Assert.Equal(Quality.Bad, Assert.Single(result.Values).Quality);
    }

    [Fact]
    public async Task Reading_before_connecting_throws()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await Assert.ThrowsAsync<DriverNotConnectedException>(() => driver.ReadStationAsync(Station()));
    }

    [Fact]
    public async Task Connecting_to_a_server_that_is_not_there_fails_and_stays_disconnected()
    {
        // Port 1 on localhost: nothing listens there.
        await using var driver = OpcUaDriverFactory.Create(Config("opc.tcp://localhost:1"));
        await Assert.ThrowsAnyAsync<Exception>(() => driver.ConnectAsync());
        Assert.Equal(DriverState.Disconnected, driver.State);
    }

    [Fact]
    public async Task Security_the_server_does_not_offer_gives_a_clear_error()
    {
        var config = Config();
        config.Security.SecurityMode = MessageSecurity.SignAndEncrypt;
        config.Security.SecurityPolicy = "Basic256Sha256";

        await using var driver = OpcUaDriverFactory.Create(config);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => driver.ConnectAsync());
        Assert.Contains("does not offer", ex.Message);
    }

    // ---------- Browse ----------

    [Fact]
    public async Task Browse_from_objects_finds_the_server_object()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await driver.ConnectAsync();

        var root = await driver.BrowseAsync(maxDepth: 2);

        Assert.Equal("i=85", root.NodeId);
        Assert.Equal("Objects", root.DisplayName);
        var server = Assert.Single(root.Children, c => c.NodeId == "i=2253");
        Assert.Equal("Object", server.NodeClass);
        Assert.Contains(server.Children, c => c.NodeId == "i=2256" && c.NodeClass == "Variable"); // ServerStatus
    }

    [Fact]
    public async Task Browse_gives_the_data_type_of_variables()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await driver.ConnectAsync();

        var status = await driver.BrowseAsync("i=2256", maxDepth: 1); // ServerStatus

        var currentTime = Assert.Single(status.Children, c => c.NodeId == "i=2258");
        Assert.Equal("CurrentTime", currentTime.DisplayName);
        Assert.Equal("DateTime", currentTime.DataType);
    }

    [Fact]
    public async Task Browse_with_depth_zero_returns_only_the_start_node()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await driver.ConnectAsync();

        var root = await driver.BrowseAsync(maxDepth: 0);

        Assert.Empty(root.Children);
    }

    [Fact]
    public async Task Browse_from_a_node_that_does_not_exist_throws()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await driver.ConnectAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => driver.BrowseAsync("ns=0;i=99999999"));
    }

    [Fact]
    public async Task Browse_before_connecting_throws()
    {
        await using var driver = OpcUaDriverFactory.Create(Config());
        await Assert.ThrowsAsync<DriverNotConnectedException>(() => driver.BrowseAsync());
    }
}
