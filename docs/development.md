# Development and verification

English | [简体中文](development.zh-CN.md) · [Back to README](../README.md)

## Build

Uses [`Dalamud.NET.Sdk`](https://www.nuget.org/packages/Dalamud.NET.Sdk) (no `.sln` file; build projects directly). Building the bundled capture worker on Windows requires PowerShell 7 and Visual Studio 2022+ with Desktop development with C++ and Windows SDK 10.0.19041.0+.

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -c Debug
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -c Release
```

`src\DalamudMCP\Directory.Build.props` prefers `%APPDATA%\XIVLauncherCN\addon\Hooks\dev` when present, preserves `DALAMUD_HOME`, and otherwise falls back to `%APPDATA%\XIVLauncher\addon\Hooks\dev`. Override with:

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -p:DalamudLibPath="D:\some\Hooks\dev\"
```

### Packaging

Outputs (relative to `src\DalamudMCP`):

| Config | Output |
| --- | --- |
| `Debug` | `bin\x64\Debug\DalamudMCP.dll`, `DalamudMCP.json`, `DalamudMCP.deps.json` |
| `Release` | Binaries plus `bin\x64\Release\DalamudMCP\latest.zip` (includes `dalamud-mcp-capture.exe`) |

## Dev plugin installation

1. In `/xlsettings` → `Experimental` → `Dev Plugin Locations`, add `<repo>\src\DalamudMCP\bin\x64\Debug\DalamudMCP.dll` (keep sibling `.json` and `.deps.json`).
2. In `/xlplugins` → `Dev Tools > Installed Dev Plugins`, enable `DalamudMCP`.
3. Check `/dalamudmcp status`.

### Commands

| Command | Effect |
| --- | --- |
| `/dalamudmcp` | Open settings. |
| `/dalamudmcp start` / `stop` / `restart` | Control the listener. |
| `/dalamudmcp status` | Show listener status and endpoint. |
| `/dalamudmcp port <1024-65535>` | Change port (restarts if running). |
| `/dalamudmcp tools` | List registered tools. |

## Architecture

```text
MCP client
  -> MiniHttp           HTTP/1.1 over TcpListener
  -> McpServer          JSON-RPC routing, auth, sessions
  -> ToolRegistry       Lookup, schemas, mutation gate
  -> GameThread         Framework-thread sync calls (or async handlers)
  -> Dalamud / FFXIVClientStructs / IPC
```

`MiniHttp` and `McpServer` have no Dalamud dependency and run offline.

## Verification

| Suite | Coverage |
| --- | --- |
| `tests/ProtocolSmokeTest` | HTTP transport, sessions, auth, permissions, concurrency, encoding. |
| `tests/BridgeSmokeTest` | stdio bridge, session forwarding, auth, subprocess lifecycle. |
| `tests/LoadabilityCheck` | Manifest, services, struct offsets, localization keys. |
| `tests/ImGuiInputTest` | Native ImGui controls, virtual input, preemption, cancellation. |
| `tests/PluginLoadTest` | Plugin construction, tool registration, schemas, offline HTTP calls. |
| `tests/McpInterop` | Official TypeScript MCP SDK interop & JSON Schema checks (requires Node/npm). |
| `tests/NativeUiReadTest`, `tests/AddonGeometryTest`, `tests/StatusSlotTest` | Guarded native UI reads, geometry, sparse status slots. |
| `tests/IpcArgumentTest`, `tests/SignatureScanTest`, `tests/BuildIdentityTest` | IPC args, signature bounds, build identity. |
| `tests/DevPluginTest`, `tests/PluginInstallerTest` | Dev plugin lifecycle and installer ops. |

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -c Debug -p:Platform=x64
dotnet build bridge\DalamudMcpBridge\DalamudMcpBridge.csproj -c Release
dotnet run --project tests\ProtocolSmokeTest\ProtocolSmokeTest.csproj -p:Platform=x64
dotnet run --project tests\BridgeSmokeTest\BridgeSmokeTest.csproj -p:Platform=x64
dotnet run --project tests\LoadabilityCheck\LoadabilityCheck.csproj
dotnet run --project tests\PluginLoadTest\PluginLoadTest.csproj -p:Platform=x64
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\McpInterop\run-interop.ps1
```

## Limitations

- Memory layouts, signatures, and native UI depend on the game and Dalamud build.
- Navigation requires [Navex](https://github.com/AtmoOmen/Navex) or [vnavmesh](https://github.com/awgil/ffxiv_navmesh) (prefers Navex).
- In-memory sessions expire after 2 idle hours or on plugin reload.
- Request logs omit argument and result payloads.
- stdio-only clients require the [bridge](configuration.md#stdio-only-clients).
- Historical audits: [tool-audit-2026-10-17.md](tool-audit-2026-10-17.md), [tool-gap-audit-2026-10-24.md](tool-gap-audit-2026-10-24.md).
