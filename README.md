# OPCUA_Driver

C# library (.NET 10) that connects to an OPC UA server and reads data on demand for another application.
It runs on Windows and Linux.

## Structure

| Folder | Contents |
| --- | --- |
| `src/OpcUaDriver` | The driver library |
| `tests/OpcUaDriver.Tests` | Automated tests (xUnit) |
| `examples` | Example configuration and station JSON files |

## Build and test

```
dotnet build
dotnet test
```
