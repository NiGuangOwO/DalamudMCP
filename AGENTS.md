# Working on DalamudMCP

For Dalamud/FFXIV runtime investigation, addon UI debugging, IPC, or in-game validation, use DalamudMCP proactively and follow [.agents/skills/dalamud-development/SKILL.md](.agents/skills/dalamud-development/SKILL.md). Docs-only and source-only changes need no live game session.

## Core workflow

- Start live work with `get_client_state` and `get_local_player`. Follow `tools/list` pagination (`nextCursor`) and treat connected schemas as the parameter reference. Verify resulting game/plugin state after every action.
- For native addon text, call `read_addon_text` first; use `list_addon_elements` or `get_addon_strings` for follow-up. Use `capture` when pixels are needed.
- Independent runtime discovery uses `service_list`, `object_access`, and `ffcs_index`. Calls/writes/hooks require mutation access; clean up observers and object handles.
- If MCP is unavailable, continue independent source/build work and report the live-validation gap.
- For server changes, build `src/DalamudMCP/DalamudMCP.csproj` in Debug and Release and run relevant tests (`tests/ProtocolSmokeTest` for protocol, `tests/PluginLoadTest` for registration/loading). Docs-only changes need link/skill validation only.
- If a task needs a missing capability and MCP development is in scope, add a bounded reusable tool, validate offline and on the running build, then resume the original task. Reproduce native pointer/hook crashes offline before retrying live.
- Respect user/project restrictions on game input, computer use, spending, commits, and pushes. Keep the skill, `McpInstructions.cs`, and tool schemas aligned when capabilities change.

## Native game UI requires native callbacks

- Operate FFXIV addons only through verified callbacks, registered native events, or supported UI APIs. Prefer typed adapters; use `fire_addon_callback` only with an observed/documented contract (an `AtkValue` index or key binding is not a contract).
- When no adapter exists, observe the real interaction and add a bounded guarded adapter, validated offline and live. Never substitute virtual keys, mouse/window messages, desktop automation, key-state writes, or generic input synthesis.
- `input` and `imgui_*` target Dear ImGui plugin UI only; use movement/action tools for gameplay.

## Discover target-plugin features through MCP

- When testing or operating another plugin, do **not** read its local source code or saved source excerpts to discover commands, IPC contracts, callbacks, or behavior.
- Rediscover entry points through MCP: loaded plugin/version, `list_plugin_commands`, `open_plugin_ui`, UI controls, notifications, and runtime IPC metadata. Confirm arguments and target before invoking.
- Do not guess command names, IPC signatures, or callback arguments. If discovery is missing, extend DalamudMCP with a reusable runtime discovery tool first. Reading DalamudMCP's own source and the installed SDK remains permitted.

## Required release after plugin updates

The repository owner authorizes unattended versioning and publication for each completed, validated DalamudMCP plugin update (not docs-only changes or bookkeeping). Follow [docs/releasing.md](docs/releasing.md):

1. Increment `Version` in `src/DalamudMCP/DalamudMCP.csproj`.
2. Add `docs/release-<Version>.md` with matching `## 简体中文` and `## English` sections (changes, actual validation, limits).
3. Push to `main` and follow the `Release and plugin repository` workflow through `sync` (package uploaded once to the source GitHub Release; `NiGuangOwO/DalamudPlugins` stores manifest + `release.json` + regenerated `pluginmaster.json`).
4. Verify the remote index and package hash; treat failures as unfinished (rerun failed jobs or dispatch with `sync_only=true` after diagnosing). Do not launch/reopen the game solely for publication.
