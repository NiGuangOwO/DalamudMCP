using System;
using System.Linq;
using Dalamud.Plugin;
using DalamudMCP.Ipc;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>
/// Bridges other plugins into MCP: declared endpoints can be invoked, and payloads
/// pushed over IPC can be drained. Endpoint registration and invocation are
/// mutating-gated; the provider determines the invoked function's side effects.
/// </summary>
internal static class PluginBridgeTools
{
    public static void Register(ToolRegistry registry, GameServices svc, IpcHub hub)
    {
        registry.Add(
            "plugin_bridge_query",
            "Query IPC endpoints or manage push subscriptions",
            "List IPC endpoints (list_endpoints), read pushed IPC data (query_push), or subscribe/poll/unsubscribe a push-data buffer.",
            Json.SchemaWithEnum("action", new[] { "list_endpoints", "query_push", "subscribe", "poll", "unsubscribe" }, "Bridge operation.", true,
                ("pluginName", "string", "Optional plugin filter (list_endpoints).", false),
                ("key", "string", "Push-channel key/tag.", false),
                ("count", "integer", "Max entries for query_push (default 50).", false),
                ("capacity", "integer", "Subscription capacity 16-10000 (default 1000).", false),
                ("maxItems", "integer", "Max drained entries 1-10000 (default 200).", false)),
            args => args.Value<string>("action") switch
            {
                "list_endpoints" => ListEndpoints(hub, args),
                "query_push" => QueryPushData(hub, args),
                "subscribe" => SubscribeData(hub, args),
                "poll" => PollData(hub, args),
                "unsubscribe" => UnsubscribeData(hub, args),
                _ => throw new ToolException("action must be one of: list_endpoints, query_push, subscribe, poll, unsubscribe"),
            });

        var ipcSchema = Json.SchemaWithEnum("action", new[] { "register", "call" }, "IPC operation.", true,
            ("pluginName", "string", "InternalName of the target plugin.", true),
            ("methodName", "string", "IPC method name.", true),
            ("signature", "string", "Delegate shape for register.", false),
            ("description", "string", "Optional summary for register.", false),
            ("value", "integer or boolean or string", "Exact single argument for call.", false));
        ((JObject)ipcSchema["properties"]!)["signature"]!["enum"] = new JArray(IpcSignatures.Supported);
        registry.Add(
            "plugin_ipc",
            "Register or invoke a plugin IPC endpoint",
            "Register a target plugin IPC method signature (register) or invoke it with strict JSON argument types (call; string max 4096 chars).",
            ipcSchema,
            args => args.Value<string>("action") switch
            {
                "register" => RegisterEndpoint(svc, hub, args),
                "call" => CallEndpoint(svc, hub, args),
                _ => throw new ToolException("action must be one of: register, call"),
            },
            mutating: true);
    }

    private static JObject QueryPushData(IpcHub hub, JObject args)
    {
        var key = args.Value<string?>("key");
        var count = Math.Clamp(args.Value<int?>("count") ?? 50, 1, hub.PushData.MaxSize);
        var entries = hub.PushData.Query(key, count);
        return new JObject
        {
            ["total"] = hub.PushData.Count,
            ["entries"] = new JArray(entries.Select(e => new JObject
            {
                ["id"] = e.Id,
                ["key"] = e.Key,
                ["data"] = ParseOrRaw(e.JsonData),
                ["timestamp"] = e.Timestamp,
            })),
        };
    }

    private static JToken ParseOrRaw(string json)
    {
        try
        {
            return JToken.Parse(json);
        }
        catch
        {
            return json;
        }
    }

    private static JObject RegisterEndpoint(GameServices svc, IpcHub hub, JObject args)
    {
        var pluginName = args.Value<string>("pluginName")?.Trim() ?? string.Empty;
        var methodName = args.Value<string>("methodName")?.Trim() ?? string.Empty;
        var signature = args.Value<string>("signature") ?? string.Empty;
        var description = args.Value<string?>("description");

        IpcEndpoint endpoint;
        try
        {
            endpoint = hub.Endpoints.Register(pluginName, methodName, signature, description);
        }
        catch (ArgumentException ex)
        {
            throw new ToolException(ex.Message);
        }

        PersistEndpoints(svc, hub);
        return new JObject
        {
            ["success"] = true,
            ["endpoint"] = EndpointJson(endpoint),
        };
    }

