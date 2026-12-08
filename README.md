# OPCUA_Driver

C# library (.NET 10) that connects to an OPC UA server and reads data on demand for another application.
It runs on Windows and Linux.

## Structure

| Folder | Contents |
| --- | --- |
| `src/OpcUaDriver` | The driver library |
| `tests/OpcUaDriver.Tests` | Automated tests (xUnit) |
| `samples/OpcUaDriver.Sample` | Console program that uses the driver like a real application |
| `examples` | Example configuration and station JSON files |
| `docs` | Design document |

## Build and test

```
dotnet build
dotnet test
```

`dotnet test` starts a small OPC UA server inside the test process, so no external server is needed.

## Try it against a server

With the Prosys OPC UA Simulation Server running on the same PC:

```
dotnet run --project samples/OpcUaDriver.Sample -- examples/config.json examples/stations/SIM01.json
```

It connects, reads station `SIM01` five times (every 2 seconds) and prints value, quality, status code and timestamp of each variable.

To see the server's node tree instead (configuration with `"mode": "Browse"`):

```
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json "<NodeId of a folder>" 2
```

Folders are shown as `[+]` and variables as `-`, each with the NodeId to copy into a station JSON.
