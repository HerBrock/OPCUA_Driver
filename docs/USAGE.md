# OPC UA Driver – Usage guide

This guide is for developers who use the driver from their own application. It covers the API, the two JSON files, security and certificates, connection states and reconnection, and how to read the returned data.
For the reasons behind the design, see [DESIGN.md](DESIGN.md).

## Contents

1. [How it works](#1-how-it-works)
2. [Adding the driver to an application](#2-adding-the-driver-to-an-application)
3. [Minimal example](#3-minimal-example)
4. [API reference](#4-api-reference)
5. [Configuration JSON](#5-configuration-json)
6. [Station JSON](#6-station-json)
7. [Reading a station](#7-reading-a-station)
8. [Browsing the server](#8-browsing-the-server)
9. [Security and certificates](#9-security-and-certificates)
10. [Authentication](#10-authentication)
11. [Connection states and reconnection](#11-connection-states-and-reconnection)
12. [Data freshness](#12-data-freshness)
13. [Logging](#13-logging)
14. [Errors at a glance](#14-errors-at-a-glance)
15. [Troubleshooting](#15-troubleshooting)

## 1. How it works

- The application creates **one driver per OPC UA server** and calls `ConnectAsync` once. The driver keeps that session open.
- The application calls `ReadStationAsync` **whenever it wants data** (pull model). The driver does not poll, subscribe or cache: the application sets the rhythm.
- Each call reads every variable of one station in a single OPC UA Read request (split into chunks only if the server requires it).
- A keep-alive watches the connection in the background. If it is lost, the driver reconnects by itself and reports each state change.
- Browsing the node tree is a separate, on-demand call, used to find the NodeIds that go into the station files.

What the driver does **not** do: store history, display data, decide how often to read, write values to the server, or write the JSON files. Those belong to the application.

## 2. Adding the driver to an application

There is no NuGet package yet. Reference the project directly:

```
dotnet add <YourApp>.csproj reference <path-to>/src/OpcUaDriver/OpcUaDriver.csproj
```

Requirements: .NET 10. Works on Windows and Linux.

Namespaces:

```csharp
using OpcUaDriver;                 // IOpcUaDriver, OpcUaDriverFactory, results, exceptions
using OpcUaDriver.Configuration;   // ConfigLoader, DriverConfig, StationDefinition
```

## 3. Minimal example

```csharp
using Microsoft.Extensions.Logging;
using OpcUaDriver;
using OpcUaDriver.Configuration;

using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());

var config  = ConfigLoader.LoadDriverConfig("config.json");
var station = ConfigLoader.LoadStation(Path.Combine("stations", "EST01.json"));

await using var driver = OpcUaDriverFactory.Create(config, loggerFactory);
driver.StateChanged += (_, state) => Console.WriteLine($"Driver is now {state}");

await driver.ConnectAsync();

while (true)
{
    try
    {
        var result = await driver.ReadStationAsync(station);
        foreach (var v in result.Values)
            Console.WriteLine($"{v.Name} = {v.Value} [{v.Quality} {v.StatusCode}] at {v.SourceTimestamp:O}");
    }
    catch (DriverNotConnectedException ex) when (ex.State == DriverState.Reconnecting)
    {
        // The driver is reconnecting by itself. Skip this cycle and try again later.
    }

    await Task.Delay(TimeSpan.FromSeconds(5));   // the application decides the rhythm
}
```

A complete working program is in [`samples/OpcUaDriver.Sample/Program.cs`](../samples/OpcUaDriver.Sample/Program.cs).

## 4. API reference

### `OpcUaDriverFactory`

```csharp
public static IOpcUaDriver Create(DriverConfig config, ILoggerFactory? loggerFactory = null);
```

Entry point of the library. Creates a driver in state `Disconnected`; it does not connect. If `loggerFactory` is null, nothing is logged.

### `ConfigLoader`

```csharp
public static DriverConfig      LoadDriverConfig(string path);
public static StationDefinition LoadStation(string path);
public static DriverConfig      ParseDriverConfig(string json, string source = "json");
public static StationDefinition ParseStation(string json, string source = "json");
```

Reads and validates the JSON files. `Load*` read from disk; `Parse*` take the JSON text (useful if the application keeps the configuration in a database). On any problem they throw `DriverConfigException` with **every** error found, not only the first one. Both objects can also be built in code; validation then is up to the application.

### `IOpcUaDriver`

| Member | Description |
| --- | --- |
| `DriverState State` | Current state: `Disconnected`, `Connecting`, `Connected`, `Reconnecting`. |
| `event EventHandler<DriverState> StateChanged` | Raised on every state change. May be raised on a background thread. |
| `Task ConnectAsync(ct)` | Opens the session. Does nothing if already `Connected` or `Reconnecting`. Throws if the server cannot be reached or rejects the connection (no automatic retry on the first connect, see [section 11](#11-connection-states-and-reconnection)). |
| `Task DisconnectAsync(ct)` | Closes the session and stops any reconnection. Safe to call at any time. |
| `Task<StationReadResult> ReadStationAsync(station, ct)` | Reads every variable of the station. Throws `DriverNotConnectedException` if not `Connected`. |
| `Task<BrowseNode> BrowseAsync(startNodeId = null, maxDepth = 3, ct)` | Returns the node tree. Throws `DriverNotConnectedException` if not `Connected`, `ArgumentException` for an invalid or unknown start node. |
| `ValueTask DisposeAsync()` | Disconnects. Use `await using`. |

`ConnectAsync` and `DisconnectAsync` are serialized internally, so calling them from different threads is safe. All methods accept a `CancellationToken`.

### Returned types

```csharp
public enum Quality { Good, Uncertain, Bad }

public sealed record VariableValue(
    string    Name,             // from the station JSON
    string    NodeId,           // from the station JSON
    object?   Value,            // null when the read failed
    DateTime? SourceTimestamp,  // UTC, time at the device; null if the server does not send it
    DateTime? ServerTimestamp,  // UTC, time at the OPC UA server; null if not sent
    Quality   Quality,
    string    StatusCode);      // OPC UA status name, e.g. "Good", "BadNodeIdUnknown"

public sealed record StationReadResult(
    string StationId,
    DateTime ReadAtUtc,         // when the driver sent the read
    IReadOnlyList<VariableValue> Values);   // same order as the station JSON

public sealed record BrowseNode(
    string NodeId,              // ready to copy into a station JSON, e.g. "ns=3;i=1001"
    string BrowseName,          // e.g. "3:Counter"
    string DisplayName,         // e.g. "Counter"
    string NodeClass,           // "Object" or "Variable"
    string? DataType,           // for variables, e.g. "Double"; null for objects
    IReadOnlyList<BrowseNode> Children);
```

`Value` keeps the .NET type the OPC Foundation library gives it (`double`, `int`, `bool`, `string`, `DateTime`, arrays...). The application converts it as needed.

### Exceptions

| Exception | When |
| --- | --- |
| `DriverConfigException` | A JSON file is missing, malformed or invalid. `Errors` lists every problem. |
| `DriverNotConnectedException` | A read or browse while not `Connected`. Its `State` says why: `Reconnecting` means "try again later, nothing to do"; `Disconnected` means "call `ConnectAsync`". |
| `InvalidOperationException` | On `ConnectAsync`: the server does not offer the configured security mode and policy (the message lists what it does offer), or the client certificate could not be created. |
| `NotSupportedException` | On `ConnectAsync`: `authentication.type` is `UserName` (not implemented yet). |
| `Opc.Ua.ServiceResultException` (typically) | On `ConnectAsync`: network or OPC UA errors (server down, certificate rejected, timeout). On `ReadStationAsync`: the whole request failed, for example a timeout. |

## 5. Configuration JSON

One file per server, written by the application. Example: [`examples/config.json`](../examples/config.json).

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
    "type": "Anonymous"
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

| Field | Default | Rules and meaning |
| --- | --- | --- |
| `schemaVersion` | `1` | Must be `1`. |
| `endpointUrl` | – | Required. Must start with `opc.tcp://`. |
| `applicationName` | `OpcUaDriver` | Not empty. Name shown to the server and used in the client certificate. |
| `mode` | `ReadList` | `ReadList` or `Browse`. Informational: the driver allows both calls in either mode; the application uses it to decide what to do. |
| `security.securityMode` | `None` | `None`, `Sign` or `SignAndEncrypt`. |
| `security.securityPolicy` | `None` | `None`, `Basic256Sha256`, `Aes128_Sha256_RsaOaep`, `Aes256_Sha256_RsaPss`. Must be `None` when the mode is `None`, and must not be `None` otherwise. |
| `security.autoAcceptUntrustedCertificates` | `false` | `true` trusts any server certificate. Testing only. |
| `security.certificateStorePath` | `pki` | Certificate folder. A relative path is resolved from the application's **current working directory**; use an absolute path in production. |
| `authentication.type` | `Anonymous` | `Anonymous` or `UserName` (see [section 10](#10-authentication)). |
| `authentication.userName` | – | Required when type is `UserName`. |
| `authentication.passwordEncrypted` | – | Required when type is `UserName`. |
| `timeouts.sessionTimeoutMs` | `60000` | > 0. How long the server keeps the session alive without contact. |
| `timeouts.operationTimeoutMs` | `15000` | > 0. Maximum wait for one request (read, browse, connect steps). |
| `timeouts.keepAliveIntervalMs` | `5000` | > 0. How often the connection is checked. Also how fast a lost connection is noticed. |
| `reconnect.enabled` | `true` | Reconnect automatically after a lost connection. |
| `reconnect.initialDelayMs` | `2000` | > 0. Wait before the first retry. |
| `reconnect.maxDelayMs` | `60000` | ≥ `initialDelayMs`. Longest wait between retries. |

Parsing rules (both JSON files):

- Property names are case-insensitive; enum values are written as text (`"SignAndEncrypt"`).
- `//` comments and trailing commas are allowed.
- **Unknown properties are an error**, so a typo such as `"endpointUlr"` is caught instead of silently ignored.

## 6. Station JSON

One file per station, because each station can have different NodeIds. Example: [`examples/stations/EST01.json`](../examples/stations/EST01.json).

```json
{
  "schemaVersion": 1,
  "stationId": "EST01",
  "description": "North tank",
  "variables": [
    { "name": "TankLevel",   "nodeId": "ns=2;s=EST01.Level" },
    { "name": "PumpRunning", "nodeId": "ns=2;i=1042" }
  ]
}
```

| Field | Rules |
| --- | --- |
| `schemaVersion` | Must be `1`. |
| `stationId` | Required. Returned in `StationReadResult.StationId`. |
| `description` | Optional, free text. |
| `variables` | At least one. |
| `variables[].name` | Required, unique in the station (case-insensitive). This is the name the application sees. |
| `variables[].nodeId` | Required, valid NodeId text (see below). |

NodeId text format: an optional namespace, then the identifier.

| Example | Meaning |
| --- | --- |
| `ns=2;s=EST01.Level` | Namespace index 2, string identifier |
| `ns=3;i=1001` | Namespace index 3, numeric identifier |
| `ns=2;g=0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0` | GUID identifier |
| `ns=2;b=AQID` | Opaque (base64) identifier |
| `nsu=http://example.com/UA/;s=Level` | Namespace given by URI instead of index |
| `i=2258` | Namespace 0 (standard OPC UA nodes) |

The namespace index can change if the server is reconfigured; the URI form (`nsu=`) does not. The easiest way to get the right NodeIds is to copy them from `BrowseAsync` ([section 8](#8-browsing-the-server)).

## 7. Reading a station

```csharp
StationReadResult result = await driver.ReadStationAsync(station);
```

- All variables go in one Read request. If the server announces a `MaxNodesPerRead` limit, the list is split into several requests automatically.
- `Values` has one entry per variable, in the order of the station JSON.
- **A failing variable never fails the station.** It comes back with `Quality.Bad`, usually `Value = null`, and the reason in `StatusCode`:

| `StatusCode` | Usual cause |
| --- | --- |
| `BadNodeIdUnknown` | The NodeId does not exist on the server. |
| `BadNodeIdInvalid` | The NodeId text could not be parsed (for example an unknown `nsu=` URI). It is not sent to the server. |
| `BadUserAccessDenied`, `BadNotReadable` | The variable exists but cannot be read with these credentials. |
| `BadCommunicationError`, `BadNoCommunication`, ... | The server cannot reach the device behind it. |

- `Quality` is derived from the OPC UA status: `Good*` → `Good`, `Uncertain*` → `Uncertain`, everything else → `Bad`. The original name is always kept in `StatusCode`, so the application can be more precise if it needs to.
- If the **whole** request fails (for example a timeout), `ReadStationAsync` throws instead.

## 8. Browsing the server

```csharp
BrowseNode root = await driver.BrowseAsync();                         // from the Objects folder, 3 levels
BrowseNode sub  = await driver.BrowseAsync("ns=3;s=Simulation", 2);   // one folder, 2 levels
```

- `startNodeId = null` starts at the standard Objects folder (`i=85`).
- `maxDepth` is the number of levels below the start node; `0` returns only the start node.
- Only Objects (folders, devices) and Variables (readable values) are included. Methods, types and other node classes are skipped.
- For variables, `DataType` holds the type name for built-in types (`Double`, `Boolean`, ...) and the type's NodeId for server-specific types.
- Safety limit: browsing stops after **10,000 nodes** and logs a warning. On a large server, start from a deeper node or use a smaller `maxDepth`.

Typical workflow: browse from the top with a small depth, find the station's folder, browse that folder deeper, and copy each `NodeId` into the station JSON. The sample does exactly this:

```
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json
dotnet run --project samples/OpcUaDriver.Sample -- examples/config-browse.json "<NodeId of a folder>" 2
```

## 9. Security and certificates

### Security mode and policy

| `securityMode` | Effect |
| --- | --- |
| `None` | No signing, no encryption, no certificates. For tests on a closed network only. |
| `Sign` | Messages are signed: they cannot be altered, but can be read. |
| `SignAndEncrypt` | Messages are signed and encrypted. Recommended for production. |

On connect, the driver asks the server for its endpoints and picks the one that matches `securityMode` and `securityPolicy` exactly. If there is none, `ConnectAsync` throws an `InvalidOperationException` that lists what the server offers, for example `None/None, SignAndEncrypt/Basic256Sha256`. Copy one of those pairs into the configuration.

Servers often announce their endpoints with a host name the client cannot resolve (just the machine name). The driver keeps the server's port and path but always uses the **host from `endpointUrl`**, which is known to be reachable.

### The `pki` folder

With `Sign` or `SignAndEncrypt`, both sides must trust each other's certificate. Certificates are kept in plain folders under `certificateStorePath`, the same way on Windows and Linux:

```
pki/
├── own/       the driver's own certificate and private key (created automatically)
├── trusted/   server certificates the driver trusts
├── issuer/    CA certificates, if the server certificate is signed by a CA
└── rejected/  server certificates that were refused, waiting for a decision
```

Each folder holds a `certs/` subfolder (and `own/` also `private/`). Protect `pki/own/private`: it holds the driver's private key.

### First secure connection, step by step

1. **Create the driver's certificate.** On the first `ConnectAsync` with security, the driver creates a self-signed certificate in `pki/own` (subject `CN=<applicationName>, DC=<host name>`). It is reused on later runs.
2. **The server rejects the driver** the first time, because it does not know this certificate yet. On the server, find the driver's certificate in its rejected or untrusted list and mark it as trusted (in Prosys Simulation Server: *Certificates* tab → select it → *Trust*).
3. **The driver rejects the server** if `autoAcceptUntrustedCertificates` is `false`. The server certificate is copied to `pki/rejected/certs`. Move that file to `pki/trusted/certs`.
4. Connect again. Both sides now trust each other.

For quick tests, `autoAcceptUntrustedCertificates: true` skips step 3. Do not use it in production: the driver would trust any server, including an impostor.

If the server is replaced or renews its certificate, repeat step 3. If the `pki/own` folder is deleted, a new driver certificate is created and step 2 must be repeated.

## 10. Authentication

| `authentication.type` | Status |
| --- | --- |
| `Anonymous` | Supported. |
| `UserName` | Accepted by the configuration validator, but **not implemented yet**: `ConnectAsync` throws `NotSupportedException`. |

The planned design for `UserName`: the password is stored in `passwordEncrypted`, encrypted with ASP.NET Core Data Protection (works on Windows and Linux), and decrypted only in memory when connecting. This will be added once the Sofrel server's login requirements are known.

## 11. Connection states and reconnection

```mermaid
stateDiagram-v2
    [*] --> Disconnected
    Disconnected --> Connecting: ConnectAsync
    Connecting --> Connected: success
    Connecting --> Disconnected: failure (exception)
    Connected --> Reconnecting: keep-alive failed (reconnect.enabled = true)
    Connected --> Disconnected: keep-alive failed (reconnect.enabled = false)
    Reconnecting --> Connected: connection back
    Connected --> Disconnected: DisconnectAsync
    Reconnecting --> Disconnected: DisconnectAsync
```

- A keep-alive is sent every `keepAliveIntervalMs`, so a lost connection is noticed even when the application is not reading.
- While `Reconnecting`, the driver retries in the background, starting after `initialDelayMs` and waiting longer after each failure, up to `maxDelayMs`. It tries to recover the same session first and creates a new one if the server has forgotten it (for example after a restart). Reconnection never gives up until `DisconnectAsync` is called.
- During `Reconnecting`, `ReadStationAsync` and `BrowseAsync` throw `DriverNotConnectedException` with `State = Reconnecting`. The application should simply skip that cycle.
- With `reconnect.enabled: false`, a lost connection moves the driver to `Disconnected`; the application decides when to call `ConnectAsync` again.
- **The first `ConnectAsync` is not retried automatically.** If the server is down when the application starts, `ConnectAsync` throws and the application must retry it (for example in a loop with a delay).
- `StateChanged` may be raised on a background thread. Keep handlers short and do not block in them; in a UI application, dispatch to the UI thread.

## 12. Data freshness

The driver returns each value with the quality the server gives it, **unchanged**. It does not mark values as old: a value can stay the same for hours and still be correct (an alarm that is off, a stopped pump).

The application decides when a value is too old, by comparing `SourceTimestamp` with `ReadAtUtc`:

```csharp
var age = result.ReadAtUtc - v.SourceTimestamp;
bool stale = v.SourceTimestamp is null || age > TimeSpan.FromMinutes(15);   // the rule is the application's
```

The right limit depends on the variable and on how often the device reports, so it belongs in the application, not in the driver.

## 13. Logging

The driver logs through `Microsoft.Extensions.Logging`. Pass an `ILoggerFactory` to `OpcUaDriverFactory.Create`; the application decides where messages go (console, file, Serilog...).

- Driver messages use the category `OpcUaDriver.Internal.OpcUaClientDriver`: connect, disconnect, connection lost, reconnected, invalid NodeIds, browse limits.
- The OPC Foundation library logs under categories starting with `Opc.Ua`. It is very verbose while a server is down (one error with a stack trace per retry). To keep only its critical messages:

```csharp
LoggerFactory.Create(b => b
    .AddConsole()
    .AddFilter("Opc.Ua", LogLevel.Critical));
```

## 14. Errors at a glance

| What failed | Example | What the application sees |
| --- | --- | --- |
| Configuration | Malformed JSON, missing endpoint, typo in a field name | `DriverConfigException` from `ConfigLoader`, with every error |
| First connection | Server down, wrong security, certificate not trusted | Exception from `ConnectAsync`, state back to `Disconnected` |
| Connection lost later | Network cut, server restart | `StateChanged` → `Reconnecting`, reads throw `DriverNotConnectedException` until `Connected` again |
| Whole read request | Timeout | Exception from `ReadStationAsync` |
| One variable | Unknown NodeId, access denied | No exception: that value has `Quality.Bad` and a `StatusCode` |

## 15. Troubleshooting

| Symptom | Check |
| --- | --- |
| `endpointUrl ... must start with opc.tcp://` | The URL scheme. OPC UA over HTTPS is not supported. |
| `The server does not offer securityMode ...` | Copy one of the listed mode/policy pairs into the configuration. |
| `BadSecurityChecksFailed` or `BadCertificateUntrusted` on connect | Trust the certificates on both sides ([section 9](#first-secure-connection-step-by-step)). |
| Connect hangs, then times out | Firewall, port, or host name. Try the server with a generic client such as UaExpert from the same machine. |
| A new `pki` folder appears in an unexpected place | `certificateStorePath` is relative to the current working directory. Use an absolute path. |
| Every value of a station is `BadNodeIdUnknown` | Wrong namespace index. Browse again and copy the NodeIds, or use the `nsu=` form. |
