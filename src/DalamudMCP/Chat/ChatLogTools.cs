using System;
using System.Linq;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Chat;

/// <summary>
/// Reads the chat lines captured since the plugin loaded. The game's own scrollback is not
/// exposed through a supported API, so the hub buffers lines as they arrive and this tool
/// queries that buffer. Reading never changes game state.
/// </summary>
internal static class ChatLogTools
{
    public static void Register(ToolRegistry registry, ChatLogHub hub)
    {
        registry.Add(
            "get_chat_log",
            "Get chat log",
            "Read buffered game chat lines since plugin load (oldest first); poll with lastId as afterId.",
            Json.Schema(
                ("count", "integer", "Max lines, 1-500 (default 100).", false),
                ("chatType", "string", "Chat type (e.g. Say, Party).", false),
                ("sender", "string", "Sender substring.", false),
                ("contains", "string", "Message substring.", false),
                ("afterId", "integer", "lastId cursor.", false),
                ("since", "integer", "Min Unix ms.", false),
                ("before", "integer", "Max Unix ms.", false)),
            args => Query(hub, args));
    }

    private static JObject Query(ChatLogHub hub, JObject args)
    {
        var count = Math.Clamp(args.Value<int?>("count") ?? 100, 1, 500);
        var chatType = Blank(args.Value<string?>("chatType"));
        var sender = Blank(args.Value<string?>("sender"));
        var contains = Blank(args.Value<string?>("contains"));
        long? afterId = OptionalLong(args, "afterId");
        long? since = OptionalLong(args, "since");
        long? before = OptionalLong(args, "before");

        var lines = hub.Buffer.Query(chatType, sender, contains, count, since, before, afterId);

        return new JObject
        {
            ["running"] = hub.IsRunning,
            ["streamId"] = hub.StreamId,
            ["count"] = lines.Count,
            ["bufferSize"] = hub.Buffer.Count,
            ["maxBufferSize"] = hub.Buffer.MaxSize,
            ["lastId"] = hub.Buffer.LastId,
            ["chatTypes"] = new JArray(hub.Buffer.Channels()),
            ["lines"] = new JArray(lines.Select(LineJson)),
        };
    }

    private static JObject LineJson(ChatLogEntry e) => new()
    {
        ["id"] = e.Id,
        ["timestamp"] = e.Timestamp,
        ["gameTimestamp"] = e.GameTimestamp,
        ["chatType"] = e.LogKind,
        ["sender"] = e.Sender,
        ["message"] = e.Message,
        ["sourceKind"] = e.SourceKind,
        ["targetKind"] = e.TargetKind,
    };

    private static long? OptionalLong(JObject args, string name)
    {
        if (!args.TryGetValue(name, out var tok) || tok.Type == JTokenType.Null) return null;
        if (tok.Type != JTokenType.Integer) throw new ToolException($"{name} must be an integer");
        return tok.Value<long>();
    }

    /// <summary>Treats an empty or whitespace filter as "no filter" rather than "match nothing".</summary>
    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
