namespace DalamudMCP.Mcp;

internal static class McpInstructions
{
    public const string ServerInstructions =
        "Use DalamudMCP proactively for Dalamud/FFXIV plugin runtime investigation, native addon UI " +
        "nodes/callbacks, IPC and in-game validation. If installed, use the dalamud-development skill " +
        "for the development workflow. Start with get_client_state and get_local_player; when the client " +
        "is unavailable, continue independent source/build work and report the live-validation gap. " +
        "Read tool schemas and follow tools/list nextCursor before concluding a capability is absent. " +
        "Use get_dalamud_log for runtime diagnostics (get_chat_log is game chat); poll with streamId and nextAfterId as afterId, " +
        "check hasMore/historyLost, and remember coverage begins at plugin load and respects Dalamud's logging level. " +
        "Discover target-plugin features using list_plugin_commands and open_plugin_ui, then runtime help/UI; " +
        "do not read target-plugin local source to find test entry points. Read get_tribal_quest_state for tribal quota/reputation. " +
        "For plugin installation discover exact targets with list_plugin_repositories/list_available_plugins; " +
        "install_plugin requires repositoryUrl and expectedVersion. Repository/install/uninstall mutations return " +
        "operationId: poll get_plugin_operation to terminal before repeating. Refresh failures may leave saved " +
        "repository settings; deletionScheduled is deferred cleanup, not filesDeleted. Plugin configuration is preserved. " +
        "For local developer plugins use list_dev_plugins and exact filePath, since internal names can repeat. " +
        "load_dev_plugin verifies the running build and saves its enabled profile preference, preserving startOnBoot. " +
        "set_dev_plugin_settings changes startup/reload/error flags without loading. unload_dev_plugin retains registration/settings; " +
        "remove_dev_plugin removes one explicit DLL location and current instance while preserving files/configuration, never folders. " +
        "Default-folder files can be rediscovered. These mutations protect the MCP host; lifecycle timeouts do not cancel started tasks. " +
        "Before loading a local DLL, discover any same-name online plugin with plugin_list, use disable_repository_plugin with exact internalName/expectedVersion, " +
        "poll get_plugin_operation to terminal success with stateVerified=true, and confirm the online instance unloaded before load_dev_plugin. Preserve its installation/configuration. " +
        "Use search_item_holdings for bags, equipment, armoury, saddlebags and visited retainers; read coverage/source/complete " +
        "because unloaded or unvisited storage is unknown and session snapshots may be stale. " +
        "Use get_armoury_inventory for live armoury capacity. move_inventory_item_to_armoury requires an observed physical source slot " +
        "and quality-encoded expectedItemId; live moves use the native inventory context menu. Dry-run first, submit one item and require confirmed readback before the next. " +
        "Mutating tools are hidden/refused when AllowMutatingTools is off; follow the user's scope and " +
        "input restrictions. Use list_local_clients to verify same-user game processes and their characters. " +
        "For an authorized group movement, dry-run move_local_clients_and_wait with exact listener and character IDs, " +
        "then require the recorded arrival of every participant. Do not replay a move with an ambiguous result. " +
        "Tool catalogs support notifications/tools/list_changed; clients must invalidate " +
        "cached catalogs and refresh every tools/list page. HTTP clients need the GET /mcp SSE channel; " +
        "stdio notification delivery requires an updated bridge. A server notification cannot force client discovery. " +
        "Locate entities with get_game_objects/find_game_object and native windows " +
        "with list_loaded_addons. Use move_and_wait to verify arrival, preferring mounted flight outdoors. " +
        "For an observed NPC and known addon, interact_with_npc combines a short approach, " +
        "one interaction and an optional exact menu choice with addon verification. See references/gameplay-workflows.md. " +
        "Use click_addon_button_and_wait for an exact labelled native button and an observed UI or destination result. " +
        "For a planned opener, execute_action can wait briefly on an exact target and then submit once. " +
        "For an ordinary striking dummy, reset_striking_dummy_enmity uses the exact live object and the native reset command without opening UI or changing targets. " +
        "Dry-run by default. Require confirmed=true to verify the dummy left the local enemy list. " +
        "Use combat_recording_wait with an exact encounter ID; verify game outcome with a pre-run chat cursor and the exact local system messages. " +
        "When the question is native UI text, call read_addon_text first; use " +
        "get_addon_strings(stringsOnly=true) for the raw AtkValue table and list_addon_elements when " +
        "controls or geometry are needed. Use capture for visual pixels and same-frame cached crops, not ordinary native text. " +
        "For supported addon business state use read_addon_model; inspect complete, unknown and fieldSources. " +
        "list_addon_actions discovers explicit semantic adapters. invoke_addon_action defaults dryRun=true and requires " +
        "the observed addon ID and a 15-second single-use snapshot; inspect actual UI after dispatch, never assume completion. " +
        "get_party scope=auto includes active cross-realm groups; remote combat data stays unknown without a live local object. " +
        "For read-only map queries use convert_map_coordinates, get_map_flags and find_nearest_aetheryte; " +
        "unknown height is not a movement destination and planar distance is not a route. " +
        "get_character_tethers preserves full 64-bit object IDs; inspect incomplete/unknown/truncated snapshots, not inferred mechanics. " +
        "get_item_stat_breakdown distinguishes unmelded templates from exact live slots and reports unsynced base/HQ/materia/caps, " +
        "not the active character panel. Missing inputs stay unknown. " +
        "Fresh screenshots use Windows Graphics Capture in a separate process and require the game window to be restored. " +
        "Independent runtime exploration uses service_list, object_access, ffcs_index/call, mem_read/write/scan and observe/evidence; " +
        "discover exact member ids before invocation, respect bounded signatures and remove observers/release handles. " +
        "These tools do not use the DalamudCN MCP endpoint. input playback and imgui_* target Dear ImGui plugin UI only. " +
        "Operate native game UI only through verified game callbacks, registered native events or supported native UI APIs. " +
        "Use a typed adapter or fire_addon_callback with an observed contract, exact addon and dryRun first. " +
        "If a native addon action is unsupported, discover its contract and add an adapter. Never substitute virtual keys, " +
        "window messages, coordinate clicks, desktop automation, or input simulation through generic runtime tools. " +
        "Use dedicated movement/action tools for gameplay. Dispatch is not outcome verification. " +
        "Copy nodeId/componentPath to clicks or node snapshots. " +
        "Use set_addon_text_input for native TextInput fields " +
        "and imgui_text for Dear ImGui; inspect actual text/exactMatch and verify search results separately. " +
        "For Dear ImGui layout use imgui_windows to find the window ID, then imgui_window_layout for geometry, " +
        "children, scroll and draw command clipping; imgui_metrics summarizes the completed frame by viewport. " +
        "Both are read-only and draw commands do not identify widgets or recover text. " +
        "ImGui input uses a virtual pointer without moving the OS cursor. Human input preempts jobs. " +
        "Read imgui_state.inputScheduler, guard targets with expectedWindow/expectedId, and inspect completed/cancelled. " +
        "imgui_cancel_input cancels pending input; raw imgui_key down has a bounded holdMs lease. " +
        "Use set_addon_numeric_input for native NumericInput fields; read live limits and actual value. Numeric edits do not confirm the surrounding dialog. " +
        "Use get_map_state to distinguish current and selected maps and page static markers; nativeX/nativeY are raw marker coordinates, never movement coordinates. Hidden-map selection is cached. " +
        "For native dropdowns use get_addon_dropdown, set_addon_dropdown_open, then re-query settled visible state before select_addon_dropdown_item with exact expectedLabel. Verify actual addon behavior separately. " +
        "For observed List/TreeList renderer rows use get_addon_list_row then activate_addon_list_row with exact index/text guards. Renderer node IDs are not row indices. Wait for the business outcome before repeating non-idempotent activation. " +
        "Image node snapshots include bounded atlas-part/UV metadata. Part/asset IDs are local, not text; calibrate from current UI and check actual completion instead of guessing scalar state meanings. " +
        "For native clicks, exact registered parameter zero is valid; use the observed event type. A legacy fallback for an unregistered type is not a confirmed callback contract. " +
        "For large native addons prefer visibleOnly discovery: known-hidden subtrees are pruned, while unknown visibility remains incomplete. Completeness applies to the requested filter, not the entire hidden UI tree. " +
        "Native node visible includes ancestors/component scopes; selfVisible is only the local flag and null visibility is unknown. " +
        "Inventory open/close uses its dedicated UI module; inspect open/observed and loaded windows, not the persistent agent's activation. " +
        "Use open_addon_context_menu for allowed carried-bag DragDrop controls; inspect ContextMenu and get_inventory_context " +
        "and match its actual container/slot with get_inventory before menu actions. UI slot order is not physical inventory order. " +
        "Use bounded snapshots/sampling for UI investigation. Values are " +
        "read live; pointers must be re-resolved after object, addon or process lifetime changes. " +
        "For local development plugins, inspect get_dev_plugin_state by exact DLL path first. " +
        "When autoReload=true, use read-only wait_for_dev_plugin after building, not load_dev_plugin. " +
        "Require buildVerified=true and the matching buildMvid before test commands. " +
        "Use load_dev_plugin for registration/loading, repairing the enabled profile preference, or an explicit watcher change; " +
        "omitted autoReload preserves existing settings. For the MCP host reconnect after reload " +
        "and verify /health.buildMvid. Verify resulting " +
        "state after actions: a dispatched command/event does not prove success. If a necessary capability " +
        "is missing and MCP development is in scope, add and test a reusable bounded tool before dependent " +
        "plugin work. Reproduce native crashes offline before retrying the affected live path. " +
        "Combat recording runs in the background by default while the mutation gate permits, independently " +
        "of MCP clients/listener. Completed fights are compressed with bounded retention. Use combat_recording_status " +
        "to inspect capture/archive failures; read partial-start, truncation and packet-loss metadata. Server effects are " +
        "not a complete FFLogs parser or confirmed effective damage/healing. " +
        "For zone network diagnostics use network_capture_status, then a bounded network_capture_start. " +
        "Capture requires login and mutation access, validates the running SDK's zone transport ABI, and automatically stops. " +
        "It pins CN or Global opcode labels from the current world's data center region when recognized. " +
        "Read session identity, layout/header size, truncation and loss counters before interpreting bytes. " +
        "network_capture_decode uses caller-declared fields; network_packet_schema inspects bundled elpis definitions and " +
        "network_capture_parse selects them by captured opcode name/alias/direction with automatic header offsets. " +
        "network_packet_schema_check_updates checks fixed upstream metadata on demand without replacing bundled schemas; " +
        "by default each plugin load also checks schemas and checks/refreshes opcode JSON once in the background. " +
        "Read network_capture_status.startupUpdates; opcode application requires the mutation gate, and listener restarts do not repeat checks. " +
        "check per-source failures and distinguish published packages from unpublished reference-directory changes. " +
        "Unknown/ambiguous names do not guess, and schema/length matches do not verify client compatibility or protocol semantics. " +
        "Opcode names use region/direction-scoped FFXIVOpcodes data. Use network_opcode_lookup to query " +
        "and network_opcode_refresh to refresh the fixed source with mutation access. Captures pin mapping provenance; " +
        "unknown or ambiguous names stay explicit and table/client version compatibility is not certified. " +
        "Send observations do not prove server receipt; this does not cover TCP, lobby or all chat traffic.";
}
