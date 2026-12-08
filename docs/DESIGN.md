# OPC UA Driver – Design (v0.1)

## Summary

The driver is a C# library (.NET 10, Windows and Linux) that opens a session with an OPC UA server, keeps it alive, and reads one station's NodeIds whenever the application asks. Each variable comes back with its value, timestamp and quality.

- **Does:** connect with the security set in the JSON, read a station on demand, browse the node tree when asked, and reconnect if the session is lost.
- **Does not:** store history, display data, decide how often to read, or write the JSON files. All of that belongs to the application.
- **OPC UA stack:** the official OPC Foundation library, NuGet package `OPCFoundation.NetStandard.Opc.Ua.Client`.

## Architecture

```mermaid
flowchart LR
    App["Application<br/>writes the JSON files<br/>decides when to read<br/>stores and displays"]
    subgraph Driver["Driver (C# library)"]
        Config["Configuration<br/>reads and validates both JSON files"]
        Session["Session<br/>connect, keep-alive, reconnect"]
        Reader["Reader<br/>one Read request per station"]
        Browser["Browser<br/>node tree, on demand only"]
        Stack["OPC Foundation library"]
    end
    Server["OPC UA server<br/>test: Prosys simulator<br/>later: Sofrel, ~20 stations"]
    App -- request --> Driver
    Driver -- data --> App
    Stack <--> Server
```

The application calls the driver's API and gets values back. Only the driver speaks OPC UA, through the OPC Foundation library. Each internal part is its own class, so it can be tested on its own.

## Public API

The application only sees one interface, `IOpcUaDriver`, and a few data types. Everything else (the OPC Foundation library, certificates, reconnection) stays hidden inside.

```csharp
public interface IOpcUaDriver : IAsyncDisposable
{
    DriverState State { get; }                       // Disconnected, Connecting, Connected, Reconnecting
    event EventHandler<DriverState>? StateChanged;  // tells the app about connection changes

    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);

    // Reads every variable of a station in a single Read request
    Task<StationReadResult> ReadStationAsync(StationDefinition station, CancellationToken ct = default);

    // Browsing on demand: returns the node tree starting at startNodeId
    Task<BrowseNode> BrowseAsync(string? startNodeId = null, int maxDepth = 3, CancellationToken ct = default);
}

// Creates the driver from the configuration JSON
public static class OpcUaDriverFactory
{
    public static IOpcUaDriver Create(DriverConfig config);
}
```

Returned types:

```csharp
public enum Quality { Good, Uncertain, Bad }

public record VariableValue(
    string Name,               // friendly name from the station JSON
    string NodeId,
    object? Value,
    DateTime? SourceTimestamp, // time of the value at the source (UTC)
    DateTime? ServerTimestamp, // time at the OPC UA server (UTC)
    Quality Quality,
    string StatusCode);        // original OPC UA code, e.g. "BadNodeIdUnknown"

public record StationReadResult(string StationId, DateTime ReadAtUtc, IReadOnlyList<VariableValue> Values);

public record BrowseNode(string NodeId, string BrowseName, string DisplayName,
    string NodeClass, string? DataType, IReadOnlyList<BrowseNode> Children);
```

How the application would use it:

```csharp
var config  = ConfigLoader.LoadDriverConfig("config.json");
var station = ConfigLoader.LoadStation(Path.Combine("stations", "EST01.json"));

await using var driver = OpcUaDriverFactory.Create(config);
await driver.ConnectAsync();

var result = await driver.ReadStationAsync(station);   // the app decides when and how often
foreach (var v in result.Values)
    Console.WriteLine($"{v.Name} = {v.Value} ({v.Quality}) {v.SourceTimestamp:O}");
```

- A failing variable does not fail the station: it comes back with `Quality.Bad` and its `StatusCode`.
- Everything is asynchronous (`async`) so the application is not blocked while waiting for the server.

## Configuration JSON

One file, written by the application, with everything about communication. None of it is hard-coded. Example: [`examples/config.json`](../examples/config.json).

```json
{
  "schemaVersion": 1,
  "endpointUrl": "opc.tcp://192.168.1.50:4840",
  "applicationName": "OpcUaDriver",
  "mode": "ReadList",
  "security": {
    "securityMode": "SignAndEncrypt",
    "securityPolicy": "Basic256Sha256",
    "autoAcceptUntrustedCertificates": false,
    "certificateStorePath": "pki"
  },
  "authentication": {
    "type": "UserName",
    "userName": "operator",
    "passwordEncrypted": "CfDJ8..."
  },
  "timeouts": {
    "sessionTimeoutMs": 60000,
    "operationTimeoutMs": 15000,
    "keepAliveIntervalMs": 5000
  },
  "reconnect": {
    "enabled": true,
    "initialDelayMs": 2000,
    "maxDelayMs": 60000
  }
}
```

