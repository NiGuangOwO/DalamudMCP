<div align="center">
  <img src="src/DalamudMCP/images/icon.png" width="112" height="112" alt="DalamudMCP crystal and connection emblem" />
  <h1>DalamudMCP</h1>
  <p><strong>Live FFXIV context for AI-assisted plugin development.</strong></p>
  <p>Inspect game state. Debug interfaces. Verify the build running in your game.</p>
  <p>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/releases/latest"><img src="https://img.shields.io/github/v/release/NiGuangOwO/DalamudMCP?style=flat-square&amp;color=0891b2" alt="Latest release" /></a>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/releases"><img src="https://img.shields.io/github/downloads/NiGuangOwO/DalamudMCP/total?style=flat-square&amp;color=16a34a" alt="GitHub Release downloads" title="GitHub Release asset download requests" /></a>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflows/build.yml/badge.svg" alt="Build status" /></a>
    <a href="src/DalamudMCP/DalamudMCP.csproj"><img src="https://img.shields.io/badge/Dalamud_API-15-6366f1?style=flat-square" alt="Dalamud API 15" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License" /></a>
  </p>
  <p><strong>English</strong> · <a href="README.zh-CN.md">简体中文</a></p>
  <p><a href="#quick-start">Quick start</a> · <a href="#try-it">Try it</a> · <a href="docs/tool-reference.md">Tool reference</a> · <a href="#documentation">Documentation</a></p>
</div>

---

