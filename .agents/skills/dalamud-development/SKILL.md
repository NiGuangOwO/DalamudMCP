---
name: dalamud-development
description: Develop and debug Dalamud/FFXIV plugins with live DalamudMCP observations, addon UI nodes and callbacks, IPC, and build verification. Use for runtime investigation or in-game validation (Dalamud 插件开发、游戏内调试); skip unrelated C# work and documentation-only edits.
---

# Develop with DalamudMCP

Use DalamudMCP for live runtime checks and in-game validation; keep source edits and builds in normal dev tools. Respect existing user restrictions on game input, commits, and pushes.

## Keep an installed copy current

At task start, call `get_agent_guidance` (passing `knownRevision` if managed). When local execution and policy allow and the copy is missing or stale:
1. Call `get_agent_guidance(includeBundle=true)` and save the JSON payload and `updaterScript` to temp files.
2. Verify the script SHA-256 against `manifest.files["scripts/sync_skill.py"]`.
3. Run `python <updater> --payload <payload.json> --target <skill-dir> --apply` (see [scripts/sync_skill.py](scripts/sync_skill.py)).
4. Read the updated `SKILL.md` before continuing (refresh client discovery if needed).

Never overwrite custom edits, unknown/newer revisions, symlinks, this repo's canonical source, or project/client config. On conflict or without local execution, read `get_agent_guidance(file="SKILL.md")` for the session and report once.

## Orient and choose tools

- Call `get_client_state` then `get_local_player` first. If unavailable/logged out, continue source/build work and report what cannot be checked.
- Default `compact` mode exposes 15 core tools plus `search_tools`, `invoke_tool`, and `manage_toolsets` to save context (use `search_tools` to discover hidden tools and schemas, `invoke_tool` to call them, or `manage_toolsets` / `?mode=full` / `?toolsets=<csv>` to expand native tool definitions).
- Follow every `tools/list` `nextCursor` page; mutating tools are hidden when `AllowMutatingTools` is off. Refresh all pages on `notifications/tools/list_changed` (HTTP needs `GET /mcp` SSE; stdio needs the updated bridge).
- Use [tool-selection.md](references/tool-selection.md) to pick tools, [gameplay-workflows.md](references/gameplay-workflows.md) for live test sequences, and [native-debugging.md](references/native-debugging.md) for memory/hooks/crashes.
- **Native UI**: Read text with `read_addon_text` first (`list_addon_elements` / `get_addon_strings` for follow-up; `capture` only for pixels). Operate addons only via typed adapters, registered events, or verified `fire_addon_callback` (`dryRun=true` first). Never substitute virtual keys, window messages, coordinate clicks, or desktop automation. `input` / `imgui_*` target Dear ImGui plugin UI only.
- **Addon models & state**: Use `read_addon_model` / `list_addon_actions` / `invoke_addon_action` (15s single-use `snapshotId`, `dryRun=true` default) for supported crafting/gathering/shop/retainer/repair addons. Use `get_party(scope="auto")` for cross-realm rosters, `map_query` for read-only map queries, `get_character_tethers` for live tethers, and `get_item_stat_breakdown` for unsynced item stats.
- **Repo plugins**: Discover exact targets via `plugin_installer_query(action="repositories"|"available")` and `plugin_list`. Poll `operationId` with `plugin_installer_query(action="operation")` to terminal state. See [plugin-installer.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/plugin-installer.md).
- **Local multi-client**: Use `list_local_clients` and `move_local_clients_and_wait` (defaults `dryRun=true`; bind exact `instanceId` and `contentId`). See [local-cooperation.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/local-cooperation.md).

## Develop and verify

- **Local dev plugins**: Call `dev_plugin_query(action="list")` and `dev_plugin_query(action="state")` by exact DLL path before building.
  - When `autoReload=true`, build and call read-only `dev_plugin_query(action="wait")` (require `status=ready`, `buildVerified=true`, matching `buildMvid`).
  - Use `dev_plugin_control(action="load")` only for registration, loading, repairing `enabledInProfile`, or explicit watcher changes (omitted `autoReload` preserves settings). Use `dev_plugin_control(action="reload")` when an already-loaded wrapper misses rebuilt child assemblies.
  - If a same-name online plugin (`isDev=false`) is enabled in `plugin_list`, run `plugin_installer_manage(action="disable")` (exact `internalName` + `expectedVersion`), poll `plugin_installer_query(action="operation")` to terminal success with `stateVerified=true`, confirm it unloaded, then load the local DLL. Preserve the online installation and config.
  - Use `dev_plugin_control` (`set_settings`, `unload`, or `remove` — explicit DLL location only; never deletes files/config). All lifecycle mutations protect the MCP host. After MCP host reload, reconnect and verify `/health.buildMvid`.
- **Verify outcomes**: Always read resulting game/plugin state after dispatch; `fired`/`triggered` alone does not prove success. Clean up temporary probes, observers, and subscriptions.

## Missing capabilities & native debugging

- If the full catalog lacks a needed capability and MCP development is in scope, add a bounded reusable tool, validate against the installed SDK, test offline, verify the running build, do a limited live check, and resume.
- On native access violations, stop that path immediately, analyze offline, reproduce the exact crashing branch in an isolated test, fix and verify before retrying live. See [native-debugging.md](references/native-debugging.md).
- Keep raw character identity, chat, and memory dumps out of shared reports unless required.

## Independent runtime exploration

- `service_list` and `object_access` explore constructed services and managed types/members (`object_access` requires mutation access; release handles explicitly).
- `ffcs_index` discovers native layouts/symbols/wrappers; `ffcs_call` invokes resolved scalar/pointer wrappers only (no virtual/by-ref/struct-by-value; borrowed `byte*` text expires after call).
- `mem_read` / `mem_write` are guarded memory ops; `mem_scan` is bounded to 16 MiB.
- `observe` installs finite `Memwatch`, native `Hook` (no bool ABI), `Managedhook` (requires optional host 0Harmony), or `Hostevent` observers; poll `evidence` via `nextCursor`, then remove observers.
- `input` playback targets Dear ImGui plugin UI only (virtual pointer, preempted by user input; screenshot refs max 15s old).
