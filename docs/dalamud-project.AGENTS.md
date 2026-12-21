# Dalamud runtime development

When a task depends on live FFXIV state, addon UI, plugin IPC, or in-game validation, use DalamudMCP proactively with the `dalamud-development` skill (`.agents/skills/dalamud-development/SKILL.md` or your user-scoped copy). Source-only and docs-only changes need no game session.

- Start live work with `get_client_state` and `get_local_player`. Follow `tools/list` pagination; mutating tools appear only when enabled.
- For local dev plugins, check `get_dev_plugin_state` by exact DLL path first. When `autoReload=true`, use read-only `wait_for_dev_plugin` after building (require `buildVerified=true` and matching `buildMvid`); use `load_dev_plugin` only for registration/loading or explicit watcher changes (omitted `autoReload` preserves settings). Reconnect and check `/health.buildMvid` after MCP host reload.
- Operate native addons only via verified callbacks, registered events, or typed adapters (add an adapter if missing). Never fall back to virtual keys, coordinate clicks, desktop automation, or generic input synthesis. `input` and `imgui_*` target Dear ImGui plugin UI only.
- Use `get_combat_snapshot` / `sample_combat_frames` for combat timing and `analyze_combat_recording` for retained encounters.
- Always verify resulting game/plugin state after dispatch. If MCP is unavailable, continue independent source/build work and report what could not be verified.
- Follow project/user restrictions on game input, computer use, commits, and pushes.
