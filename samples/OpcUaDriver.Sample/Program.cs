// Small console program that uses the driver the same way a real application would.
//
// Usage (from the repository folder):
//   dotnet run --project samples/OpcUaDriver.Sample -- <config.json> <station.json> [reads] [intervalMs]
//
// Example:
//   dotnet run --project samples/OpcUaDriver.Sample -- examples/config.json examples/stations/SIM01.json 5 2000

using Microsoft.Extensions.Logging;
using OpcUaDriver;
using OpcUaDriver.Configuration;

if (args.Length < 2)
{
    Console.WriteLine("Usage: OpcUaDriver.Sample <config.json> <station.json> [reads=5] [intervalMs=2000]");
    return 1;
}

var reads = args.Length > 2 ? int.Parse(args[2]) : 5;
var intervalMs = args.Length > 3 ? int.Parse(args[3]) : 2000;

// The application decides where log messages go. Here: the console.
using var loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => o.SingleLine = true)
    .SetMinimumLevel(LogLevel.Information)
    .AddFilter("Opc.Ua", LogLevel.Warning)); // the OPC Foundation library is very talkative

try
{
    // 1. Load both JSON files. If something is wrong, DriverConfigException lists every error.
    var config = ConfigLoader.LoadDriverConfig(args[0]);
    var station = ConfigLoader.LoadStation(args[1]);

    // 2. Create the driver and connect.
    await using var driver = OpcUaDriverFactory.Create(config, loggerFactory);
    driver.StateChanged += (_, state) => Console.WriteLine($"  [state] {state}");
    await driver.ConnectAsync();

    // 3. Read the station a few times. In a real application, the application decides when.
    for (var i = 1; i <= reads; i++)
    {
        var result = await driver.ReadStationAsync(station);
        Console.WriteLine($"Read {i}/{reads} of {result.StationId} at {result.ReadAtUtc:HH:mm:ss.fff} UTC");
        foreach (var v in result.Values)
            Console.WriteLine($"  {v.Name,-16} = {v.Value,-22} {v.Quality,-9} {v.StatusCode,-20} {v.SourceTimestamp:HH:mm:ss.fff}");

        if (i < reads)
            await Task.Delay(intervalMs);
    }

    // 4. Disconnect (DisposeAsync would also do it at the end of the "await using" block).
    await driver.DisconnectAsync();
    return 0;
}
catch (DriverConfigException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 3;
}
