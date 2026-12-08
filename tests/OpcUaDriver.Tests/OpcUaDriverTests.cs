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
}