| Field | Allowed values | Purpose |
| --- | --- | --- |
| `schemaVersion` | `1` | File format version |
| `mode` | `ReadList`, `Browse` | Read the variable list or browse the tree |
| `security.securityMode` | `None`, `Sign`, `SignAndEncrypt` | Whether messages are signed and/or encrypted |
| `security.securityPolicy` | `None`, `Basic256Sha256`, `Aes128_Sha256_RsaOaep`, `Aes256_Sha256_RsaPss` | Encryption algorithms; must match what the server offers |
| `security.autoAcceptUntrustedCertificates` | `true`, `false` | `true` only for testing; `false` in production |
| `authentication.type` | `Anonymous`, `UserName` | How the driver identifies itself to the server |
| `authentication.passwordEncrypted` | text | Password encrypted with ASP.NET Core Data Protection (Windows and Linux); decrypted in memory only |
| `reconnect.*` | milliseconds | Wait between retries; doubles after each failure up to `maxDelayMs` |

Testing starts with `securityMode: None` and `authentication.type: Anonymous`; security is raised step by step.

## Station JSON

One file per station (about 20 for the Sofrel). The application chooses which one to pass on each read. Example: [`examples/stations/EST01.json`](../examples/stations/EST01.json).

```json
{
  "schemaVersion": 1,
  "stationId": "EST01",
  "description": "North tank",
  "variables": [
    { "name": "TankLevel",      "nodeId": "ns=2;s=EST01.Level" },
    { "name": "OutletFlow",     "nodeId": "ns=2;s=EST01.Flow" },
    { "name": "PumpRunning",    "nodeId": "ns=2;i=1042" },
    { "name": "IntrusionAlarm", "nodeId": "ns=2;s=EST01.Alarms.Intrusion" }
  ]
}
```

- `name` is what the application sees; `nodeId` is the exact address on the server.
- A NodeId has two parts: `ns=` (namespace index, a number) and the identifier, which can be a string (`s=`) or a number (`i=`).
- The real Sofrel NodeIds will be found with browse mode and copied here.

## Errors and reconnection

| Failure | Example | What the driver does |
| --- | --- | --- |
| Configuration | Malformed JSON, empty endpoint | Throws `DriverConfigException` with every error found |
| Connection | Server down, network lost, certificate rejected | Moves to `Reconnecting`, raises `StateChanged` and retries per `reconnect`; `ReadStationAsync` throws `DriverNotConnectedException` meanwhile |
| Variable | Unknown NodeId, no read permission | Throws nothing: returns that variable with `Quality.Bad` and its `StatusCode` |

The session keep-alive (every `keepAliveIntervalMs`) detects a lost connection even when the application is not reading. On reconnect, the driver tries to recover the same session and creates a new one if it cannot. With `reconnect.enabled: false`, the driver moves to `Disconnected` instead and the application decides when to call `ConnectAsync` again. `DisconnectAsync` during `Reconnecting` stops the retries.

## Data freshness

The driver returns each value with the quality the server gives it, unchanged. It does not mark old values: a value can stay the same for hours and still be valid (an alarm that is off, a stopped pump). The application decides when a value is too old by comparing `SourceTimestamp` with `ReadAtUtc`.

## Windows and Linux

The driver runs on both. To keep it that way:

- Certificates live in a folder (`pki/`), not in the Windows certificate store.
- Paths are built with `Path.Combine`; file names are case-sensitive on Linux.
- GitHub Actions builds and tests every change on Windows and Linux.
- Logging through `ILogger` (Microsoft.Extensions.Logging); the application decides where messages go.
- Reads are split into chunks if a station exceeds the server's `MaxNodesPerRead` limit.
- Both JSON files carry `schemaVersion`, so the format can change without breaking older files.

## Out of scope and open questions

Out of scope for this version: OPC UA subscriptions, a cache of last values, writing values, history and display.

- [ ] Where are the Data Protection keys stored on each machine, and who can read them?
- [ ] Which endpoint, security mode and policy does the Sofrel offer?
- [ ] Which variables, and how many, does each station have?
- [ ] What maximum browse depth is reasonable for the Sofrel? A large tree can take a while.
