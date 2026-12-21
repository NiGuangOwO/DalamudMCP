# Tool reference

English | [简体中文](tool-reference.zh-CN.md) · [Back to README](../README.md)

Overview of principal tools. The running server's `tools/list` (follow `nextCursor`) is authoritative for exact schemas; mutating tools appear only when `AllowMutatingTools` is enabled.

## Development & runtime exploration

| Area | Tools | Notes |
| --- | --- | --- |
| Dev build readiness | `list_dev_plugins`, `get_dev_plugin_state`, `wait_for_dev_plugin`, `load_dev_plugin`, `reload_dev_plugin`, `set_dev_plugin_settings`, `unload_dev_plugin`, `remove_dev_plugin` | See [addon-probes-and-dev-loader.md](addon-probes-and-dev-loader.md) and [dev-plugin-management.md](dev-plugin-management.md). |
| Plugin discovery | `list_plugin_commands`, `open_plugin_ui` | See [runtime-plugin-discovery.md](runtime-plugin-discovery.md). |
| Logs & holdings | `get_dalamud_log`, `search_item_holdings` | See [dalamud-logs.md](dalamud-logs.md) and [item-holdings.md](item-holdings.md). |
| Agent guidance | `get_agent_guidance` | Bundled skill manifest, ZIP, and updater; see [agent-guidance.md](agent-guidance.md). |
| Runtime internals | `service_list`, `object_access`, `ffcs_index`, `ffcs_call`, `mem_read`, `mem_write`, `mem_scan`, `observe`, `evidence`, `control`, `trace`, `data` | See [runtime-explorer.md](runtime-explorer.md). |
| Capture & input | `capture`, `capture_game_screenshot`, `input` | Windows Graphics Capture + Dear ImGui input. Prefer `read_addon_text` for native UI text. |
| Local cooperation | `list_local_clients`, `move_local_clients_and_wait` | See [local-cooperation.md](local-cooperation.md). |

## Specialized native tools

| Area | Tools | Docs |
| --- | --- | --- |
| Map, tethers & item stats | `convert_map_coordinates`, `get_map_flags`, `find_nearest_aetheryte`, `get_character_tethers`, `get_item_stat_breakdown` | [read-only-state.md](read-only-state.md) |
| Addon models & actions | `read_addon_model`, `list_addon_actions`, `invoke_addon_action` | [addon-models.md](addon-models.md) |
| Menus, checkboxes, text, numbers | `select_addon_menu_item`, `set_addon_checkbox`, `set_addon_text_input`, `set_addon_numeric_input` | [menu-selection.md](menu-selection.md) · [checkboxes.md](checkboxes.md) · [native-text-input.md](native-text-input.md) · [native-numeric-input.md](native-numeric-input.md) |
| Context menus, dropdowns, lists | `open_addon_context_menu`, `get_inventory_context`, `get_addon_dropdown`, `set_addon_dropdown_open`, `select_addon_dropdown_item`, `get_addon_list_row`, `activate_addon_list_row` | [inventory-context-menu.md](inventory-context-menu.md) · [native-dropdown.md](native-dropdown.md) · [native-list-rows.md](native-list-rows.md) |
| Map state & dispatch | `get_map_state`, `get_addon_native_dispatch` | [map-state.md](map-state.md) · [native-dispatch.md](native-dispatch.md) |
| Workflows | `interact_with_npc`, `click_addon_button_and_wait`, `reset_striking_dummy_enmity` | [gameplay-workflows.md](../.agents/skills/dalamud-development/references/gameplay-workflows.md) |

See also: [native-image-parts.md](native-image-parts.md), [native-click-parameters.md](native-click-parameters.md), [native-key-input.md](native-key-input.md).

