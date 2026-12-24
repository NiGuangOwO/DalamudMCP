# Configuration and connections

English | [简体中文](configuration.zh-CN.md) · [Back to README](../README.md)

## Settings

Open **DalamudMCP** settings with `/dalamudmcp` or the Plugin Installer button.

| Setting | Default | Description |
| --- | --- | --- |
| `Enabled` | `true` | Enable the HTTP listener. |
| `AutoStart with the plugin` | `true` | Start the listener on plugin load. |
| `Check network definitions when the plugin loads` | `true` | Check schema sources and opcode JSON once per load (opcode updates require mutation access). |
| `Port` | `18777` | Loopback TCP port (1024–65535). Falls back to an OS-assigned port if occupied. |
| `Framework timeout (s)` | `10.0` | Max wait for framework-thread calls (0.5–120 s). |
| `Allow mutating tools` | `false` | Expose and allow tools that change game or plugin state. |
| `Tool exposure` (`ToolExposureMode`) | `compact` | `compact` (core + `search_tools`/`invoke_tool`/`manage_toolsets`), `toolsets` (core + selected groups + `search_tools`/`manage_toolsets`), or `full` (all tools). |
| `Enabled toolsets` (`EnabledToolsets`) | empty | Optional toolset IDs exposed by default in `compact` or `toolsets` mode (`player`, `world`, `inventory`, `data`, `gameplay`, `native_ui`, `imgui`, `plugins`, `runtime`, `network`, `combat`, `events`). |
| `Auth token` | empty | Optional bearer token (empty = disabled). |
| `Max object results` | `200` | Per-query object limit (1–5000). |
| `Max memory read (bytes)` | `65536` | Max raw-memory read size (16–1048576). |
| `Log every MCP request` | `false` | Log method, ID, tool name, outcome, and duration. |
| `Language` | `auto` | UI/command language (`auto` follows the game client, `en`, `zh`). |

Port and timeout changes apply after clicking **Restart listener**; other settings apply immediately (including live tool exposure updates). Field edits save on blur (or via **Save now**). See [local client cooperation](local-cooperation.md) for multi-instance discovery when ports change.

## Endpoints & transports

All endpoints bind to `127.0.0.1`:

| Endpoint | Method | Purpose |
| --- | --- | --- |
| `/mcp` | POST / GET / DELETE | Streamable HTTP transport (supports `?mode=compact\|toolsets\|full` and `?toolsets=<csv\|all\|none>` on `initialize`). |
| `/sse` | GET | Legacy HTTP+SSE transport (`2024-11-05`; also accepts `?mode=` and `?toolsets=`). |
| `/messages?sessionId=...` | POST | Legacy message endpoint paired with `/sse`. |
| `/health` | GET | Status, tool counts (`tools`, `totalTools`, `exposedTools`), `exposureMode`, `enabledToolsets`, build MVID, sessions, and access flags. |
| `/tools` | GET | Tool catalog summary (supports optional `?mode=` and `?toolsets=`). |
| `/` | GET | Server info and endpoint list. |

- Supported protocol versions: `2025-06-18`, `2025-03-26`, `2024-11-05`.
- Advertises `tools.listChanged=true` over HTTP/SSE and the updated stdio bridge; see [catalog notifications](tool-list-notifications.md).
- After `initialize`, include `Mcp-Session-Id`. Missing (`400 session_required`) or expired (`404 session_not_found`) sessions must reinitialize.
- When `Auth token` is set, send `Authorization: Bearer <token>` (or `?token=<token>`). `OPTIONS` and `GET /` are exempt.
- `tools/list` is paginated via `nextCursor`.

```json
{
  "mcpServers": {
    "ffxiv": {
      "type": "http",
      "url": "http://127.0.0.1:18777/mcp",
      "headers": {
        "Authorization": "Bearer <token-if-set>"
      }
    }
  }
}
```

### stdio-only clients

Build `bridge/DalamudMcpBridge` to bridge stdio JSON-RPC to the plugin's HTTP server:

```powershell
dotnet build bridge\DalamudMcpBridge\DalamudMcpBridge.csproj -c Release
```

```json
{
  "mcpServers": {
    "dalamud": {
      "command": "C:\\path\\to\\DalamudMCP\\bridge\\DalamudMcpBridge\\bin\\Release\\net10.0\\dalamud-mcp-bridge.exe"
    }
  }
}
```

Flags: `--port`, `--url`, `--token`, `--mode` (`compact`|`toolsets`|`full`), `--toolsets` (`<csv>`), `--verbose` (env: `DALAMUD_MCP_PORT`, `DALAMUD_MCP_URL`, `DALAMUD_MCP_TOKEN`, `DALAMUD_MCP_MODE`, `DALAMUD_MCP_TOOLSETS`). Checks `/health` at startup, reinitializes expired sessions once while preserving mode/toolset query parameters, writes protocol to stdout and diagnostics to stderr.

Quick health check:

```powershell
Invoke-RestMethod http://127.0.0.1:18777/health
Invoke-RestMethod http://127.0.0.1:18777/tools | ConvertTo-Json -Depth 4
```

## Safety model

- **Permissions**: `AllowMutatingTools` gates both discovery (`tools/list`) and invocation (`tools/call`). IPC calls are mutating.
- **Network**: Binds to `127.0.0.1` only (no TLS or remote access). Optional bearer token protects against other local processes.
- **Memory**: `MemoryProbe` checks page protection via `VirtualQuery` and reads through `ReadProcessMemory`.
- **Threading**: Synchronous handlers run via `IFramework.RunOnFrameworkThread` with a bounded timeout; async waits avoid blocking the framework thread.

See [agent-setup.md](agent-setup.md), [agent-guidance.md](agent-guidance.md), and [agent-efficiency.md](agent-efficiency.md) for client setup and skill sync.