    private static JObject CallEndpoint(GameServices svc, IpcHub hub, JObject args)
    {
        var pluginName = args.Value<string>("pluginName")?.Trim() ?? string.Empty;
        var methodName = args.Value<string>("methodName")?.Trim() ?? string.Empty;

        var endpoint = hub.Endpoints.Find(pluginName, methodName);
        if (endpoint is null)
            throw new ToolException($"{pluginName}.{methodName} is not registered; call plugin_ipc(action=register) first");

        var argumentJson = args.TryGetValue("value", out var valueTok)
            ? valueTok.ToString(Newtonsoft.Json.Formatting.None)
            : null;

        try
        {
            var result = PluginIpcInvoker.Invoke(svc.PluginInterface!, endpoint, argumentJson);
            return new JObject
            {
                ["success"] = true,
                ["pluginName"] = endpoint.PluginName,
                ["methodName"] = endpoint.MethodName,
                ["result"] = result is null ? JValue.CreateNull() : JToken.FromObject(result),
            };
        }
        catch (ArgumentException ex)
        {
            throw new ToolException(ex.Message);
        }
        catch (Exception ex)
        {
            throw new ToolException($"IPC call failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static JObject ListEndpoints(IpcHub hub, JObject args)
    {
        var pluginName = args.Value<string?>("pluginName");
        var endpoints = hub.Endpoints.List(pluginName);
        return new JObject
        {
            ["count"] = endpoints.Count,
            ["endpoints"] = new JArray(endpoints.Select(EndpointJson)),
        };
    }

    private static JObject SubscribeData(IpcHub hub, JObject args)
    {
        var key = args.Value<string>("key")?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(key))
            throw new ToolException("key is required");

        var capacity = Math.Clamp(args.Value<int?>("capacity") ?? 1000, 16, 10000);
        PushDataSubscriptionSnapshot subscription;
        bool existed;
        try
        {
            (subscription, existed) = hub.PushData.SubscribeSnapshot(key, capacity);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new ToolException(ex.Message);
        }

        return new JObject
        {
            ["success"] = true,
            ["status"] = existed ? "already_subscribed" : "subscribe_success",
            ["key"] = subscription.Key,
            ["capacity"] = subscription.Capacity,
            ["cursor"] = subscription.Cursor,
            ["received"] = subscription.Received,
            ["dropped"] = subscription.Dropped,
            ["pending"] = subscription.Pending,
        };
    }

    private static JObject PollData(IpcHub hub, JObject args)
    {
        var key = args.Value<string>("key")?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(key))
            throw new ToolException("key is required");

        var maxItems = Math.Clamp(args.Value<int?>("maxItems") ?? 200, 1, 10000);
        var result = hub.PushData.PollSnapshot(key, maxItems);
        if (result is null)
            throw new ToolException($"'{key}' is not subscribed; call plugin_bridge_query(action=subscribe) first");

        var (drained, subscription) = result.Value;
        return new JObject
        {
            ["success"] = true,
            ["status"] = drained.Count == 0 ? "no_data" : "data_available",
            ["key"] = key,
            ["count"] = drained.Count,
            ["cursor"] = subscription.Cursor,
            ["pending"] = subscription.Pending,
            ["received"] = subscription.Received,
            ["dropped"] = subscription.Dropped,
            ["entries"] = new JArray(drained.Select(e => new JObject
            {
                ["id"] = e.Id,
                ["key"] = e.Key,
                ["data"] = ParseOrRaw(e.JsonData),
                ["timestamp"] = e.Timestamp,
            })),
        };
    }

    private static JObject UnsubscribeData(IpcHub hub, JObject args)
    {
        var key = args.Value<string>("key")?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(key))
            throw new ToolException("key is required");

        var removed = hub.PushData.Unsubscribe(key);
        return new JObject
        {
            ["success"] = removed,
            ["status"] = removed ? "unsubscribe_success" : "not_subscribed",
            ["key"] = key,
            ["remainingSubscriptions"] = hub.PushData.SubscriptionCount,
        };
    }

    private static JObject EndpointJson(IpcEndpoint e) => new()
    {
        ["pluginName"] = e.PluginName,
        ["methodName"] = e.MethodName,
        ["signature"] = e.Signature,
        ["description"] = e.Description,
    };

    private static void PersistEndpoints(GameServices svc, IpcHub hub)
    {
        svc.Config.IpcEndpoints = hub.Endpoints.List()
            .Select(e => new IpcEndpointConfig
            {
                PluginName = e.PluginName,
                MethodName = e.MethodName,
                Signature = e.Signature,
                Description = e.Description,
            })
            .ToList();
        svc.PluginInterface!.SavePluginConfig(svc.Config);
    }
}
