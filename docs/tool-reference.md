# Tool reference

English | [简体中文](tool-reference.zh-CN.md) · [Back to README](../README.md)

Overview of all 104 registered tools (consolidated from 205 while preserving read/write separation). Default exposure mode is `compact`: `tools/list` initially returns 15 core tools plus 3 meta-tools (`search_tools`, `invoke_tool`, `manage_toolsets`). Override per session with `?mode=full` / `?mode=toolsets` / `?toolsets=<csv>` or bridge CLI flags; follow `nextCursor` when paging `tools/list`. Mutating tools appear only when `AllowMutatingTools` is enabled.

## Exposure meta-tools (`compact` / `toolsets` modes)

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `search_tools` | Search the full visible catalog by keyword or toolset (returns schemas on demand). | `query`, `toolset`, `limit` |
| `invoke_tool` | Invoke any visible non-core tool without expanding `tools/list`. | `name`, `arguments` |
| `manage_toolsets` | List, enable, disable, or reset optional toolset groups for the session. | `action` (`list`/`enable`/`disable`/`reset`), `toolsets` |

## Development & runtime exploration

| Area | Tools | Notes |
| --- | --- | --- |
| Dev build readiness | `dev_plugin_query` (`list`/`state`/`wait`), `dev_plugin_control` (`load`/`reload`/`set_settings`/`unload`/`remove`) | See [addon-probes-and-dev-loader.md](addon-probes-and-dev-loader.md) and [dev-plugin-management.md](dev-plugin-management.md). |
| Plugin discovery | `list_plugin_commands`, `open_plugin_ui` | See [runtime-plugin-discovery.md](runtime-plugin-discovery.md). |
| Logs & holdings | `get_dalamud_log`, `search_item_holdings` | See [dalamud-logs.md](dalamud-logs.md) and [item-holdings.md](item-holdings.md). |
| Agent guidance | `get_agent_guidance` | Bundled skill manifest, ZIP, and updater; see [agent-guidance.md](agent-guidance.md). |
| Runtime internals | `service_list`, `object_access`, `ffcs_index`, `ffcs_call`, `mem_read`, `mem_write`, `mem_scan`, `observe`, `evidence`, `control` (`State`/`Threads`/`Trace`) | See [runtime-explorer.md](runtime-explorer.md). |
| Capture & input | `capture` (supports `area`, `save`, `ttlSeconds`, `allowCached`, `includeImage`, `imageContent`, `screenshot`, `region`, `maxDimension`), `input` | Windows Graphics Capture + Dear ImGui input. Prefer `read_addon_text` for native UI text. |
| Local cooperation | `list_local_clients`, `move_local_clients_and_wait` | See [local-cooperation.md](local-cooperation.md). |

## Specialized native tools

| Area | Tools | Docs |
| --- | --- | --- |
| Map, tethers & item stats | `map_query` (`convert`/`flags`/`nearest_aetheryte`), `get_character_tethers`, `get_item_stat_breakdown` | [read-only-state.md](read-only-state.md) |
| Addon models & actions | `read_addon_model`, `list_addon_actions`, `invoke_addon_action` | [addon-models.md](addon-models.md) |
| Menus, checkboxes, text, numbers | `select_addon_menu_item`, `set_addon_checkbox`, `set_addon_text_input`, `set_addon_numeric_input` | [menu-selection.md](menu-selection.md) · [checkboxes.md](checkboxes.md) · [native-text-input.md](native-text-input.md) · [native-numeric-input.md](native-numeric-input.md) |
| Context menus, dropdowns, lists | `open_addon_context_menu`, `get_inventory_context`, `get_addon_dropdown`, `addon_dropdown_control` (`set_open`/`select_item`), `get_addon_list_row`, `activate_addon_list_row` | [inventory-context-menu.md](inventory-context-menu.md) · [native-dropdown.md](native-dropdown.md) · [native-list-rows.md](native-list-rows.md) |
| Map state & dispatch | `get_map_state`, `get_addon_native_dispatch` | [map-state.md](map-state.md) · [native-dispatch.md](native-dispatch.md) |
| Workflows | `interact_with_npc`, `click_addon_button_and_wait`, `reset_striking_dummy_enmity` | [gameplay-workflows.md](../.agents/skills/dalamud-development/references/gameplay-workflows.md) |

See also: [native-image-parts.md](native-image-parts.md), [native-click-parameters.md](native-click-parameters.md), [native-key-input.md](native-key-input.md).

