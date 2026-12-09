# OPC UA Driver

A C# library that lets any application read live data from industrial equipment through **OPC UA**, the standard language that machines, PLCs and SCADA systems use to share information.

## In plain words

Water plants, factories and pumping stations are full of sensors: tank levels, flows, pumps running or stopped, alarms. Those values usually live inside an industrial server. **This driver is the bridge** between that server and a software application:

1. It connects to the server, securely if required.
2. When the application asks, it reads the values of one station (for example, "North tank").
3. It hands back each value with **when** it was measured and **whether it can be trusted**.
4. If the network drops, it reconnects by itself.

The application on the other side can then store the history, draw charts or raise alerts. The driver only does one job, and does it well: **get the data reliably**.

```mermaid
flowchart LR
    S["Industrial equipment<br/>sensors, PLCs, stations"] --> U["OPC UA server"]
    U <--> D["OPC UA Driver<br/>(this library)"]
    D --> A["Your application<br/>history, dashboards, alerts"]
```

The first real use will be a Sofrel OPC UA server that gathers data from about 20 remote stations.

## Features

- **Read on demand:** the application decides when and how often to read each station.
- **Quality on every value:** each value comes with its timestamps and a `Good` / `Uncertain` / `Bad` quality. One failing sensor never breaks the rest of the station.
- **Explore the server:** a browse mode lists the server's node tree, to find the addresses (NodeIds) of the variables to read.
- **Automatic reconnection:** if the connection is lost, the driver retries with growing waits and tells the application about every state change.
- **Security:** supports OPC UA message signing and encryption with certificates.
- **Configuration in JSON:** server address, security and the variables of each station live in plain JSON files. Nothing is hard-coded.
- **Windows and Linux:** built on .NET 10 and tested automatically on both systems on every change.

## Technology

| | |
| --- | --- |
| Language | C# on .NET 10 |
| OPC UA stack | Official OPC Foundation library ([UA-.NETStandard](https://github.com/OPCFoundation/UA-.NETStandard)) |
| Tests | xUnit, with a small OPC UA server started inside the tests |
| CI | GitHub Actions on Windows and Linux |
| Tested against | Prosys OPC UA Simulation Server |

## Project status

Working prototype (v0.1): configuration, station reading, browse and automatic reconnection are done and tested.
Next steps: user name and password login, and testing against the real Sofrel server.

## Quick start

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build
dotnet test
```

`dotnet test` starts its own small OPC UA server, so nothing else is needed.

To try it against a real server (for example the free Prosys OPC UA Simulation Server on the same PC):

```
dotnet run --project samples/OpcUaDriver.Sample -- examples/config.json examples/stations/SIM01.json
```

It connects, reads station `SIM01` five times and prints each value with its quality and timestamp.

To see the server's node tree instead:

```
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json
```

## Using it from code

```csharp
var config  = ConfigLoader.LoadDriverConfig("config.json");
var station = ConfigLoader.LoadStation("stations/EST01.json");

await using var driver = OpcUaDriverFactory.Create(config);
await driver.ConnectAsync();

var result = await driver.ReadStationAsync(station);
foreach (var v in result.Values)
    Console.WriteLine($"{v.Name} = {v.Value} ({v.Quality})");
```

The full API, the JSON formats, certificates and reconnection are explained in the [usage guide](docs/USAGE.md).

## Repository layout

| Folder | Contents |
| --- | --- |
| `src/OpcUaDriver` | The driver library |
| `tests/OpcUaDriver.Tests` | Automated tests |
| `samples/OpcUaDriver.Sample` | Console program that uses the driver like a real application |
| `examples` | Example configuration and station JSON files |
| `docs` | [Usage guide](docs/USAGE.md) and [design document](docs/DESIGN.md) |

## License

[GNU GPL v3](LICENSE).