## Client & session

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_client_state` | Login state, territory, map, instance, language, PvP/GPose, and conditions. Call first. | none |
| `get_local_player` | Player identity, world, job, level, HP/MP, position, statuses, and `PlayerState` data. | none |
| `get_position` | Cheap world x/y/z, rotation, bearing, territory/map, and travel flags. | `towardGameObjectId` |
| `get_player_attributes` | Character-sheet attributes (with gear) plus six base primary stats. | none |
| `get_job_levels` | Level, XP, and unlock status per class/job. | none |
| `get_conditions` | Active `ConditionFlag`s plus common boolean shortcuts. | none |
| `get_currency` | Gil, seals, wolf marks, gold saucer coins, tomestones, scrips, and clusters. | none |
| `get_titles_and_achievements` | Single title/achievement detail or summary counts. | `titleId`, `achievementId` |
| `get_unlock_state` | Unlock status for mounts, minions, emotes, quests, recipes, achievements, etc. | `type` (23 values), `id` |
| `get_aetherytes` | Unlocked teleport destinations, gil cost, territory, and favourite flag. | `max` |

## Game objects

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_game_objects` | Objects in the object table (works logged out; distances need local player). | `objectKind`, `nameContains`, `maxDistance`, `detailed`, `max` |
| `find_game_object` | Look up by ID or exact name (returns name alternatives). | `entityId`, `gameObjectId`, `name` |
| `get_party` | Local party or cross-realm groups (`auto` prefers active cross-realm). | `scope` (`auto`, `local`, `crossRealm`) |
| `get_targets` | Hard, focus, soft, mouseover, previous, and GPose targets. | none |
| `get_fates` | Active FATEs in the current zone. | `fateId` |
| `get_nearby_enemies` | Alive Battle NPCs within radius, sorted by distance. | `radius`, `max` |
| `get_object_table_info` | Raw object-table addresses and per-array entry counts. | none |

## Inventory, companions, gear & abilities

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `get_inventory` | Four main carried bags (capped at 200 entries). | none |
| `get_armoury_inventory` | Live armoury capacities/items and carried equipment categories. | none |
| `move_inventory_item_to_armoury` | Move one carried item to armoury via native context menu (`dryRun=true` default). See [armoury-transfers.md](armoury-transfers.md). | `container`, `slot`, `expectedItemId`, `dryRun` |
| `search_item_holdings` | Search bags, gear, armoury, saddlebags, and visited retainers. | `itemId` or `name`, `contains`, `isHq`, `scopes`, `includeCached`, `offset`, `maxResults` |
| `get_equipment` | Currently equipped gear with durability and spiritbond. | none |
| `get_buddy_list` | Chocobo, pet, and trust buddies. | none |
| `get_duty_state` | Duty status and bound content-finder condition. | none |
| `get_gearsets` | Saved gearsets (all 100 sparse slots) and active `equipmentMatches`. | none |
| `get_cooldowns` | Job, class, and role actions with active recharge (excludes GCD-only). See [ability-gearset-state.md](ability-gearset-state.md). | none |

## Game data (Excel)

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `search_game_data` | Search text columns of an Excel sheet. | `sheet`, `query`, `exact`, `max` |
| `get_game_data_row` | Read one row by ID (up to 120 columns; refs as `{"rowId": n}`). | `sheet`, `rowId`, `subrowId` |
| `list_game_data_sheets` | List Excel sheet names. | `filter`, `max` |
| `get_game_data_sheet_info` | Sheet row/column counts and searchable text columns. | `sheet` |
| `get_item` | Common item fields. | `itemId`, `name`, `contains` |
| `get_action` | Action fields (`ActionTransient` description may be absent). | `actionId`, `name` |
| `get_status` | Status fields, max stacks, and lock/dispel flags. | `statusId`, `name` |
| `get_territory` | Territory names, map, PvP, and mount/stealth flags. | `territoryId`, `name` |
| `get_class_job` | Class/job definitions (omit ID to list all). | `classJobId` |

## Raw memory & direct structs

Formats for `read_memory`/`read_object_memory`: `hexdump`, `bytes`, `u8`–`u64`, `i8`–`i64`, `f32`, `f64`, `bool`, `string`, `utf16`, `pointer`. Pass addresses as `"0x..."` hex strings.

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `read_memory` | Read absolute address as hexdump (max 4096 bytes) or scalar. | `address`, `format`, `length` |
| `query_memory_region` | OS memory-region flags (up to 64 spanning regions). | `address`, `length` |
| `read_pointer_chain` | Dereference pointer chain (max 16 offsets) with step trace. | `address`, `offsets`, `valueFormat` |
| `get_module_info` | Module base, size, and `.text`/`.data`/`.rdata` sections. | none |
| `scan_signature` | Scan section for `??` wildcard pattern. | `signature`, `section`, `maxResults` |
| `read_object_memory` | Read memory relative to a resolved object address. | `entityId`, `objectIndex`, `localPlayer`, `address`, `offset`, `length`, `format` |
| `get_job_gauge` | Read `JobGaugeManager` gauge fields and raw bytes. | none |
| `get_active_statuses` | Read 60-slot `StatusManager` (preserving native slot indices and headers). | `address`, `entityId`, `objectIndex`, `localPlayer`, `max` |