**DalamudMCP** is a [Dalamud](https://github.com/goatcorp/Dalamud) plugin that connects MCP-compatible AI assistants to a running **FINAL FANTASY XIV** client over a local [Model Context Protocol](https://modelcontextprotocol.io) server.

## Capabilities

| Goal | Tools |
| --- | --- |
| **Game state** | Character, objects, party, inventory, quests, cooldowns, and localized Excel data. |
| **UI debugging** | Native addon text, node trees, callbacks, Dear ImGui layout/input, screenshots, and crops. |
| **Plugin inspection** | Installed versions, command help, exposed UI entry points, IPC, and Dalamud logs. |
| **Build verification** | Compare DLL vs. loaded assembly MVIDs and wait for auto-reloaded builds. |
| **Recording & capture** | Events, background combat archives, and bounded zone IPC packet capture. |
| **Runtime internals** | Service/member discovery, FFXIVClientStructs layouts, guarded memory access, and scans. |

State changes, input, method calls, and hooks require `AllowMutatingTools` (off by default).

## Quick start

Requires **FFXIV with Dalamud** and an MCP client on the **same machine**. Building from source or running the stdio bridge requires **.NET 10**.

### 1. Install the plugin

Add this URL to Dalamud's custom plugin repositories:

```text
https://raw.githubusercontent.com/NiGuangOwO/DalamudPlugins/main/pluginmaster.json
```

1. Run `/xlsettings` → **Experimental → Custom Plugin Repositories**, add the URL, and save.
2. Run `/xlplugins`, refresh, and install **DalamudMCP** by **NiGuangOwO**.
3. Run `/dalamudmcp` for settings or `/dalamudmcp status` to check the listener.

Default endpoint: **`http://127.0.0.1:18777/mcp`** (auto-starts on load).

### 2. Connect your AI client

For **Streamable HTTP** clients:

```json
{
  "mcpServers": {
    "dalamud": {
      "type": "http",
      "url": "http://127.0.0.1:18777/mcp"
    }
  }
}
```

If an auth token is configured, send `Authorization: Bearer <token>`.

<details>
<summary>Codex CLI</summary>

```powershell
codex mcp add dalamud --url http://127.0.0.1:18777/mcp
codex mcp list
```

See [agent setup](docs/agent-setup.md) for custom ports or tokens.

</details>

<details>
<summary>stdio-only clients</summary>

Build the included stdio-to-HTTP bridge with the .NET 10 SDK:

```powershell
dotnet build bridge/DalamudMcpBridge/DalamudMcpBridge.csproj -c Release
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

Supports `--port`, `--url`, `--token`, and `DALAMUD_MCP_*` env vars. See [connection options](docs/configuration.md#stdio-only-clients).

</details>

### 3. Verify the connection

```powershell
Invoke-RestMethod http://127.0.0.1:18777/health
```

Then ask your agent:

```text
Check the client and local-player state, then read the text of the currently open game UI.
Do not click anything or change settings.
```

## Try it

- **UI callback**: *"Inspect the current addon, find the button node and registered events, and report what contract is needed before calling it."*
- **Dev build check**: *"Check the dev plugin at `<DLL path>`. If auto-reload is enabled, wait until the loaded build matches the DLL, then read its logs."*
- **Plugin discovery**: *"Inspect `<plugin name>`'s loaded version and command help through MCP."*

The bundled [`dalamud-development` skill](.agents/skills/dalamud-development/SKILL.md) encodes these workflows. Compatible agents auto-sync it from the running plugin on connect (preserving local edits); see [agent setup](docs/agent-setup.md) and [skill sync](docs/agent-guidance.md).

## Permissions and limits

- **Read-only by default.** `AllowMutatingTools` starts disabled and gates both `tools/list` and `tools/call`.
- **Localhost only.** Binds to `127.0.0.1` (optional bearer token; without one, any local process can connect).
- **Native compatibility varies.** Layouts, callbacks, and capture hooks depend on the running game/SDK build. Network capture supports inspected CN builds; `Managedhook` needs an optional host 0Harmony backend.

## Documentation

| Topic | Link |
| --- | --- |
| Configuration & connections | [configuration.md](docs/configuration.md) |
| Tool reference | [tool-reference.md](docs/tool-reference.md) |
| Agent setup & skill sync | [agent-setup.md](docs/agent-setup.md) · [agent-guidance.md](docs/agent-guidance.md) |
| UI & ImGui | [addon-queries.md](docs/addon-queries.md) · [addon-text.md](docs/addon-text.md) · [imgui-input.md](docs/imgui-input.md) |
| Runtime & plugin discovery | [runtime-explorer.md](docs/runtime-explorer.md) · [runtime-plugin-discovery.md](docs/runtime-plugin-discovery.md) |
| Logs & inventory | [dalamud-logs.md](docs/dalamud-logs.md) · [item-holdings.md](docs/item-holdings.md) |
| Combat & network | [combat-recording.md](docs/combat-recording.md) · [network-packets.md](docs/network-packets.md) · [packet-schemas.md](docs/packet-schemas.md) |
| Development & release | [development.md](docs/development.md) · [releasing.md](docs/releasing.md) |

`tools/list` is paginated via `nextCursor`. Refresh all pages after permission changes or reloads; see [catalog notifications](docs/tool-list-notifications.md).

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| Cannot connect | Confirm the game/plugin is running, check `/dalamudmcp status`, and match port/token. |
| Missing tools | Check `AllowMutatingTools`, follow all `tools/list.nextCursor` pages, and refresh the client catalog. |
| Update not visible | GitHub index cache can lag a few minutes; refresh the Plugin Installer. |
| Old build still running | Compare file/loaded MVIDs with `dev_plugin_query(action=state)`; use `dev_plugin_query(action=wait)` when auto-reload is on. |

## Development

```powershell
git clone https://github.com/NiGuangOwO/DalamudMCP.git
cd DalamudMCP
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Debug
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Release
```

Prefers an installed CN Dalamud directory, then the SDK default (`DALAMUD_HOME` overrides). See [development.md](docs/development.md) and [releasing.md](docs/releasing.md).

## License

Original DalamudMCP source code is licensed under the [MIT License](LICENSE).

Bundled third-party data and runtime dependencies remain under their own licenses:
- `FFXIVOpcodes`, `FFXIVClientStructs`, and `ECommons`: MIT
- `elpis` packet schemas: GPL-3.0-only
- `ffxiv-opcode-worker` alias catalog: AGPL-3.0
- Dalamud runtime/SDK: GPL-3.0

See [src/DalamudMCP/Network/Data/](src/DalamudMCP/Network/Data/) and [src/DalamudMCP/licenses/](src/DalamudMCP/licenses/) for bundled notices.

[Open an issue](https://github.com/NiGuangOwO/DalamudMCP/issues) · [Releases](https://github.com/NiGuangOwO/DalamudMCP/releases)