## Client & session

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_client_state` | Login state, territory, map, instance, language, PvP/GPose, and conditions. Call first. | none |
| `get_local_player` | Player identity, world, job, level, HP/MP, position, statuses, and `PlayerState` data. | none |
| `get_position` | Cheap world x/y/z, rotation, bearing, territory/map, and travel flags. | `towardGameObjectId` |
| `get_conditions` | Active `ConditionFlag`s plus common boolean shortcuts. | none |
| `get_unlock_state` | Unlock status for mounts, minions, emotes, quests, recipes, achievements, etc. | `type` (23 values), `id` |
| `get_player_info` | Read one player section: attributes, jobs, currency, titles/achievements, aetherytes, job gauge, cooldowns, buddies, or duty state. Currency includes Sacks of Nuts, scrips, and content balances. `currencyCoverage` reports readable sources, and manager-backed entries have a null `slot`. An absent entry does not confirm a zero balance. See [ability-gearset-state.md](ability-gearset-state.md). | `section` (`attributes`/`job_levels`/`currency`/`titles_achievements`/`aetherytes`/`job_gauge`/`cooldowns`/`buddy_list`/`duty_state`), `titleId`, `achievementId`, `max` |

## Game objects

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_game_objects` | Objects in the object table (works logged out; distances need local player). | `objectKind`, `nameContains`, `maxDistance`, `detailed`, `max` |
| `find_game_object` | Look up by ID or exact name (returns name alternatives). | `entityId`, `gameObjectId`, `name` |
| `get_party` | Local party or cross-realm groups (`auto` prefers active cross-realm). | `scope` (`auto`, `local`, `crossRealm`) |
| `get_world_state` | Read targets, active FATEs, nearby alive Battle NPCs, or raw object-table addresses/counts. | `section` (`targets`/`fates`/`nearby_enemies`/`object_table_info`), `fateId`, `radius`, `max` |

