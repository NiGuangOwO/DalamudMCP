using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Mcp;

/// <summary>Supported MCP tool exposure modes.</summary>
public static class ToolExposure
{
    public const string Compact = "compact";
    public const string Toolsets = "toolsets";
    public const string Full = "full";

    public static readonly IReadOnlyList<string> Modes = new[] { Compact, Toolsets, Full };

    public static string? NormalizeMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Compact => Compact,
        Toolsets => Toolsets,
        Full => Full,
        _ => null,
    };
}

/// <summary>Metadata describing one toolset group.</summary>
public sealed record ToolsetInfo(string Id, string Description);

/// <summary>Named domain groups used to filter and lazily expand exposed MCP tools.</summary>
public static class Toolsets
{
    public const string Core = "core";
    public const string Player = "player";
    public const string World = "world";
    public const string Inventory = "inventory";
    public const string Data = "data";
    public const string Gameplay = "gameplay";
    public const string NativeUi = "native_ui";
    public const string ImGui = "imgui";
    public const string Plugins = "plugins";
    public const string Runtime = "runtime";
    public const string Network = "network";
    public const string Combat = "combat";
    public const string Events = "events";

    public static readonly IReadOnlyList<ToolsetInfo> All = new ToolsetInfo[]
    {
        new(Core, "Essential orientation, text read, logs, capture, and slash command"),
        new(Player, "Attributes, jobs, statuses, gauge, cooldowns, gearsets, quests, unlocks, buddy, duty"),
        new(World, "Party, targets, FATEs, nearby enemies, object table, tethers"),
        new(Inventory, "Bags, equipment, armoury transfers, item holdings, stat breakdowns"),
        new(Data, "Excel/Lumina sheets and item/action/status/territory/job lookups"),
        new(Gameplay, "Combat actions, targeting, movement, navigation, teleport, NPCs, map, chat, local coop"),
        new(NativeUi, "Native addon elements, controls, models, callbacks, Duty Finder, event/callback probes"),
        new(ImGui, "Dear ImGui inspection/metrics/input, batch input, screenshot options, window state"),
        new(Plugins, "Installed plugins, repo installer, dev plugin loader/lifecycle, IPC, push data"),
        new(Runtime, "Raw memory, signatures, Dalamud services, managed object_access, FFCS, observers/hooks"),
        new(Network, "Zone IPC packet capture, opcode lookup/refresh, packet schemas"),
        new(Combat, "Combat encounter recording, analysis, frame snapshots/sampling"),
        new(Events, "Event collector buffer, waiting, and collection config"),
    };

    public static readonly IReadOnlyList<ToolsetInfo> Optional = All.Where(t => t.Id != Core).ToArray();

    private static readonly Dictionary<string, ToolsetInfo> ById =
        All.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> CoreToolNames = new(StringComparer.Ordinal)
    {
        "get_client_state",
        "get_local_player",
        "get_position",
        "get_conditions",
        "get_game_objects",
        "find_game_object",
        "list_loaded_addons",
        "read_addon_text",
        "get_dalamud_log",
        "get_chat_log",
        "plugin_list",
        "list_plugin_commands",
        "get_agent_guidance",
        "capture",
        "slash_command",
    };

    public static string? NormalizeId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return ById.TryGetValue(id.Trim(), out var info) ? info.Id : null;
    }

    public static bool IsOptional(string id) =>
        NormalizeId(id) is { } normalized && normalized != Core;

    public static ToolsetInfo? Find(string id) =>
        ById.TryGetValue(id.Trim(), out var info) ? info : null;
}

/// <summary>One callable MCP tool: metadata, JSON schema, and its handler.</summary>
public sealed class McpTool
{
    private string? toolset;