## Native UI & probes

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `open_addon` / `close_addon` | Open/close allowlisted system addons (Inventory uses `UIModule` with readback). See [inventory-ui.md](inventory-ui.md). | `addon` |
| `get_addon_state` | Active state of allowlisted addons (Inventory reads actual window state). | none |
| `list_loaded_addons` | List exact names/IDs of loaded native addons. | `nameContains`, `visibleOnly`, `max` |
| `list_addon_elements` | Search nodes in any loaded addon (prefer `detail=compact`, `visibleOnly`). See [addon-queries.md](addon-queries.md). | `addon`/`addonId`, `label`, `containsMatch`, `componentType`, `visibleOnly`, `enabledOnly`, `clickableOnly`, `detail`, `allNodes`, `maxDepth`, `maxNodes` |
| `read_addon_text` | Preferred read-only native UI text (visible labels + string `AtkValue`s). See [addon-text.md](addon-text.md). | `addon`/`addonId`, `contains`, `visibleOnly`, `includeNodeText`, `includeAtkValues`, `maxNodeTexts`, `maxValueTexts`, `maxTextLength`, `maxDepth` |
| `get_addon_strings` | Raw `AtkValue` table entries. | `addon`/`addonId`, `maxValues`, `stringsOnly` |
| `get_addon_node_snapshot` / `sample_addon_nodes` | Node geometry, transforms, visibility, animations, `AtkValue`s, and Image atlas metadata. | `addon`, `nodeIds`, `componentPath`, `frames`, `intervalFrames` |
| `click_addon_element` | Dispatch one UI event via addon vtable (or list `index`). | `addon`/`addonId`, `nodeId`/`index`, `componentPath`, `event`, `param` |
| `click_addon_when_node_matches` | Watch frames and click once on width, x/y anchor, or local rotation match. | `addon`, `observeNodeId`, `clickNodeId`, `componentPath`, bounds/axis, guards |
| `fire_addon_callback` | Call `AtkUnitBase.FireCallback` with verified payload (`dryRun` supported). | `addon`, `addonId`, `values`, `types`, `strings`, `close`, `dryRun` |
| `probe_receive_event_enable` / `enable_listener` / `disable` / `dump` | Hook and dump `ReceiveEvent` calls on an addon or node listener. | `addon`/`addonId`, `nodeId` |
| `probe_callback_enable` / `disable` / `dump` | Hook and dump global `FireCallback` invocations. | none |

## Dear ImGui

Targets Dear ImGui plugin UI only (virtual pointer; never moves the OS cursor; preempted by user input). See [imgui-input.md](imgui-input.md) and [imgui-metrics.md](imgui-metrics.md).

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `imgui_state` | Pointer, focus, hovered/active/nav IDs, `inputScheduler`, `physicalCursor`. | none |
| `imgui_windows` | List ImGui windows with ID, pos, size, and flags. | `contains`, `onlyActive`, `onlyVisible`, `max` |
| `imgui_metrics` / `imgui_window_layout` | Completed-frame counters, layout/clip rects, children, draw commands. | `windowId`, `childOffset`, `childLimit`, `drawCommandOffset`, `drawCommandLimit`, `includeMeshBounds` |
| `imgui_mouse_move` / `click` / `scroll` | Virtual pointer move, click, and wheel events. | `x`, `y`, `button`, `double`, `deltaX`, `deltaY`, `settleFrames`, `expectedWindow`, `expectedId` |
| `imgui_key_press` / `imgui_key` / `imgui_text` | Key chords, bounded key-down leases (`holdMs`), and UTF-8 text input. | `key`, `ctrl`, `shift`, `alt`, `down`, `holdMs`, `text`, `charsPerFrame` |
| `imgui_hover_grid` | Sample hovered window/ID over a `cols x rows` grid. | `x0`, `y0`, `x1`, `y1`, `cols`, `rows`, `settleFrames` |
| `imgui_cancel_input` / `imgui_wait` | Cancel pending input / wait frames. | `frames` |

