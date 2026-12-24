using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Events;

/// <summary>
/// Query and configure the event collector. Reading is always allowed; the collector
/// itself only records state, so these tools stay non-mutating.
/// </summary>
internal static class EventTools
{
    public static void Register(ToolRegistry registry, GameServices svc, EventHub hub)
    {
        registry.AddAsync(
            "events",
            "Query or wait for game events",
            "Query recent game events newest-first (query) or wait until a matching event newer than afterId arrives oldest-first (wait).",
            Json.SchemaWithEnum("action", new[] { "query", "wait" }, "Event operation.", true,
                ("types", "array of string", "Event type filter.", false),
                ("count", "integer", "Max 1-500 (default 50 query / 100 wait).", false),
                ("since", "integer", "Min Unix ms timestamp (query).", false),
                ("before", "integer", "Max Unix ms timestamp (query).", false),
                ("afterId", "integer", "Cursor for wait (default: latest).", false),
                ("timeoutMs", "integer", "Timeout 1-30000ms for wait (default 10000).", false)),
            async args => args.Value<string>("action") switch
            {
                "query" => Query(hub, args),
                "wait" => await Wait(hub, args).ConfigureAwait(false),
                _ => throw new ToolException("action must be one of: query, wait"),
            });

        registry.Add(
            "event_config",
            "Read or configure event collection",
            "Return current event collector configuration and buffer usage (get) or update categories/ranges/throttle (configure).",
            Json.SchemaWithEnum("action", new[] { "get", "configure" }, "Config operation.", true,
                ("playerStats", "array of string", "Player stats.", false),
                ("targetStats", "array of string", "Target stats.", false),
                ("objectRange", "integer", "Enemy scan radius (0=off).", false),
                ("objectTypes", "array of string", "Object types.", false),
                ("nearbyPlayerRange", "integer", "Player scan radius (0=off).", false),
                ("combatEvents", "array of string", "Combat events.", false),
                ("systemEvents", "array of string", "System events.", false),
                ("throttleMs", "integer", "Min ms per event type.", false)),
            args => args.Value<string>("action") switch
            {
                "get" => GetConfig(hub),
                "configure" => Configure(svc, hub, args),
                _ => throw new ToolException("action must be one of: get, configure"),
            });
    }

    private static async Task<object?> Wait(EventHub hub, JObject args)
    {
        var collector = hub.Collector;
        if (collector is null)
            return new JObject { ["error"] = "event collector is not running" };

        var afterId = args.TryGetValue("afterId", out var afterTok) && afterTok.Type != JTokenType.Null
            ? afterTok.Value<long>()
            : hub.Buffer.LastId;

        var types = (args["types"] as JArray)?
            .Select(t => t.Value<string>() ?? string.Empty)
            .Where(t => t.Length > 0).ToArray();

        var count = Math.Clamp(args.Value<int?>("count") ?? 100, 1, 500);
        var timeoutMs = Math.Clamp(args.Value<int?>("timeoutMs") ?? 10000, 1, 30000);

        var result = await hub.Buffer
            .WaitAsync(afterId, types, count, TimeSpan.FromMilliseconds(timeoutMs), hub.StopToken)
            .ConfigureAwait(false);

        return new JObject
        {
            ["count"] = result.Events.Count,
            ["timedOut"] = result.TimedOut,
            ["afterId"] = afterId,
            ["lastId"] = result.Events.Count > 0 ? result.Events.Max(e => e.Id) : afterId,
            ["events"] = JArray.FromObject(result.Events),
            ["config"] = ConfigJson(collector.Config),
        };
    }

    private static JObject Query(EventHub hub, JObject args)
    {
        var collector = hub.Collector;
        if (collector is null)
            return new JObject { ["error"] = "event collector is not running" };

        var count = args.Value<int?>("count") ?? 50;
        count = Math.Clamp(count, 1, 500);
        var types = args["types"] as JArray;
        var typeList = types?.Select(t => t.Value<string>() ?? string.Empty)
            .Where(t => t.Length > 0).ToArray();

        long? since = args.TryGetValue("since", out var sinceTok) && sinceTok.Type != JTokenType.Null ? sinceTok.Value<long>() : null;
        long? before = args.TryGetValue("before", out var beforeTok) && beforeTok.Type != JTokenType.Null ? beforeTok.Value<long>() : null;

        var cursor = hub.Buffer.LastId;
        var events = hub.Buffer.Query(typeList, count, since, before);
        return new JObject
        {
            ["count"] = events.Count,
            ["lastId"] = events.Count > 0 ? Math.Max(cursor, events.Max(e => e.Id)) : cursor,
            ["events"] = JArray.FromObject(events),
            ["config"] = ConfigJson(collector.Config),
        };
    }

    private static JObject Configure(GameServices svc, EventHub hub, JObject args)
    {
        var collector = hub.Collector;
        if (collector is null)
            return new JObject { ["error"] = "event collector is not running" };

        // Start from the live config so a partial patch keeps unspecified settings.
        var config = JObject.FromObject(collector.Config);
        foreach (var prop in args.Properties())
        {
            if (string.Equals(prop.Name, "action", StringComparison.Ordinal)) continue;
            config[prop.Name] = prop.Value;
        }

        EventCollectionConfig parsed;
        try
        {
            parsed = config.ToObject<EventCollectionConfig>(PatchSerializer())
                ?? throw new ArgumentException("config did not deserialize to an object");
            parsed.Validate();
        }
        catch (Exception ex)
        {
            throw new ToolException($"invalid config: {ex.Message}");
        }

        collector.UpdateConfig(parsed);
        svc.Config.EventCollection = parsed;
        svc.PluginInterface!.SavePluginConfig(svc.Config);

        return new JObject
        {
            ["success"] = true,
            ["config"] = ConfigJson(parsed),
        };
    }

    private static JObject GetConfig(EventHub hub)
    {
        var collector = hub.Collector;
        if (collector is null)
            return new JObject { ["error"] = "event collector is not running" };

        return new JObject
        {
            ["config"] = ConfigJson(collector.Config),
            ["bufferSize"] = hub.Buffer.Count,
            ["maxBufferSize"] = hub.Buffer.MaxSize,
        };
    }

    private static JObject ConfigJson(EventCollectionConfig config) => JObject.FromObject(config);

    /// <summary>
    /// Deserializer for a partial patch. Newtonsoft's default
    /// <see cref="ObjectCreationHandling.Auto"/> reuses the list instances created by the
    /// property initializers and <em>adds</em> the incoming array items on top of them, so
    /// patching one unrelated field would re-append every default
    /// (<c>["hp","mp","gp","job","position"]</c> becoming 10, then 15, then 20 entries).
    /// <see cref="ObjectCreationHandling.Replace"/> makes each incoming array overwrite its
    /// property instead of extending it.
    /// </summary>
    private static JsonSerializer PatchSerializer() => new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
    };
}