    public required string Name { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required JObject InputSchema { get; init; }

    /// <summary>Toolset group owning this tool. Defaults to the registry scope or <see cref="Toolsets.Core"/>.</summary>
    public string Toolset
    {
        get => toolset ?? Toolsets.Core;
        init => toolset = value;
    }

    internal string? ExplicitToolset => toolset;

    internal void AssignDefaultToolset(string id)
    {
        toolset ??= id;
    }

    internal void SetNormalizedToolset(string id)
    {
        toolset = id;
    }

    /// <summary>True when the tool mutates game state and must be explicitly enabled in config.</summary>
    public bool Mutating { get; init; }

    /// <summary>
    /// Invoked with the request's <c>arguments</c> object. May return null (serialized as JSON null).
    /// Runs on the game's framework thread. Exactly one of <see cref="Handler"/> and
    /// <see cref="AsyncHandler"/> is set.
    /// </summary>
    public Func<JObject, object?>? Handler { get; init; }

    /// <summary>
    /// Handler for a tool that has to wait for something (an event, a state change). It runs on
    /// the request's own thread rather than the framework thread, because blocking the game loop
    /// for the length of a wait would stall the client. Exactly one of <see cref="Handler"/> and
    /// <see cref="AsyncHandler"/> is set.
    /// </summary>
    public Func<JObject, Task<object?>>? AsyncHandler { get; init; }

    public JObject ToJson() => new()
    {
        ["name"] = Name,
        ["title"] = Title,
        ["description"] = Description,
        ["inputSchema"] = InputSchema.DeepClone(),
        ["annotations"] = new JObject
        {
            ["readOnlyHint"] = !Mutating,
            ["destructiveHint"] = Mutating,
        },
    };
}

/// <summary>Thrown by a tool handler to produce an MCP tool error (visible to the model).</summary>
public sealed class ToolException : Exception
{
    public ToolException(string message) : base(message) { }
}

/// <summary>The set of tools exposed by the MCP server.</summary>
public sealed class ToolRegistry
{
    private readonly object sync = new();
    private readonly List<McpTool> tools = new();
    private readonly Dictionary<string, McpTool> byName = new(StringComparer.Ordinal);
    private string currentScopeToolset = Toolsets.Core;
    private bool dirty = true;
    private bool lastAllowMutating;
    private string? catalogJson;
    private long revision;
    private McpTool[] visibleTools = Array.Empty<McpTool>();

    /// <summary>Raised after the effective client-visible metadata changes, outside the registry lock.</summary>
    public event Action? CatalogChanged;

    /// <summary>Supplies whether mutating tools are currently permitted.</summary>
    public Func<bool> AllowMutating { get; set; } = () => false;

    public IReadOnlyList<McpTool> Tools { get { lock (sync) return tools.ToArray(); } }
    public int Count { get { lock (sync) return tools.Count; } }

    /// <summary>Monotonic version of visible names, descriptions, schemas and annotations.</summary>
    public long CatalogRevision { get { RefreshCatalog(); lock (sync) return revision; } }

    /// <summary>Assigns registered tools (except <see cref="Toolsets.CoreToolNames"/>) to <paramref name="toolset"/> until disposed.</summary>
    public IDisposable Scope(string toolset)
    {
        var normalized = Toolsets.NormalizeId(toolset)
            ?? throw new ArgumentException($"unknown toolset: {toolset}", nameof(toolset));
        string previous;
        lock (sync)
        {
            previous = currentScopeToolset;
            currentScopeToolset = normalized;
        }
        return new ScopeLease(this, previous);
    }