## Character control, movement & chat

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `execute_action` | Use an Action skill (optional readiness wait & guards). | `actionId`/`actionName`, `targetObjectId`, `dryRun`, guards, `readyWaitMs` |
| `equip_gearset` | Equip/reapply a saved gearset and confirm item IDs/HQ. | `gearsetId`, `name` |
| `use_duty_action` / `use_general_action` | Fire duty slot (1/2) or general action by ID. | `slot` / `actionId` |
| `set_target` / `set_focus_target` | Set (or clear focus) target by ID or name. | `targetObjectId`, `targetName` |
| `interact_with_target` / `face_target` | Interact with or face current hard target. | none |
| `dismount` / `cancel_cast` / `accept_raise` / `toggle_sprint` / `jump` / `toggle_autorun` | Common character actions. | none |
| `move_to_entity` / `move_to_nearby_targetable_object` / `move_to_position` | Start Navex/vnavmesh route without waiting. | target/coords, `allowFlight`, `maxDistance`, `includePlayers` |
| `move_and_wait` | Bounded Navex/vnavmesh route with arrival verification. | `expectedTerritoryId`, `position` or `gameObjectId`+`expectedBaseId`, `mode`, `arrivalRadius`, `dismountOnArrival`, `timeoutMs`, `dryRun` |
| `stop_movement` | Cancel active Navex/vnavmesh auto-move. | none |
| `teleport_to_aetheryte` | Teleport to an unlocked aetheryte (normal gil cost). | `aetheryteId`, `name`, `territoryId`, `subIndex` |
| `send_chat` / `slash_command` | Ordinary chat (rejects leading `/`) vs. slash commands. See [chat-command-separation.md](chat-command-separation.md). | `message`, `channel`, `target` / `command` |
| `manage_plugin` | Legacy chat-command lifecycle helper (`load` verifies dev build). | `action`, `pluginName`, `filePath` |
| `set_game_window_state` | Minimize/restore game window (works logged out). | `state` |

## IPC, events, logs & quests

| Tool | Description | Notable parameters |
| --- | --- | --- |
| `query_push_data` | Read pushed IPC payloads (newest first). | `key`, `count` |
| `register_ipc_endpoint` / `list_ipc_endpoints` / `call_plugin_ipc` | Register, list, and invoke declared IPC endpoints (`call_plugin_ipc` is mutating; strict JSON arg types). See [ipc-string-queries.md](ipc-string-queries.md). | `pluginName`, `methodName`, `signature`, `description`, `value` |
| `plugin_data_subscribe` / `poll` / `unsubscribe` | Queue/drain pushed IPC payloads by key. | `key`, `capacity`, `maxItems` |
| `query_events` / `events_wait` / `configure_event_collection` / `get_event_config` | Game event ring buffer (2000 entries, throttled 500 ms default). | `types`, `count`, `afterId`, `since`, `before`, `timeoutMs` |
| `get_chat_log` | Buffered game chat (1000 entries; `lastId` → `afterId`). | `count`, `chatType`, `sender`, `contains`, `afterId`, `since`, `before` |
| `get_quest_status` / `get_available_quests` / `get_tribal_quest_state` | Quest step (all client languages), offered quests, and tribal quota/reputation. | `questId`, `query`, `nameContains`, `maxResults` |

## Combat recording & network capture

- **Combat diagnostics & recording** ([combat-diagnostics.md](combat-diagnostics.md), [combat-recording.md](combat-recording.md)): `get_combat_snapshot`, `sample_combat_frames`, `analyze_combat_recording`, `combat_recording_configure`, `combat_recording_status`, `combat_recording_list`, `combat_recording_read`, `combat_recording_wait`, `combat_recording_export`.
- **Network capture & schemas** ([network-packets.md](network-packets.md), [packet-schemas.md](packet-schemas.md)): `network_capture_status`, `network_capture_start`, `network_capture_stop`, `network_capture_list`, `network_capture_read`, `network_capture_decode`, `network_capture_parse`, `network_capture_compare`, `network_opcode_lookup`, `network_opcode_refresh`, `network_packet_schema`, `network_packet_schema_check_updates`.

## Installed plugins & repositories

See [plugin-installer.md](plugin-installer.md). Repository/install/uninstall/disable ops return `operationId`; poll `get_plugin_operation` to terminal state.

| Tool | Description | Parameters |
| --- | --- | --- |
| `plugin_list` / `plugin_describe` | Installed plugins and full manifest details. | `query`, `cursor`, `limit` / `pluginName`, `isDev` |
| `list_plugin_repositories` / `list_available_plugins` | Configured/runtime repos and installable catalog. | `query`, `repositoryUrl`, `cursor`, `limit` |
| `add_plugin_repository` / `remove_plugin_repository` / `set_plugin_repository_enabled` / `refresh_plugin_repositories` | Manage third-party repos and refresh. | `url`, `enabled` |
| `install_plugin` / `uninstall_plugin` / `disable_repository_plugin` | Install, uninstall, or disable/unload a repo plugin (keeps files/config). | `internalName`, `repositoryUrl`, `expectedVersion`, `testing` |
| `get_plugin_operation` | Read running/terminal operation status. | `operationId` |