## Inventory, gear & abilities

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_inventory` | Four main carried bags (`bags`, default) or currently equipped gear (`equipment`). | `section` (`bags`/`equipment`) |
| `get_armoury_inventory` | Live armoury capacities/items and carried equipment categories. | none |
| `move_inventory_item_to_armoury` | Move one carried item to armoury via native context menu (`dryRun=true` default). See [armoury-transfers.md](armoury-transfers.md). | `container`, `slot`, `expectedItemId`, `dryRun` |
| `search_item_holdings` | Search bags, gear, armoury, saddlebags, and visited retainers. | `itemId` or `name`, `contains`, `isHq`, `scopes`, `includeCached`, `offset`, `maxResults` |
| `get_gearsets` | Saved gearsets (all 100 sparse slots) and active `equipmentMatches`. | none |

## Game data (Excel)

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `game_data` | List Excel sheets, inspect sheet metadata, search text columns, or read one row by ID (up to 120 columns; refs as `{"rowId": n}`). | `action` (`list_sheets`/`sheet_info`/`search`/`row`), `sheet`, `query`, `exact`, `filter`, `max`, `rowId`, `subrowId` |
| `lookup_game_entity` | Look up one Item, Action, Status, TerritoryType, or ClassJob by `id` or `name` (omit `id` for `class_job` to list all). | `kind` (`item`/`action`/`status`/`territory`/`class_job`), `id`, `name`, `contains` |

## Raw memory & direct structs

Formats for `memory_read`: `hexdump`, `bytes`, `u8`–`u64`, `i8`–`i64`, `f32`, `f64`, `bool`, `string`, `utf16`, `pointer`. Pass addresses as `"0x..."` hex strings.

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `memory_read` | Read absolute address (max 4096 bytes/scalar), dereference pointer chain (max 16 offsets), or read game object + offset. | `action` (`address`/`pointer_chain`/`object`), `address`, `format`, `valueFormat`, `length`, `offsets`, `entityId`, `objectIndex`, `localPlayer`, `offset` |
| `memory_inspect` | OS memory-region flags (up to 64 spanning regions), module base/sections, or `??` wildcard signature scan. | `action` (`region`/`module_info`/`scan_signature`), `address`, `length`, `section`, `signature`, `maxResults` |
| `get_active_statuses` | Read 60-slot `StatusManager` (preserving native slot indices and headers). | `address`, `entityId`, `objectIndex`, `localPlayer`, `max` |

## Native UI & probes

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `addon_window` | Open or close allowlisted system addons (Inventory uses `UIModule` with readback). See [inventory-ui.md](inventory-ui.md). | `action` (`open`/`close`), `addon` |
| `get_addon_state` | Active state of allowlisted addons (Inventory reads actual window state). | none |
| `list_loaded_addons` | List exact names/IDs of loaded native addons. | `nameContains`, `visibleOnly`, `max` |
| `list_addon_elements` | Search nodes in any loaded addon (prefer `detail=compact`, `visibleOnly`). See [addon-queries.md](addon-queries.md). | `addon`/`addonId`, `label`, `containsMatch`, `componentType`, `visibleOnly`, `enabledOnly`, `clickableOnly`, `detail`, `allNodes`, `maxDepth`, `maxNodes` |
| `read_addon_text` | Preferred read-only native UI text (visible labels + string `AtkValue`s). See [addon-text.md](addon-text.md). | `addon`/`addonId`, `contains`, `visibleOnly`, `includeNodeText`, `includeAtkValues`, `maxNodeTexts`, `maxValueTexts`, `maxTextLength`, `maxDepth` |
| `get_addon_strings` | Raw `AtkValue` table entries. | `addon`/`addonId`, `maxValues`, `stringsOnly` |
| `addon_node_probe` | Node geometry, transforms, visibility, animations, `AtkValue`s, and Image atlas metadata (single snapshot or multi-frame sample). | `action` (`snapshot`/`sample`), `addon`, `nodeIds`, `componentId`/`componentPath`, `frames`, `intervalFrames` |
| `click_addon_element` | Dispatch one UI event via addon vtable (or list `index`). | `addon`/`addonId`, `nodeId`/`index`, `componentPath`, `event`, `param` |
| `click_addon_when_node_matches` | Watch frames and click once on width, x/y anchor, or local rotation match. | `addon`, `observeNodeId`, `clickNodeId`, `componentPath`, bounds/axis, guards |
| `fire_addon_callback` | Call `AtkUnitBase.FireCallback` with verified payload (`dryRun` supported). | `addon`, `addonId`, `values`, `types`, `strings`, `close`, `dryRun` |
| `duty_finder_query` | Read Duty Finder queue state or `AddonContentsFinder.DutyList` entries. | `action` (`state`/`list`), `addon`, `addonId`, `maxItems`, `includeNames` |
| `duty_finder_control` | Open/highlight duty, check highlighted duty (`dryRun=true` default), or toggle duty group. | `action` (`open`/`check`/`select_group`), `cfc`, `unrestricted`, `hideIfShown`, `addon`, `addonId`, `expectedName`, `dryRun` |
| `addon_probe_control` | Hook/unhook `ReceiveEvent` on an addon, a node's first listener, or global `FireCallback`. | `probe` (`receive_event`/`receive_event_listener`/`callback`), `action` (`enable`/`disable`), `addon`/`addonId`, `nodeId` |
| `addon_probe_dump` | Dump captured `ReceiveEvent` or `FireCallback` invocations. | `probe` (`receive_event`/`callback`) |

## Dear ImGui

Targets Dear ImGui plugin UI only (virtual pointer; never moves the OS cursor; preempted by user input). See [imgui-input.md](imgui-input.md) and [imgui-metrics.md](imgui-metrics.md).

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `imgui_query` | Read pointer/focus/scheduler state (`state`) or list ImGui windows (`windows`). | `action` (`state`/`windows`), `contains`, `onlyActive`, `onlyVisible`, `max` |
| `imgui_frame` | Completed-frame counters (`metrics`), window layout/draw commands (`layout`), or wait frames (`wait`). | `action` (`metrics`/`layout`/`wait`), `windowId`, `childOffset`, `childLimit`, `drawCommandOffset`, `drawCommandLimit`, `includeMeshBounds`, `frames` |
| `imgui_input` | Virtual pointer move/click/scroll, key chords, bounded key-down leases (`holdMs`), UTF-8 text, hover grid, or cancel pending input. | `action` (`mouse_move`/`mouse_click`/`mouse_scroll`/`key_press`/`key`/`text`/`hover_grid`/`cancel`), `x`, `y`, `button`, `double`, `deltaX`, `deltaY`, `key`, `ctrl`, `shift`, `alt`, `down`, `holdMs`, `text`, `charsPerFrame`, `x0`/`y0`/`x1`/`y1`, `cols`, `rows`, `settleFrames`, `expectedWindow`, `expectedId` |

## Character control, movement & chat

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `execute_action` | Use an Action skill (optional readiness wait & guards). | `actionId`/`actionName`, `targetObjectId`, `dryRun`, guards, `readyWaitMs` |
| `equip_gearset` | Equip/reapply a saved gearset and confirm item IDs/HQ. | `gearsetId`, `name` |
| `set_target` | Set target (or set/clear focus target with `focus=true`) by ID or name. | `targetObjectId`, `targetName`, `focus` |
| `character_control` | Run duty/general action, interact with target, dismount, cancel cast, accept raise, toggle sprint/autorun, jump, or face target. | `action` (`duty_action`/`general_action`/`interact_target`/`dismount`/`cancel_cast`/`accept_raise`/`toggle_sprint`/`jump`/`toggle_autorun`/`face_target`), `slot`, `actionId` |
| `nav_move` | Start Navex/vnavmesh route to coords, object ID, closest named object, or cancel active movement. | `action` (`position`/`entity`/`nearby`/`stop`), `x`/`y`/`z`, `gameObjectId`, `name`, `maxDistance`, `includePlayers`, `allowFlight` |
| `move_and_wait` | Bounded Navex/vnavmesh route with arrival verification. | `expectedTerritoryId`, `position` or `gameObjectId`+`expectedBaseId`, `mode`, `arrivalRadius`, `dismountOnArrival`, `timeoutMs`, `dryRun` |
| `teleport_to_aetheryte` | Teleport to an unlocked aetheryte (normal gil cost). | `aetheryteId`, `name`, `territoryId`, `subIndex` |
| `send_chat` / `slash_command` | Ordinary chat (rejects leading `/`) vs. slash commands. See [chat-command-separation.md](chat-command-separation.md). | `message`, `channel`, `target` / `command` |
| `set_game_window_state` | Minimize/restore game window (works logged out). | `state` |

## IPC, events, logs & quests

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `plugin_bridge_query` | List IPC endpoints, read pushed IPC data (newest first), or subscribe/poll/unsubscribe per-key push queues. | `action` (`list_endpoints`/`query_push`/`subscribe`/`poll`/`unsubscribe`), `pluginName`, `key`, `count`, `capacity`, `maxItems` |
| `plugin_ipc` | Register or invoke declared IPC endpoints (`call` checks strict JSON arg types). See [ipc-string-queries.md](ipc-string-queries.md). | `action` (`register`/`call`), `pluginName`, `methodName`, `signature`, `description`, `value` |
| `events` | Query recent game events newest-first (`query`) or wait for matching event newer than `afterId` (`wait`). | `action` (`query`/`wait`), `types`, `count`, `since`, `before`, `afterId`, `timeoutMs` |
| `event_config` | Read (`get`) or update (`configure`) event collector categories, ranges, and throttle. | `action` (`get`/`configure`), `playerStats`, `targetStats`, `objectRange`, `objectTypes`, `nearbyPlayerRange`, `combatEvents`, `systemEvents`, `throttleMs` |
| `get_chat_log` | Buffered game chat (1000 entries; `lastId` → `afterId`). | `count`, `chatType`, `sender`, `contains`, `afterId`, `since`, `before` |
| `get_quests` | Quest step (all client languages), offered quests, or tribal quota/reputation. | `action` (`status`/`available`/`tribal`), `questId`, `query`, `nameContains`, `maxResults` |

## Combat recording & network capture

- **Combat diagnostics & recording** ([combat-diagnostics.md](combat-diagnostics.md), [combat-recording.md](combat-recording.md)):
  - `combat_frames` (`snapshot`/`sample`)
  - `combat_recording_configure` (mutating)
  - `combat_recording_query` (`status`/`list`/`wait`/`read`/`analyze`/`export`)
- **Network capture & schemas** ([network-packets.md](network-packets.md), [packet-schemas.md](packet-schemas.md)):
  - `network_capture_control` (mutating: `start`/`stop`/`refresh_opcodes`)
  - `network_capture_inspect` (`status`/`list`/`read`/`parse`/`decode`/`compare`)
  - `network_reference` (`opcode_lookup`/`packet_schema`/`check_updates`)

## Installed plugins & repositories

See [plugin-installer.md](plugin-installer.md). Mutating installer ops return `operationId`; poll `plugin_installer_query(action=operation)` to terminal state.

| Tool | Description | Parameters |
| --- | --- | --- |
| `plugin_list` / `plugin_describe` | Installed plugins and full manifest details. | `query`, `cursor`, `limit` / `pluginName`, `isDev` |
| `plugin_installer_query` | List configured/runtime repos, browse installable catalog, or read operation status. | `action` (`repositories`/`available`/`operation`), `query`, `repositoryUrl`, `cursor`, `limit`, `operationId` |
| `plugin_installer_manage` | Manage third-party repositories or install/uninstall/disable repository plugins (refuses MCP host). | `action` (`add_repository`/`remove_repository`/`set_repository_enabled`/`refresh_repositories`/`install`/`uninstall`/`disable`), `url`, `enabled`, `internalName`, `repositoryUrl`, `expectedVersion`, `testing` |
