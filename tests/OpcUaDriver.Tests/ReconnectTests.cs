using OpcUaDriver.Configuration;

namespace OpcUaDriver.Tests;

/// <summary>
/// Reconnection tests. Each test has its own <see cref="TestServer"/>, because it stops and
/// restarts it, which would break the other tests sharing a server.
/// </summary>
public class ReconnectTests : IAsyncLifetime
{
    private readonly TestServer _server = new();

    public Task InitializeAsync() => _server.InitializeAsync();
    public Task DisposeAsync() => _server.DisposeAsync();

    // Short times so the test does not wait long: keep-alive every second, retries from 0.5 s up to 2 s.
    private DriverConfig Config(bool reconnect) => ConfigLoader.ParseDriverConfig($$"""
        {
          "endpointUrl": "{{_server.EndpointUrl}}",
          "security": { "certificateStorePath": "{{Path.Combine(Path.GetTempPath(), "opcua-driver-tests", "client-pki").Replace("\\", "\\\\")}}" },
          "timeouts": { "sessionTimeoutMs": 60000, "operationTimeoutMs": 2000, "keepAliveIntervalMs": 1000 },
          "reconnect": { "enabled": {{(reconnect ? "true" : "false")}}, "initialDelayMs": 500, "maxDelayMs": 2000 }
        }
        """);

    private static readonly StationDefinition Station = new()
    {
        StationId = "TEST",
        Variables = [new() { Name = "CurrentTime", NodeId = "i=2258" }]
    };

    [Fact]
    public async Task Reconnects_after_the_server_restarts()
    {
        await using var driver = OpcUaDriverFactory.Create(Config(reconnect: true));
        var states = new List<DriverState>();
        driver.StateChanged += (_, s) => { lock (states) states.Add(s); };
        await driver.ConnectAsync();

        await _server.StopAsync();
        await WaitForStateAsync(driver, DriverState.Reconnecting, TimeSpan.FromSeconds(15));

        // While reconnecting, reads are refused with a clear exception.
        var ex = await Assert.ThrowsAsync<DriverNotConnectedException>(() => driver.ReadStationAsync(Station));
        Assert.Equal(DriverState.Reconnecting, ex.State);
        Assert.Contains("reconnecting automatically", ex.Message);

        await _server.StartAsync();
        await WaitForStateAsync(driver, DriverState.Connected, TimeSpan.FromSeconds(30));

        // The new session works.
        var result = await driver.ReadStationAsync(Station);
        Assert.Equal(Quality.Good, result.Values[0].Quality);
        lock (states)
            Assert.Equal([DriverState.Connecting, DriverState.Connected, DriverState.Reconnecting, DriverState.Connected], states);
    }

    [Fact]
    public async Task Without_reconnect_a_lost_server_leaves_the_driver_disconnected()
    {
        await using var driver = OpcUaDriverFactory.Create(Config(reconnect: false));
        await driver.ConnectAsync();

        await _server.StopAsync();
        await WaitForStateAsync(driver, DriverState.Disconnected, TimeSpan.FromSeconds(15));

        // The application can connect again by itself once the server is back.
        await _server.StartAsync();
        await driver.ConnectAsync();
        Assert.Equal(DriverState.Connected, driver.State);
        Assert.Equal(Quality.Good, (await driver.ReadStationAsync(Station)).Values[0].Quality);
    }

    [Fact]
    public async Task Disconnect_while_reconnecting_stops_the_retries()
    {
        await using var driver = OpcUaDriverFactory.Create(Config(reconnect: true));
        await driver.ConnectAsync();

        await _server.StopAsync();
        await WaitForStateAsync(driver, DriverState.Reconnecting, TimeSpan.FromSeconds(15));

        await driver.DisconnectAsync();
        Assert.Equal(DriverState.Disconnected, driver.State);

        // Even when the server comes back, the driver stays disconnected: the application asked for it.
        await _server.StartAsync();
        await Task.Delay(3000);
        Assert.Equal(DriverState.Disconnected, driver.State);
    }

    private static async Task WaitForStateAsync(IOpcUaDriver driver, DriverState expected, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (driver.State != expected)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"State is {driver.State}; expected {expected} within {timeout.TotalSeconds} s.");
            await Task.Delay(100);
        }
    }
}
