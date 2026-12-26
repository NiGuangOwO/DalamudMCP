# Choose tools by question

Use connected tool schemas for exact arguments, limits, and defaults.

| Question | Tools & notes |
| --- | --- |
| Is the client ready? | `get_client_state`, `get_local_player`, `get_conditions` |
| Currency balances | `get_player_info(section="currency")` reads Sacks of Nuts, scrips, and other tracked balances. Check `currencyCoverage`. An absent balance is unknown. |
| Position & travel | `get_position` (cheap transform + `mounted`/`inFlight`). `move_and_wait` verifies arrival (prefers flight outdoors; stops only its own route). `nav_move` (`position`/`entity`/`nearby`/`stop`) starts or cancels a route without waiting. |
| Abilities & gearsets | `get_player_info(section="cooldowns")` (excludes GCD-only; check `remainingSeconds`, `nextChargeInSeconds`, `fullRechargeSeconds`). `get_gearsets` scans all 100 sparse slots. `equip_gearset` reapplies even active sets and confirms IDs/HQ (not dyes/glamour/materia). `execute_action` defaults to hard target. |
| Target-plugin entry points | `plugin_list` / `plugin_describe`, `list_plugin_commands` (includes hidden help), `open_plugin_ui`. Do not read target-plugin source. |
| Tribal quests | `get_quests(action="tribal")` (allowance, rank/reputation, daily ledger). Confirm offered quests in live NPC UI. |
| Nearby objects | `get_game_objects`, `find_game_object`, `get_world_state` (`targets`/`fates`/`nearby_enemies`/`object_table_info`). Re-resolve after zone/process changes. |
| Map coordinates & crystals | `map_query` (`convert`/`flags`/`nearest_aetheryte`; exact `mapId`; planar distance, not route; shard unlocks unknown). `get_map_state` reads current/selected maps and static markers (`nativeX`/`nativeY` are not world coords). |
| Character tethers | `get_character_tethers` (64-bit `gameObjectId` strings; check `complete`, `unknownSources`, `truncated`). |
| Equipment stats | `get_item_stat_breakdown` (unmelded template or live physical slot; unsynced base/HQ/materia/caps/overflow). |
| Game data (Excel) | `game_data` (`list_sheets`/`sheet_info`/`search`/`row`), `lookup_game_entity` (`item`/`action`/`status`/`territory`/`class_job`). |
| Item holdings | `search_item_holdings` (bags, equipment, armoury, saddlebags, visited retainers; session-only snapshots, unvisited = unknown). See [item-holdings.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/item-holdings.md). |
| Move gear to armoury | `get_armoury_inventory`, then `move_inventory_item_to_armoury` (exact physical slot + HQ-encoded `expectedItemId`, `dryRun=true` default). Wait for `confirmed=true`; unconfirmed moves block further calls. See [armoury-transfers.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/armoury-transfers.md). |
| Native windows & text | `list_loaded_addons`, `get_addon_state`, `read_addon_text` (visible text + string `AtkValue`s; check `truncated`/`scanIncomplete`). Use `get_addon_strings(stringsOnly=true)` for raw value table. |
| Addon models & actions | `read_addon_model` (Synthesis/Gathering/Shop/RetainerList/Repair), `list_addon_actions`, `invoke_addon_action` (15s single-use `snapshotId`, `dryRun=true` default). See [addon-models.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/addon-models.md). |
| Party / cross-realm | `get_party(scope="auto")` (active cross-realm or local; remote combat fields null without local object). |
| Open/close inventory | `addon_window(action="open"|"close", addon="inventory")` (uses UIModule API; confirm loaded Inventory windows). |
| Carried item context menu | `open_addon_context_menu` (`dryRun` first) on allowed bag DragDrop nodes, then `get_inventory_context` and match container/slot with `get_inventory(section="bags")`. |
| Nodes, visibility & events | `list_addon_elements` (`label`/`componentType`/`visibleOnly`, `detail="compact"`). Copy `nodeId` + `componentPath` to `addon_node_probe` (`snapshot`/`sample`) or `click_addon_element`. Use `addon_probe_control` / `addon_probe_dump` to capture real interactions (disable afterward). |
| Native UI controls | Menu (`SelectString`/`SelectIconString`): `select_addon_menu_item` (`menuOrdinal`, not `AtkValue` index). CheckBox: `set_addon_checkbox`. TextInput: `set_addon_text_input` (max 256 UTF-8 bytes, no submit). NumericInput: `set_addon_numeric_input`. DropDownList: `get_addon_dropdown` → `addon_dropdown_control` (`set_open`/`select_item`). List/TreeList row: `get_addon_list_row` → `activate_addon_list_row`. Raw callback: `fire_addon_callback` (`dryRun=true` first). |
| Moving geometry | `addon_node_probe(action="sample")`, then `click_addon_when_node_matches` (supports `rightEdge`, `x`, `y`, or local `rotation` radians). |
| Image-only UI symbols | `addon_node_probe` exposes guarded `image` atlas-part/UV/asset metadata (local IDs, not text). |
| Dear ImGui UI & layout | `imgui_query` (`state`/`windows`) → `imgui_frame` (`metrics`/`layout`/`wait`; read-only completed frame). Input uses `imgui_input` virtual pointer (`expectedWindow`/`expectedId`, preempted by user input; `action="cancel"` cancels). |
| Dev plugin lifecycle | `dev_plugin_query` (`list`/`state`/`wait` when `autoReload=true`), `dev_plugin_control` (`load`/`reload`/`set_settings`/`unload`/`remove`). Disable enabled same-name online copy (`plugin_installer_manage(action="disable")`, `stateVerified=true`) before loading local DLL. |
| Repo plugins | `plugin_installer_query` (`repositories`/`available`/`operation`), `plugin_installer_manage` (`add_repository`/`remove_repository`/`set_repository_enabled`/`refresh_repositories`/`install`/`uninstall`/`disable`). |
| IPC | `plugin_bridge_query(action="list_endpoints")`, `plugin_ipc` (`register`/`call`; strict JSON). |
| Events & plugin data | `events` (`query`/`wait`, `lastId` → `afterId`), `event_config` (`get`/`configure`); `plugin_bridge_query` (`query_push`/`subscribe`/`poll`/`unsubscribe`). |
| Logs & chat | `get_dalamud_log` (runtime diagnostics, poll `streamId` + `nextAfterId` → `afterId`); `get_chat_log` (game chat); `slash_command` for commands (`send_chat` rejects leading `/`). |
| Combat diagnostics & logs | `combat_frames` (`snapshot`/`sample`), `combat_recording_configure`, `combat_recording_query` (`status`/`list`/`wait`/`read`/`analyze`/`export`). |
| Network capture (zone IPC) | `network_capture_inspect(action="status")` → `network_capture_control(action="start")` (login + mutation required) → `network_capture_inspect` (`list`/`read`/`decode`/`parse`/`compare`) → `stop`. `network_reference` (`opcode_lookup`/`packet_schema`/`check_updates`); `network_capture_control(action="refresh_opcodes")`. See [network-packets.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/network-packets.md). |
| Raw memory & screenshots | `memory_inspect` (`region`/`module_info`/`scan_signature`), `memory_read` (`address`/`pointer_chain`/`object`). Visual pixels: `capture` (supports `area`, `save`, `region`, `screenshot`; restored window required). Window state: `set_game_window_state`. |

## Quick reminders

- `visible` on native nodes includes addon, ancestor, and component scopes (`selfVisible` is local only; `null` = unreadable/cyclic/over 64 layers). `visibleOnly` prunes known-hidden subtrees; root ULD supports up to 4096 entries within the 4096-node budget.
- Automatic click parameter discovery preserves exact registered `0` and refuses conflicting parameters.
- Dispatch results (`fired=true`, `requested=true`) are intermediate evidence; always inspect resulting state.
