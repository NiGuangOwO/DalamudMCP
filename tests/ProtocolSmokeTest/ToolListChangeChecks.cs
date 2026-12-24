using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace ProtocolSmokeTest;

internal static class ToolListChangeChecks
{
    internal static async Task RunAsync(Action<string, bool> check)
    {
        var gate = 0;
        var registry = new ToolRegistry { AllowMutating = () => Volatile.Read(ref gate) != 0 };
        registry.Add("read", "Read", "Read data", Json.Schema(), _ => new { ok = true });
        registry.Add("write", "Write", "Write data", Json.Schema(), _ => null, true);
        using var server = new McpServer(registry, new Inline(), _ => { });
        server.Start(0);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        var first = await InitializeAsync(http, "2025-06-18");
        check("initialize truthfully advertises tools.listChanged", first.Result["capabilities"]?["tools"]?["listChanged"]?.Value<bool>() == true);
        await PostAsync(http, "/mcp", "notifications/initialized", null, first.Id);
        await using var stream = await Events.OpenAsync(http, "/mcp", first.Id);
        var waiting = await InitializeAsync(http, "2025-03-26");
        await using var waitingStream = await Events.OpenAsync(http, "/mcp", waiting.Id);

        Volatile.Write(ref gate, 1);
        check("external mutation gate change pushes without any client request", IsChange(await stream.JsonAsync()));
        check("uninitialized sessions receive no server notifications", await waitingStream.IsQuietAsync());
        await PostAsync(http, "/mcp", "notifications/initialized", null, waiting.Id);
        check("change during handshake is delivered after initialized", IsChange(await waitingStream.JsonAsync()));
        var listed = await PostAsync(http, "/mcp", "tools/list", 3, first.Id);
        check("notification-driven list refresh includes newly enabled tools", HasTool(listed, "write"));

        await using var legacy = await Events.OpenAsync(http, "/sse", null);
        var endpoint = await legacy.NextAsync();
        check("legacy SSE still announces its messages endpoint", endpoint.Event == "endpoint" && endpoint.Data.StartsWith("/messages?sessionId=", StringComparison.Ordinal));
        await PostAsync(http, endpoint.Data, "initialize", 1, null, new JObject { ["protocolVersion"] = "2024-11-05", ["capabilities"] = new JObject() });
        var legacyInit = await legacy.JsonAsync();
        check("legacy initialization also advertises change notifications", legacyInit["result"]?["capabilities"]?["tools"]?["listChanged"]?.Value<bool>() == true);
        await PostAsync(http, endpoint.Data, "notifications/initialized", null, null);
        var streams = new[] { stream, waitingStream, legacy };

        Volatile.Write(ref gate, 0);
        check("gate closure broadcasts to both HTTP protocol sessions and legacy SSE", (await Task.WhenAll(streams.Select(s => s.JsonAsync()))).All(IsChange));
        var readonlyList = await PostAsync(http, "/mcp", "tools/list", 4, first.Id);
        check("refresh after gate closure removes mutating tools", !HasTool(readonlyList, "write"));
        Volatile.Write(ref gate, 0);
        check("unchanged gate emits no redundant notifications", (await Task.WhenAll(streams.Select(s => s.IsQuietAsync()))).All(x => x));
        registry.Add("hidden", "Hidden", "Hidden write", Json.Schema(), _ => null, true);
        check("registering a hidden tool does not invalidate the visible catalog", (await Task.WhenAll(streams.Select(s => s.IsQuietAsync()))).All(x => x));

        registry.Add("added", "Added", "New read", Json.Schema(), _ => null);
        check("dynamic tool registration notifies every initialized session", (await Task.WhenAll(streams.Select(s => s.JsonAsync()))).All(IsChange));
        check("dynamic registration appears in the refreshed catalog", HasTool(await PostAsync(http, "/mcp", "tools/list", 5, first.Id), "added"));
        var original = registry.Find("read")!;
        McpTool Replacement(string description) => new()
        {
            Name = original.Name, Title = original.Title, Description = description,
            InputSchema = original.InputSchema, Handler = original.Handler,
        };
        registry.Replace(Replacement("Changed description"));
        check("metadata replacement emits list_changed", (await Task.WhenAll(streams.Select(s => s.JsonAsync()))).All(IsChange));
        var metadata = await PostAsync(http, "/mcp", "tools/list", 6, first.Id);
        check("refreshed tool description is current", metadata?["result"]?["tools"]?.First(t => t["name"]?.Value<string>() == "read")?["description"]?.Value<string>() == "Changed description");
        original.InputSchema["properties"]!["flag"] = new JObject { ["type"] = "boolean" };
        registry.NotifyChanged();
        check("explicit in-place schema edits emit list_changed", (await Task.WhenAll(streams.Select(s => s.JsonAsync()))).All(IsChange));
        registry.NotifyChanged();
        check("unchanged metadata does not produce spurious invalidations", (await Task.WhenAll(streams.Select(s => s.IsQuietAsync()))).All(x => x));
        registry.Remove("added");
        check("dynamic removal emits list_changed", (await Task.WhenAll(streams.Select(s => s.JsonAsync()))).All(IsChange));
        check("removed tool disappears from refreshed catalog", !HasTool(await PostAsync(http, "/mcp", "tools/list", 7, first.Id), "added"));

        var late = await InitializeAsync(http, "2025-06-18");
        await PostAsync(http, "/mcp", "notifications/initialized", null, late.Id);
        for (var i = 0; i < 128; i++) registry.Replace(Replacement("Burst " + i));
        await using var lateStream = await Events.OpenAsync(http, "/mcp", late.Id);
        check("changes before opening a GET stream retain one pending invalidation", IsChange(await lateStream.JsonAsync()) && await lateStream.IsQuietAsync());
        using (var deletion = new HttpRequestMessage(HttpMethod.Delete, "/mcp"))
        {
            deletion.Headers.Add("Mcp-Session-Id", late.Id);
            using var response = await http.SendAsync(deletion);
            check("session deletion closes its event channel", response.StatusCode == HttpStatusCode.NoContent && await lateStream.EndedAsync());
        }

        server.Stop();
        registry.Replace(Replacement("Changed while stopped"));
        server.Start(0);
        using var restarted = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        var expired = await PostAsync(restarted, "/mcp", "tools/list", 8, first.Id);
        check("listener restart invalidates old sessions rather than retaining queues", expired.Value<string>("error") == "session_not_found");
        var fresh = await InitializeAsync(restarted, "2025-06-18");
        await PostAsync(restarted, "/mcp", "notifications/initialized", null, fresh.Id);
        await using var freshStream = await Events.OpenAsync(restarted, "/mcp", fresh.Id);
        check("restarted listener starts with the current catalog and no stale notification", await freshStream.IsQuietAsync());
        registry.Replace(Replacement("Changed after restart"));
        check("change detection and broadcast resume after listener restart", IsChange(await freshStream.JsonAsync()));
    }