    private sealed class ScopeLease(ToolRegistry owner, string previous) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (owner.sync) owner.currentScopeToolset = previous;
        }
    }

    public McpTool Add(McpTool tool)
    {
        lock (sync)
        {
            if (!byName.TryAdd(tool.Name, tool))
                throw new InvalidOperationException($"duplicate tool name: {tool.Name}");
            if (tool.ExplicitToolset is { } explicitId)
            {
                var normalized = Toolsets.NormalizeId(explicitId)
                    ?? throw new ArgumentException($"unknown toolset: {explicitId}", nameof(tool));
                tool.SetNormalizedToolset(normalized);
            }
            else
            {
                tool.AssignDefaultToolset(Toolsets.CoreToolNames.Contains(tool.Name)
                    ? Toolsets.Core
                    : currentScopeToolset);
            }
            tools.Add(tool);
            dirty = true;
        }
        if (CatalogChanged is not null) RefreshCatalog();
        return tool;
    }

    public bool Remove(string name)
    {
        lock (sync)
        {
            if (!byName.Remove(name, out var tool)) return false;
            tools.Remove(tool);
            dirty = true;
        }
        if (CatalogChanged is not null) RefreshCatalog();
        return true;
    }

    /// <summary>Replaces metadata/handler without reordering the catalog; unknown names are refused.</summary>
    public void Replace(McpTool tool)
    {
        lock (sync)
        {
            if (!byName.TryGetValue(tool.Name, out var previous))
                throw new InvalidOperationException($"unknown tool: {tool.Name}");
            if (tool.ExplicitToolset is { } explicitId)
            {
                var normalized = Toolsets.NormalizeId(explicitId)
                    ?? throw new ArgumentException($"unknown toolset: {explicitId}", nameof(tool));
                tool.SetNormalizedToolset(normalized);
            }
            else
            {
                tool.AssignDefaultToolset(previous.Toolset);
            }
            tools[tools.IndexOf(previous)] = tool;
            byName[tool.Name] = tool;
            dirty = true;
        }
        if (CatalogChanged is not null) RefreshCatalog();
    }

    /// <summary>Call after editing a registered InputSchema in place. Prefer Replace for live changes.</summary>
    public void NotifyChanged()
    {
        lock (sync) dirty = true;
        RefreshCatalog();
    }

    /// <summary>
    /// Cheap when unchanged. The server polls the external mutation-gate delegate, so UI/config
    /// edits are detected even without a request. The delegate must be thread-safe and nonblocking.
    /// </summary>
    public void RefreshCatalog()
    {
        Action? changed = null;
        lock (sync)
        {
            var allow = AllowMutating();
            if (!dirty && allow == lastAllowMutating) return;
            var visible = tools.Where(t => !t.Mutating || allow).ToArray();
            var json = new JArray(visible.Select(t => t.ToJson()))
                .ToString(Newtonsoft.Json.Formatting.None);
            if (!string.Equals(catalogJson, json, StringComparison.Ordinal))
            {
                catalogJson = json;
                revision++;
                changed = CatalogChanged;
            }
            visibleTools = visible;
            lastAllowMutating = allow;
            dirty = false;
        }
        changed?.Invoke();
    }

    public McpTool Add(
        string name,
        string title,
        string description,
        JObject schema,
        Func<JObject, object?> handler,
        bool mutating = false)
    {
        return Add(new McpTool
        {
            Name = name,
            Title = title,
            Description = description,
            InputSchema = schema,
            Handler = handler,
            Mutating = mutating,
        });
    }

    /// <summary>
    /// Registers a tool whose handler may block waiting for something. The handler is awaited on
    /// the request's thread instead of being marshalled onto the framework thread, so a wait does
    /// not stall the game loop; it must marshal any game-state access itself.
    /// </summary>
    public McpTool AddAsync(
        string name,
        string title,
        string description,
        JObject schema,
        Func<JObject, Task<object?>> handler,
        bool mutating = false)
    {
        return Add(new McpTool
        {
            Name = name,
            Title = title,
            Description = description,
            InputSchema = schema,
            AsyncHandler = handler,
            Mutating = mutating,
        });
    }

    public McpTool? Find(string name) { lock (sync) return byName.TryGetValue(name, out var t) ? t : null; }

    public IEnumerable<McpTool> Visible()
        => VisibleSnapshot().Tools;

    internal (long Revision, McpTool[] Tools) VisibleSnapshot()
    {
        RefreshCatalog();
        lock (sync) return (revision, (McpTool[])visibleTools.Clone());
    }
}
