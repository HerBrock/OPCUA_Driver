// Small console program that uses the driver the same way a real application would.
// What it does depends on "mode" in the configuration JSON.
//
// ReadList mode: reads a station a few times.
//   dotnet run --project samples/OpcUaDriver.Sample -- <config.json> <station.json> [reads=5] [intervalMs=2000]
//   dotnet run --project samples/OpcUaDriver.Sample -- examples/config.json examples/stations/SIM01.json
//
// Browse mode: prints the server's node tree.
//   dotnet run --project samples/OpcUaDriver.Sample -- <config.json> [startNodeId] [maxDepth=3]
//   dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json
//   (then pass a NodeId from the output as startNodeId to look deeper into one folder)

using Microsoft.Extensions.Logging;
using OpcUaDriver;
using OpcUaDriver.Configuration;

if (args.Length < 1)
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  ReadList mode: OpcUaDriver.Sample <config.json> <station.json> [reads=5] [intervalMs=2000]");
    Console.WriteLine("  Browse mode:   OpcUaDriver.Sample <config.json> [startNodeId] [maxDepth=3]");
    return 1;
}

// The application decides where log messages go. Here: the console.
using var loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => o.SingleLine = true)
    .SetMinimumLevel(LogLevel.Information)
    // The OPC Foundation library is very talkative: while the server is down it logs every failed
    // retry as an error with a long stack trace. The driver already logs the important events
    // (connection lost, reconnected), so here we only show the library's critical messages.
    .AddFilter("Opc.Ua", LogLevel.Critical));

try
{
    // 1. Load the configuration. If something is wrong, DriverConfigException lists every error.
    var config = ConfigLoader.LoadDriverConfig(args[0]);

    // 2. Create the driver and connect.
    await using var driver = OpcUaDriverFactory.Create(config, loggerFactory);
    driver.StateChanged += (_, state) => Console.WriteLine($"  [state] {state}");
    await driver.ConnectAsync();

    // 3. Do the work for the configured mode.
    if (config.Mode == DriverMode.Browse)
        await BrowseAsync(driver, args);
    else
        await ReadAsync(driver, args);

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

static async Task ReadAsync(IOpcUaDriver driver, string[] args)
{
    if (args.Length < 2)
        throw new ArgumentException("ReadList mode needs a station JSON file as second argument.");

    var station = ConfigLoader.LoadStation(args[1]);
    var reads = args.Length > 2 ? int.Parse(args[2]) : 5;
    var intervalMs = args.Length > 3 ? int.Parse(args[3]) : 2000;

    // In a real application, the application decides when to read.
    for (var i = 1; i <= reads; i++)
    {
        StationReadResult result;
        try
        {
            result = await driver.ReadStationAsync(station);
        }
        catch (DriverNotConnectedException ex)
        {
            // The connection is lost and the driver is reconnecting. A real application would
            // mark the station as "no data" and simply try again at the next read.
            Console.WriteLine($"Read {i}/{reads} skipped: {ex.Message}");
            await Task.Delay(intervalMs);
            continue;
        }

        Console.WriteLine($"Read {i}/{reads} of {result.StationId} at {result.ReadAtUtc:HH:mm:ss.fff} UTC");
        foreach (var v in result.Values)
            Console.WriteLine($"  {v.Name,-16} = {v.Value,-22} {v.Quality,-9} {v.StatusCode,-20} {v.SourceTimestamp:HH:mm:ss.fff}");

        if (i < reads)
            await Task.Delay(intervalMs);
    }
}

static async Task BrowseAsync(IOpcUaDriver driver, string[] args)
{
    var start = args.Length > 1 ? args[1] : null;
    var depth = args.Length > 2 ? int.Parse(args[2]) : 3;

    var root = await driver.BrowseAsync(start, depth);
    Print(root, 0);

    // Objects are shown as [+], variables as "-", with their data type and the NodeId to copy.
    static void Print(BrowseNode node, int indent)
    {
        var marker = node.NodeClass == "Variable" ? "-  " : "[+]";
        var type = node.DataType is null ? "" : $" : {node.DataType}";
        Console.WriteLine($"{new string(' ', indent * 2)}{marker} {node.DisplayName}{type}   ({node.NodeId})");
        foreach (var child in node.Children)
            Print(child, indent + 1);
    }
}
