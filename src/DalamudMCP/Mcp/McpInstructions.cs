namespace DalamudMCP.Mcp;

internal static class McpInstructions
{
    public const string ServerInstructions =
        "Use DalamudMCP for live FFXIV/Dalamud runtime checks, UI debugging, IPC, and in-game validation. " +
        "If installed, use the dalamud-development skill. Start live work with get_client_state and get_local_player; " +
        "when unavailable, continue source/build work and report the gap. Default compact mode exposes core tools plus " +
        "search_tools, invoke_tool, and manage_toolsets (override per session with ?mode=full or ?toolsets=<csv>). " +
        "Follow tools/list nextCursor to see all tools; mutating tools are hidden/refused when AllowMutatingTools is off. " +
        "Refresh all pages on notifications/tools/list_changed (HTTP requires GET /mcp SSE; stdio requires the updated bridge). Verify actual game/plugin state after every action.\n" +
        "UI & Text: For native UI text, call read_addon_text first; use get_addon_strings(stringsOnly=true) for raw AtkValue strings " +
        "and list_addon_elements (prefer visibleOnly) for controls/paths. Use capture for visual pixels and same-frame crops " +
        "(fresh captures use Windows Graphics Capture in a separate process and require a restored window). " +
        "Operate native addons only via verified callbacks, registered events, or typed adapters (dryRun first); " +
        "never substitute virtual keys, window messages, coordinate clicks, or desktop automation. " +
        "input playback and imgui_input/imgui_query/imgui_frame target Dear ImGui plugin UI only; guard targets with expectedWindow/expectedId. " +
        "Use slash_command for commands; send_chat rejects leading '/'.\n" +
        "Plugin Discovery & Lifecycle: Inspect target plugins via list_plugin_commands, open_plugin_ui, and runtime help/UI " +
        "instead of reading target-plugin source. For repo plugins, check plugin_installer_query(action=repositories|available) and " +
        "poll operationId via plugin_installer_query(action=operation) to terminal state. For local dev plugins, use dev_plugin_query(action=list) and " +
        "dev_plugin_query(action=state) by exact DLL path. When autoReload=true, use read-only dev_plugin_query(action=wait) (require buildVerified=true " +
        "and matching buildMvid) instead of dev_plugin_control(action=load). In dev_plugin_control(action=load), omitted autoReload preserves existing settings. " +
        "If a same-name online plugin is enabled, call plugin_installer_manage(action=disable) with exact internalName/expectedVersion, poll to " +
        "terminal success with stateVerified=true, and confirm it unloaded before dev_plugin_control(action=load). Reconnect and check /health.buildMvid after MCP reload.\n" +
        "Logs, State & Exploration: get_dalamud_log reads runtime logs; get_chat_log reads game chat. " +
        "Use move_and_wait, interact_with_npc, click_addon_button_and_wait, and combat_recording_query(action=wait) for guarded workflows; " +
        "check read_addon_model/list_addon_actions/invoke_addon_action for supported addon models. " +
        "Check coverage/completeness fields on item holdings, party, map, tether, and combat/network captures. " +
        "Independent runtime tools (service_list, object_access, ffcs_index/call, mem_read/write/scan, observe/evidence) " +
        "do not use the DalamudCN MCP endpoint; discover member IDs first, respect bounds, and clean up observers/handles. " +
        "Network capture covers bounded zone IPC only and validates the running SDK ABI; opcode labels/elpis schemas are reference claims, not guaranteed compatibility.";
}
