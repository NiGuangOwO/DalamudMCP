# Choose tools by question

Use connected tool schemas for exact arguments, limits, and defaults.

| Question | Tools & notes |
| --- | --- |
| Is the client ready? | `get_client_state`, `get_local_player`, `get_conditions` |
| Position & travel | `get_position` (cheap transform + `mounted`/`inFlight`). `move_and_wait` verifies arrival (prefers flight outdoors; stops only its own route). `move_to_position` / `move_to_entity` start a route without waiting. |
| Abilities & gearsets | `get_cooldowns` (excludes GCD-only; check `remainingSeconds`, `nextChargeInSeconds`, `fullRechargeSeconds`). `get_gearsets` scans all 100 sparse slots. `equip_gearset` reapplies even active sets and confirms IDs/HQ (not dyes/glamour/materia). `execute_action` defaults to hard target. |
| Target-plugin entry points | `plugin_list` / `plugin_describe`, `list_plugin_commands` (includes hidden help), `open_plugin_ui`. Do not read target-plugin source. |
| Tribal quests | `get_tribal_quest_state` (allowance, rank/reputation, daily ledger). Confirm offered quests in live NPC UI. |
| Nearby objects | `get_game_objects`, `find_game_object` (re-resolve after zone/process changes). |
| Map coordinates & crystals | `convert_map_coordinates` (exact `mapId`), `get_map_flags`, `find_nearest_aetheryte` (planar distance, not route; shard unlocks unknown). `get_map_state` reads current/selected maps and static markers (`nativeX`/`nativeY` are not world coords). |
| Character tethers | `get_character_tethers` (64-bit `gameObjectId` strings; check `complete`, `unknownSources`, `truncated`). |
| Equipment stats | `get_item_stat_breakdown` (unmelded template or live physical slot; unsynced base/HQ/materia/caps/overflow). |
| Game data (Excel) | `search_game_data`, `get_game_data_row`, `get_item`, `get_action`, `get_status`. |
| Item holdings | `search_item_holdings` (bags, equipment, armoury, saddlebags, visited retainers; session-only snapshots, unvisited = unknown). See [item-holdings.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/item-holdings.md). |
| Move gear to armoury | `get_armoury_inventory`, then `move_inventory_item_to_armoury` (exact physical slot + HQ-encoded `expectedItemId`, `dryRun=true` default). Wait for `confirmed=true`; unconfirmed moves block further calls. See [armoury-transfers.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/armoury-transfers.md). |
| Native windows & text | `list_loaded_addons`, `get_addon_state`, `read_addon_text` (visible text + string `AtkValue`s; check `truncated`/`scanIncomplete`). Use `get_addon_strings(stringsOnly=true)` for raw value table. |
| Addon models & actions | `read_addon_model` (Synthesis/Gathering/Shop/RetainerList/Repair), `list_addon_actions`, `invoke_addon_action` (15s single-use `snapshotId`, `dryRun=true` default). See [addon-models.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/addon-models.md). |
| Party / cross-realm | `get_party(scope="auto")` (active cross-realm or local; remote combat fields null without local object). |
| Open/close inventory | `open_addon` / `close_addon` with `addon="inventory"` (uses UIModule API; confirm loaded Inventory windows). |
| Carried item context menu | `open_addon_context_menu` (`dryRun` first) on allowed bag DragDrop nodes, then `get_inventory_context` and match container/slot with `get_inventory`. |
| Nodes, visibility & events | `list_addon_elements` (`label`/`componentType`/`visibleOnly`, `detail="compact"`). Copy `nodeId` + `componentPath` to `get_addon_node_snapshot`, `sample_addon_nodes`, or `click_addon_element`. Use `probe_receive_event_*` / `probe_callback_*` to capture real interactions (remove afterward). |
| Native UI controls | Menu (`SelectString`/`SelectIconString`): `select_addon_menu_item` (`menuOrdinal`, not `AtkValue` index). CheckBox: `set_addon_checkbox`. TextInput: `set_addon_text_input` (max 256 UTF-8 bytes, no submit). NumericInput: `set_addon_numeric_input`. DropDownList: `get_addon_dropdown` → `set_addon_dropdown_open` → `select_addon_dropdown_item`. List/TreeList row: `get_addon_list_row` → `activate_addon_list_row`. Raw callback: `fire_addon_callback` (`dryRun=true` first). |
| Moving geometry | `sample_addon_nodes`, then `click_addon_when_node_matches` (supports `rightEdge`, `x`, `y`, or local `rotation` radians). |
| Image-only UI symbols | `get_addon_node_snapshot` / `sample_addon_nodes` expose guarded `image` atlas-part/UV/asset metadata (local IDs, not text). |
| Dear ImGui UI & layout | `imgui_windows` → `imgui_window_layout` / `imgui_metrics` (read-only completed frame). Input uses virtual pointer (`expectedWindow`/`expectedId`, preempted by user input; `imgui_cancel_input` cancels). |
| Dev plugin lifecycle | `list_dev_plugins`, `get_dev_plugin_state`, `wait_for_dev_plugin` (when `autoReload=true`), `load_dev_plugin`, `reload_dev_plugin`, `set_dev_plugin_settings`, `unload_dev_plugin`, `remove_dev_plugin`. Disable enabled same-name online copy (`disable_repository_plugin`, `stateVerified=true`) before loading local DLL. |
| Repo plugins | `list_plugin_repositories`, `list_available_plugins`, `add/remove/set_enabled/refresh_plugin_repository`, `install_plugin`, `uninstall_plugin`; poll `get_plugin_operation`. |
| IPC | `list_ipc_endpoints`, `call_plugin_ipc` (supports `Func<string, bool/bool?/string>` strict JSON). |
| Events & plugin data | `query_events`, `events_wait` (`lastId` → `afterId`); `plugin_data_subscribe` / `poll` / `unsubscribe`. |
| Logs & chat | `get_dalamud_log` (runtime diagnostics, poll `streamId` + `nextAfterId` → `afterId`); `get_chat_log` (game chat); `slash_command` for commands (`send_chat` rejects leading `/`). |
| Combat diagnostics & logs | `get_combat_snapshot`, `sample_combat_frames`, `analyze_combat_recording`, `combat_recording_configure` / `status` / `list` / `read` / `wait` / `export`. |
| Network capture (zone IPC) | `network_capture_status` → `network_capture_start` (login + mutation required) → `list`/`read`/`decode`/`parse`/`compare` → `stop`. `network_opcode_lookup` / `refresh`; `network_packet_schema` / `check_updates`. See [network-packets.md](https://github.com/NiGuangOwO/DalamudMCP/blob/main/docs/network-packets.md). |
| Raw memory & screenshots | `get_module_info`, `query_memory_region`, `read_memory`, `read_pointer_chain`, `read_object_memory`, `scan_signature`. Visual pixels: `capture` / `capture_game_screenshot` (restored window required). Window state: `set_game_window_state`. |

## Quick reminders

- `visible` on native nodes includes addon, ancestor, and component scopes (`selfVisible` is local only; `null` = unreadable/cyclic/over 64 layers). `visibleOnly` prunes known-hidden subtrees; root ULD supports up to 4096 entries within the 4096-node budget.
- Automatic click parameter discovery preserves exact registered `0` and refuses conflicting parameters.
- Dispatch results (`fired=true`, `requested=true`) are intermediate evidence; always inspect resulting state.
