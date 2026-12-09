# OPC UA Driver

**Version:** 0.1.0  
**Description:** C# client library that reads live data from OPC UA servers for other applications.

OPC UA Driver connects to any industrial OPC UA server, reads the variables of a station whenever the application asks, and returns each value with its timestamp and quality. The application that uses it decides how often to read and what to do with the data: store history, show dashboards or raise alerts. It has been tested with the Prosys OPC UA Simulation Server; its first real use will be a Sofrel server that gathers about 20 remote stations.

## Features

- Reads one station on demand, all its variables in a single request.
- Every value comes with source and server timestamps and a `Good`, `Uncertain` or `Bad` quality. A failing variable never fails the rest of the station.
- Browse mode returns the server's node tree, to find the NodeIds of the variables to read.
- Automatic reconnection with growing waits, and an event on every connection state change.
- Message signing and encryption (`Sign`, `SignAndEncrypt`) with certificates kept in a `pki/` folder.
- Connection settings and station variables in JSON files, with validation that reports every error at once.
- Runs on Windows and Linux (.NET 10), built and tested on both with GitHub Actions.

## How it works

```mermaid
flowchart LR
    S["Stations<br/>sensors, PLCs"] --> U["OPC UA server"]
    U <--> D["OPC UA Driver"]
    D --> A["Application<br/>history, dashboards"]
```

1. The application writes a configuration JSON (server, security, timeouts) and one JSON per station (its variables).
2. It creates the driver and connects once. The session stays open.
3. It calls `ReadStationAsync` whenever it wants data.
4. If the connection drops, the driver reconnects by itself.

## Requirements

- .NET 10 SDK.
- Windows or Linux.
- An OPC UA server. For testing, the free Prosys OPC UA Simulation Server works out of the box.

## Installation

```powershell
git clone https://github.com/HerBrock/OPCUA_Driver.git
cd OPCUA_Driver
dotnet build
```

To use it from an application, add a project reference to `src/OpcUaDriver/OpcUaDriver.csproj`.

## Usage

```csharp
var config  = ConfigLoader.LoadDriverConfig("config.json");
var station = ConfigLoader.LoadStation("stations/EST01.json");

await using var driver = OpcUaDriverFactory.Create(config);
await driver.ConnectAsync();

var result = await driver.ReadStationAsync(station);
foreach (var v in result.Values)
    Console.WriteLine($"{v.Name} = {v.Value} ({v.Quality})");
```

To try it against Prosys running on the same PC:

```bash
dotnet run --project samples/OpcUaDriver.Sample -- examples/config.json examples/stations/SIM01.json
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json
```

The first command reads station `SIM01` five times; the second prints the server's node tree.

## Project structure

```text
OPCUA_Driver/
├── src/OpcUaDriver/            # The driver library
│   ├── Configuration/          # JSON loading and validation
│   └── Internal/               # OPC UA session, reading, browsing
├── tests/OpcUaDriver.Tests/    # xUnit tests with an in-process OPC UA server
├── samples/OpcUaDriver.Sample/ # Console program that uses the driver
├── examples/                   # Example configuration and station JSON files
├── docs/
└── README.md
```

## Development

```bash
dotnet test
```

The tests start their own OPC UA server, so no external server is needed. Work is done on `develop` through pull requests; `main` holds stable versions.

## Documentation

- [Usage guide](docs/USAGE.md): API, JSON formats, certificates, reconnection.
- [Design](docs/DESIGN.md): architecture and decisions.

## License

GNU GPL v3. See [LICENSE](LICENSE).