    internal static async Task RunExposureChecksAsync(Action<string, bool> check)
    {
        var gate = 0;
        var mode = ToolExposure.Compact;
        var defaultToolsets = Array.Empty<string>();
        var registry = new ToolRegistry { AllowMutating = () => Volatile.Read(ref gate) != 0 };
        var tinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVp0AAAAASUVORK5CYII=");

        using (registry.Scope(Toolsets.Network))
        {
            registry.Add("net_read", "Read packets", "Inspect captured zone packet metadata.",
                Json.Schema(("packetId", "integer", "Packet id.", true)),
                args => new { ok = true, packetId = args.Value<int>("packetId") });
            registry.Add("net_write", "Start capture", "Begin zone packet capture.",
                Json.Schema(), _ => new { started = true }, mutating: true);
        }
        using (registry.Scope(Toolsets.Data))
        {
            registry.Add("data_lookup", "Lookup item", "Search Excel item rows.",
                Json.Schema(("name", "string", "Item name.", true)),
                args => new { item = args.Value<string>("name") });
            registry.Add("data_fail", "Fail lookup", "Always throws ToolException.",
                Json.Schema(), _ => throw new ToolException("data boom"));
            registry.Add("data_img", "Image lookup", "Returns native image.",
                Json.Schema(), _ => new McpPngResult(new { kind = "icon" }, tinyPng));
        }
        using (registry.Scope(Toolsets.Core))
        {
            registry.Add("get_client_state", "Client state", "Core state check.", Json.Schema(), _ => new { loggedIn = false });
        }

        using var server = new McpServer(registry, new Inline(), _ => { })
        {
            DefaultExposureMode = () => Volatile.Read(ref mode),
            DefaultToolsets = () => Volatile.Read(ref defaultToolsets),
        };
        server.Start(0);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

        // Default compact mode: 1 core + 3 meta tools
        var compact = await InitializeAsync(http, "2025-06-18");
        await PostAsync(http, "/mcp", "notifications/initialized", null, compact.Id);
        await using var compactStream = await Events.OpenAsync(http, "/mcp", compact.Id);
        var compactList = await PostAsync(http, "/mcp", "tools/list", 10, compact.Id);
        var compactNames = ToolNames(compactList);
        check("compact mode lists only core + 3 meta-tools",
            compactNames.SetEquals(new[] { "get_client_state", "search_tools", "invoke_tool", "manage_toolsets" }));

        var invokeMeta = compactList["result"]!["tools"]!.First(t => t.Value<string>("name") == "invoke_tool");
        check("invoke_tool reflects closed mutation gate in annotations",
            invokeMeta["annotations"]?.Value<bool>("readOnlyHint") == true &&
            invokeMeta["annotations"]?.Value<bool>("destructiveHint") == false);

        // /health exposes new metadata
        var health = JObject.Parse(await http.GetStringAsync("/health"));
        check("/health reports exposure metadata and totalTools",
            health.Value<string>("exposureMode") == "compact" &&
            health.Value<int>("totalTools") == 6 &&
            health.Value<int>("exposedTools") == 4);

        // /tools supports query overrides and rejects invalid values
        var toolsCompact = JObject.Parse(await http.GetStringAsync("/tools"));
        var toolsFull = JObject.Parse(await http.GetStringAsync("/tools?mode=full"));
        var toolsBad = await http.GetAsync("/tools?mode=invalid");
        check("/tools respects mode query and rejects invalid mode",
            toolsCompact["tools"]!.Count() == 4 &&
            toolsFull["tools"]!.Count() == 5 &&
            toolsBad.StatusCode == HttpStatusCode.BadRequest);

        // search_tools overview, keyword, names, toolset filter, mutation gate hiding
        var overview = UnwrapJson(await CallAsync(http, compact.Id, "search_tools", new JObject(), 11));
        check("search_tools overview includes toolset directory and hides mutating tools",
            overview["toolsets"] is JArray ts && ts.Count == Toolsets.All.Count &&
            overview["tools"]!.All(t => t.Value<string>("name") != "net_write"));

        var kw = UnwrapJson(await CallAsync(http, compact.Id, "search_tools", new JObject { ["query"] = "packets" }, 12));
        check("search_tools keyword match auto-includes schema when <=5 matches",
            kw.Value<int>("matched") == 1 &&
            kw["tools"]![0]!.Value<string>("name") == "net_read" &&
            kw["tools"]![0]!["inputSchema"] is JObject);

        var byNames = UnwrapJson(await CallAsync(http, compact.Id, "search_tools",
            new JObject { ["names"] = new JArray("data_lookup", "net_write") }, 13));
        check("search_tools names lookup returns schemas and excludes hidden mutating tools",
            byNames.Value<int>("matched") == 1 &&
            byNames["tools"]![0]!.Value<string>("name") == "data_lookup" &&
            byNames["tools"]![0]!["inputSchema"] is JObject);

        // invoke_tool calls hidden read-only, rejects hidden mutating when closed, rejects recursion, preserves image and error
        var invRead = await CallAsync(http, compact.Id, "invoke_tool",
            new JObject { ["name"] = "net_read", ["arguments"] = new JObject { ["packetId"] = 7 } }, 14);
        check("invoke_tool executes hidden read-only tool",
            invRead["result"]?.Value<bool?>("isError") != true &&
            JObject.Parse(invRead["result"]!["content"]![0]!.Value<string>("text")!).Value<int>("packetId") == 7);

        var invClosed = await CallAsync(http, compact.Id, "invoke_tool", new JObject { ["name"] = "net_write" }, 15);
        check("invoke_tool refuses hidden mutating tool while gate is closed",
            invClosed["result"]?.Value<bool?>("isError") == true &&
            invClosed["result"]!["content"]![0]!.Value<string>("text")!.Contains("disabled", StringComparison.OrdinalIgnoreCase));

        var invMeta = await CallAsync(http, compact.Id, "invoke_tool", new JObject { ["name"] = "search_tools" }, 16);
        check("invoke_tool refuses recursive meta-tool calls",
            invMeta["result"]?.Value<bool?>("isError") == true);

        var invErr = await CallAsync(http, compact.Id, "invoke_tool", new JObject { ["name"] = "data_fail" }, 17);
        check("invoke_tool preserves ToolException as isError=true",
            invErr["result"]?.Value<bool?>("isError") == true &&
            invErr["result"]!["content"]![0]!.Value<string>("text")!.Contains("data boom", StringComparison.Ordinal));

        var invImg = await CallAsync(http, compact.Id, "invoke_tool", new JObject { ["name"] = "data_img" }, 18);
        var invContent = invImg["result"]?["content"] as JArray;
        check("invoke_tool preserves McpPngResult native image block",
            invContent?.Count == 2 && invContent[1]?.Value<string>("type") == "image");

        // Direct tools/call on hidden tool works and still enforces AllowMutating
        var directRead = await CallAsync(http, compact.Id, "net_read", new JObject { ["packetId"] = 9 }, 19);
        var directMutClosed = await CallAsync(http, compact.Id, "net_write", new JObject(), 20);
        check("direct tools/call works on hidden read-only and blocks hidden mutating",
            directRead["result"]?.Value<bool?>("isError") != true &&
            directMutClosed["result"]?.Value<bool?>("isError") == true);

        // Open gate -> search_tools finds net_write and invoke_tool executes it
        Volatile.Write(ref gate, 1);
        check("opening gate notifies compact session", IsChange(await compactStream.JsonAsync()));
        var kwOpen = UnwrapJson(await CallAsync(http, compact.Id, "search_tools", new JObject { ["toolset"] = "network" }, 21));
        var invOpen = await CallAsync(http, compact.Id, "invoke_tool", new JObject { ["name"] = "net_write" }, 22);
        var compactListOpen = await PostAsync(http, "/mcp", "tools/list", 23, compact.Id);
        var invokeMetaOpen = compactListOpen["result"]!["tools"]!.First(t => t.Value<string>("name") == "invoke_tool");
        check("opening gate reveals mutating tool in search_tools and allows invoke_tool",
            kwOpen.Value<int>("matched") == 2 &&
            invOpen["result"]?.Value<bool?>("isError") != true &&
            invokeMetaOpen["annotations"]?.Value<bool>("destructiveHint") == true);

        // Second session in compact mode: manage_toolsets notifies ONLY the calling session
        var second = await InitializeAsync(http, "2025-06-18");
        await PostAsync(http, "/mcp", "notifications/initialized", null, second.Id);
        await using var secondStream = await Events.OpenAsync(http, "/mcp", second.Id);

        var enabledRes = UnwrapJson(await CallAsync(http, compact.Id, "manage_toolsets",
            new JObject { ["action"] = "enable", ["toolsets"] = new JArray("network") }, 24));
        check("manage_toolsets enable notifies calling session only",
            enabledRes.Value<bool>("changed") &&
            enabledRes["added"]!.Values<string>().Contains("net_read") &&
            IsChange(await compactStream.JsonAsync()) &&
            await secondStream.IsQuietAsync());
        var afterEnable = ToolNames(await PostAsync(http, "/mcp", "tools/list", 25, compact.Id));
        check("enabled toolset appears in refreshed tools/list", afterEnable.Contains("net_read") && afterEnable.Contains("net_write"));

        var disableCore = await CallAsync(http, compact.Id, "manage_toolsets",
            new JObject { ["action"] = "disable", ["toolsets"] = new JArray("core") }, 26);
        var unknownTs = await CallAsync(http, compact.Id, "manage_toolsets",
            new JObject { ["action"] = "enable", ["toolsets"] = new JArray("nope") }, 27);
        check("manage_toolsets refuses disabling core and unknown toolsets",
            disableCore["result"]?.Value<bool?>("isError") == true &&
            unknownTs["result"]?.Value<bool?>("isError") == true);

        // Editing a tool outside second's active toolsets does NOT notify second
        var netTool = registry.Find("net_read")!;
        registry.Replace(new McpTool
        {
            Name = netTool.Name, Title = netTool.Title, Description = "Updated packet metadata.",
            InputSchema = netTool.InputSchema, Handler = netTool.Handler,
        });
        check("editing tool in active toolset notifies compact session but not inactive second session",
            IsChange(await compactStream.JsonAsync()) && await secondStream.IsQuietAsync());
        _ = await PostAsync(http, "/mcp", "tools/list", 28, compact.Id);

        var resetRes = UnwrapJson(await CallAsync(http, compact.Id, "manage_toolsets",
            new JObject { ["action"] = "reset" }, 29));
        check("manage_toolsets reset restores initial toolsets and emits notification",
            resetRes.Value<bool>("changed") && IsChange(await compactStream.JsonAsync()));
        _ = await PostAsync(http, "/mcp", "tools/list", 30, compact.Id);

        // Query overrides: ?mode=full, ?toolsets=data, legacy /sse?toolsets=network, invalid queries
        var fullOverride = await InitializeAsync(http, "2025-06-18", "/mcp?mode=full");
        await PostAsync(http, "/mcp", "notifications/initialized", null, fullOverride.Id);
        await using var fullStream = await Events.OpenAsync(http, "/mcp", fullOverride.Id);
        var fullList = await PostAsync(http, "/mcp", "tools/list", 31, fullOverride.Id);
        check("?mode=full exposes all visible tools without meta-tools",
            ToolNames(fullList).Count == 6 && !ToolNames(fullList).Contains("search_tools"));

        var tsOverride = await InitializeAsync(http, "2025-06-18", "/mcp?mode=toolsets&toolsets=data");
        var tsList = ToolNames(await PostAsync(http, "/mcp", "tools/list", 32, tsOverride.Id));
        check("?mode=toolsets&toolsets=data exposes core + data + search_tools + manage_toolsets without invoke_tool",
            tsList.Contains("data_lookup") && tsList.Contains("search_tools") &&
            tsList.Contains("manage_toolsets") && !tsList.Contains("invoke_tool") && !tsList.Contains("net_read"));

        var badMode = await PostAsync(http, "/mcp?mode=bogus", "initialize", 33, null,
            new JObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JObject() });
        var badTs = await PostAsync(http, "/mcp?toolsets=bogus", "initialize", 34, null,
            new JObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JObject() });
        var badSse = await http.GetAsync("/sse?mode=bogus");
        check("invalid mode/toolsets query params are rejected on /mcp and /sse",
            badMode["error"]?.Value<int>("code") == -32602 &&
            badTs["error"]?.Value<int>("code") == -32602 &&
            badSse.StatusCode == HttpStatusCode.BadRequest);

        await using var legacyTs = await Events.OpenAsync(http, "/sse?mode=toolsets&toolsets=network", null);
        var legacyEp = await legacyTs.NextAsync();
        await PostAsync(http, legacyEp.Data, "initialize", 35, null,
            new JObject { ["protocolVersion"] = "2024-11-05", ["capabilities"] = new JObject() });
        _ = await legacyTs.JsonAsync();
        await PostAsync(http, legacyEp.Data, "tools/list", 36, null);
        var legacyList = await legacyTs.JsonAsync();
        check("legacy /sse honors ?mode and ?toolsets overrides",
            ToolNames(legacyList).Contains("net_read") && !ToolNames(legacyList).Contains("data_lookup"));

        // Dynamic DefaultToolsets change notifies non-overridden compact sessions only, not ?mode=full session
        Volatile.Write(ref defaultToolsets, new[] { "data" });
        check("DefaultToolsets change notifies non-overridden session only",
            IsChange(await compactStream.JsonAsync()) &&
            IsChange(await secondStream.JsonAsync()) &&
            await fullStream.IsQuietAsync());
    }

    private static HashSet<string> ToolNames(JObject response) =>
        response["result"]?["tools"]?.Select(t => t.Value<string>("name")!).ToHashSet(StringComparer.Ordinal)
        ?? new HashSet<string>(StringComparer.Ordinal);

    private static Task<JObject> CallAsync(HttpClient http, string session, string name, JObject args, int id) =>
        PostAsync(http, "/mcp", "tools/call", id, session, new JObject { ["name"] = name, ["arguments"] = args });

    private static JObject UnwrapJson(JObject reply) =>
        JObject.Parse(reply["result"]!["content"]![0]!.Value<string>("text")!);

    private static bool IsChange(JObject message) => message.Value<string>("jsonrpc") == "2.0" &&
        message.Value<string>("method") == "notifications/tools/list_changed" && message["id"] is null;
    private static bool HasTool(JObject result, string name) => result["result"]?["tools"]?.Any(t => t["name"]?.Value<string>() == name) == true;
    private static async Task<(string Id, JObject Result)> InitializeAsync(HttpClient http, string version, string path = "/mcp")
    {
        using var response = await SendAsync(http, path, "initialize", 1, null,
            new JObject { ["protocolVersion"] = version, ["capabilities"] = new JObject() });
        return (response.Headers.GetValues("Mcp-Session-Id").Single(), (JObject)JObject.Parse(await response.Content.ReadAsStringAsync())["result"]!);
    }
    private static async Task<JObject> PostAsync(HttpClient http, string path, string method, int? id, string? session, JObject? args = null)
    {
        using var response = await SendAsync(http, path, method, id, session, args);
        var text = await response.Content.ReadAsStringAsync();
        return text.Length == 0 ? new JObject() : JObject.Parse(text);
    }
    private static Task<HttpResponseMessage> SendAsync(HttpClient http, string path, string method, int? id, string? session, JObject? args)
    {
        var body = new JObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (id is not null) body["id"] = id;
        if (args is not null) body["params"] = args;
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json") };
        if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
        return http.SendAsync(request);
    }
    private sealed class Inline : IGameThread { public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action()); }

    private sealed class Events : IAsyncDisposable
    {
        private readonly HttpResponseMessage response;
        private readonly StreamReader reader;
        private readonly CancellationTokenSource lifetime = new();
        private readonly Channel<(string Event, string Data)> messages = Channel.CreateUnbounded<(string, string)>();
        private readonly Task pump;
        private Events(HttpResponseMessage response, Stream stream)
        {
            this.response = response;
            reader = new StreamReader(stream);
            pump = Task.Run(async () =>
            {
                try
                {
                    var name = "message"; var data = new StringBuilder();
                    while (await reader.ReadLineAsync(lifetime.Token) is { } line)
                    {
                        if (line.StartsWith("event:")) name = line[6..].Trim();
                        else if (line.StartsWith("data:")) { if (data.Length > 0) data.Append('\n'); data.Append(line[5..].TrimStart()); }
                        else if (line.Length == 0 && data.Length > 0) { messages.Writer.TryWrite((name, data.ToString())); data.Clear(); name = "message"; }
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
                finally { messages.Writer.TryComplete(); }
            });
        }
        internal static async Task<Events> OpenAsync(HttpClient http, string path, string? session)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Accept", "text/event-stream");
            if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).WaitAsync(TimeSpan.FromSeconds(5));
            response.EnsureSuccessStatusCode();
            return new Events(response, await response.Content.ReadAsStreamAsync());
        }
        internal async Task<(string Event, string Data)> NextAsync() => await messages.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        internal async Task<JObject> JsonAsync() => JObject.Parse((await NextAsync()).Data);
        internal async Task<bool> IsQuietAsync()
        {
            using var deadline = new CancellationTokenSource(250);
            try { return !await messages.Reader.WaitToReadAsync(deadline.Token); }
            catch (OperationCanceledException) { return true; }
        }
        internal async Task<bool> EndedAsync()
        {
            try { await pump.WaitAsync(TimeSpan.FromSeconds(3)); return true; }
            catch (TimeoutException) { return false; }
        }
        public async ValueTask DisposeAsync()
        {
            lifetime.Cancel(); response.Dispose(); reader.Dispose();
            await pump; lifetime.Dispose();
        }
    }
}
