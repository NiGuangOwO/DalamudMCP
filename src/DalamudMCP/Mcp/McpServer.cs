using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Mcp;

/// <summary>Executes a delegate on the game's framework (main) thread.</summary>
public interface IGameThread
{
    Task<T> InvokeAsync<T>(Func<T> func);
}

/// <summary>
/// A Model Context Protocol server implementing:
/// <list type="bullet">
/// <item>Streamable HTTP transport (protocol 2025-03-26 / 2025-06-18) on <c>/mcp</c></item>
/// <item>Legacy HTTP+SSE transport (protocol 2024-11-05) on <c>/sse</c> + <c>/messages</c></item>
/// </list>
/// </summary>
public sealed class McpServer : IDisposable
{
    /// <summary>Protocol revisions this server can speak, newest first.</summary>
    private static readonly string[] SupportedProtocolVersions =
    {
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    };

    public const string ServerName = "dalamud-mcp";
    public const string ServerVersion = "1.0.0";
    internal const string SearchToolsName = "search_tools";
    internal const string InvokeToolName = "invoke_tool";
    internal const string ManageToolsetsName = "manage_toolsets";
    private const int DefaultSearchLimit = 15;
    private const int MaxSearchLimit = 50;
    private const int MaxSearchSchemas = 10;

    private readonly ToolRegistry registry;
    private readonly IGameThread gameThread;
    private readonly Action<string> log;
    private readonly MiniHttpServer http;

    private static readonly TimeSpan SseKeepAliveInterval = TimeSpan.FromSeconds(20);
    private const int MaxSessions = 64;
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);
    private readonly object sessionLock = new();
    private readonly CancellationTokenSource cts = new();
    private Timer? catalogTimer;
    private bool notificationsEnabled;
    private string? lastDefaultExposureKey;
    private int disposed;
    private const string ToolsChangedMessage = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\"}";

    public McpServer(ToolRegistry registry, IGameThread gameThread, Action<string> log)
    {
        this.registry = registry;
        this.gameThread = gameThread;
        this.log = log;
        http = new MiniHttpServer(RouteAsync, log);
    }

    public bool IsRunning => http.IsRunning;
    public int Port { get; private set; }
    internal Guid LocalInstanceId { get; private set; }

    /// <summary>Supplies the auth token required on requests, or null when auth is disabled.</summary>
    public Func<string?> TokenProvider { get; set; } = () => null;

    /// <summary>Supplies the default tool exposure mode for sessions without a query override.</summary>
    public Func<string> DefaultExposureMode { get; set; } = () => ToolExposure.Full;

    /// <summary>Supplies the default optional toolsets enabled for sessions without a query override.</summary>
    public Func<IEnumerable<string>> DefaultToolsets { get; set; } = Array.Empty<string>;

    /// <summary>Current bundled guidance; optional so standalone protocol hosts stay independent.</summary>
    public Func<JObject?>? GuidanceMetadataProvider { get; set; }
    public string GuidanceInstructions { get; set; } = string.Empty;

    /// <summary>
    /// When this returns true, every JSON-RPC request and its outcome (method, id, tool name,
    /// elapsed ms) is written to the plugin log. Read live, so toggling it in the settings window
    /// takes effect immediately. Off by default: a polling agent can issue many calls per second.
    /// </summary>
    public Func<bool> LogRequests { get; set; } = () => false;

    public void Start(int port, bool useAvailablePortOnConflict = false)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        Stop();
        registry.RefreshCatalog();
        lastDefaultExposureKey = ComputeDefaultExposureKey();
        LocalInstanceId = Guid.NewGuid();
        try { http.Start(port); }
        catch (SocketException ex) when (useAvailablePortOnConflict && ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            http.Start(0);
        }
        Port = http.Port;
        lock (sessionLock) notificationsEnabled = true;
        registry.CatalogChanged += OnCatalogChanged;
        catalogTimer = new Timer(_ =>
        {
            try { CheckCatalogUpdates(); }
            catch (Exception ex) { log($"catalog change check failed: {ex.GetType().Name}: {ex.Message}"); }
        }, null, 100, 100);
    }

    public void Stop()
    {
        lock (sessionLock)
        {
            notificationsEnabled = false;
            foreach (var session in sessions.Values)
            {
                session.CancelSse();
                session.Stream.Writer.TryComplete();
            }
            sessions.Clear();
        }
        registry.CatalogChanged -= OnCatalogChanged;
        Interlocked.Exchange(ref catalogTimer, null)?.Dispose();
        http.Stop();
    }

    private void CheckCatalogUpdates()
    {
        registry.RefreshCatalog();
        var key = ComputeDefaultExposureKey();
        var exposureChanged = false;
        lock (sessionLock)
        {
            if (!string.Equals(lastDefaultExposureKey, key, StringComparison.Ordinal))
            {
                lastDefaultExposureKey = key;
                exposureChanged = true;
            }
        }
        if (exposureChanged) NotifyCatalogChanged();
    }

    private void OnCatalogChanged() => NotifyCatalogChanged();

    private void NotifyCatalogChanged()
    {
        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var defaultMode = NormalizeDefaultMode();
        var defaultToolsets = NormalizeDefaultToolsets();

        (Session Session, string? ModeOverride, string[]? ActiveOverride, string? EmittedHash)[] targets;
        lock (sessionLock)
        {
            if (!notificationsEnabled) return;
            targets = sessions.Values
                .Where(s => s.Initialized)
                .Select(s => (s, s.ModeOverride, s.ActiveToolsetsOverride?.ToArray(), s.LastEmittedCatalogHash))
                .ToArray();
        }

        if (targets.Length == 0) return;

        var changed = new List<(Session Session, string Hash)>();
        foreach (var target in targets)
        {
            var mode = target.ModeOverride ?? defaultMode;
            var active = target.ActiveOverride is not null
                ? new HashSet<string>(target.ActiveOverride, StringComparer.Ordinal)
                : new HashSet<string>(defaultToolsets, StringComparer.Ordinal);
            var catalog = BuildCatalog(snapshot.Tools, allowMutating, mode, active);
            if (!string.Equals(catalog.Hash, target.EmittedHash, StringComparison.Ordinal))
                changed.Add((target.Session, catalog.Hash));
        }

        if (changed.Count == 0) return;
        lock (sessionLock)
        {
            if (!notificationsEnabled) return;
            foreach (var (session, hash) in changed)
            {
                if (sessions.ContainsKey(session.Id) && session.Initialized)
                {
                    session.LastEmittedCatalogHash = hash;
                    QueueToolsChangedLocked(session);
                }
            }
        }
    }

    private static void QueueToolsChangedLocked(Session session)
    {
        if (session.ToolsChangedPending) return;
        session.ToolsChangedPending = session.Stream.Writer.TryWrite(new SessionMessage(ToolsChangedMessage, true));
    }

    private sealed record SessionMessage(string Json, bool ToolsChanged = false);

    private sealed class Session
    {
        public required string Id { get; init; }
        public string ProtocolVersion { get; set; } = SupportedProtocolVersions[0];
        public bool Initialized { get; set; }
        public string? ModeOverride { get; set; }
        public HashSet<string>? InitialToolsetsOverride { get; set; }
        public HashSet<string>? ActiveToolsetsOverride { get; set; }
        public string? ListedCatalogHash { get; set; }
        public string? LastEmittedCatalogHash { get; set; }
        public bool ToolsChangedPending { get; set; }
        public DateTime LastSeen { get; set; } = DateTime.UtcNow;

        /// <summary>Queue of messages destined for a standalone GET SSE stream.</summary>
        public Channel<SessionMessage> Stream { get; } = Channel.CreateBounded<SessionMessage>(
            new BoundedChannelOptions(256)
            {
                SingleReader = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

        private CancellationTokenSource? activeSse;

        public CancellationTokenSource BeginSse(CancellationToken serverToken)
        {
            var next = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            var previous = Interlocked.Exchange(ref activeSse, next);
            if (previous is not null)
            {
                // Signal cancellation only; the owning SSE coroutine disposes its own CTS in EndSse.
                try { previous.Cancel(); } catch (ObjectDisposedException) { }
            }
            return next;
        }

        public void EndSse(CancellationTokenSource current)
        {
            Interlocked.CompareExchange(ref activeSse, null, current);
            try { current.Dispose(); } catch (ObjectDisposedException) { }
        }

        public void CancelSse()
        {
            var previous = Interlocked.Exchange(ref activeSse, null);
            if (previous is not null)
            {
                // Signal cancellation only; the owning SSE coroutine disposes its own CTS in EndSse.
                try { previous.Cancel(); } catch (ObjectDisposedException) { }
            }
        }
    }

    /// <summary>
    /// Mutable holder for the per-request session. Needed because <c>initialize</c>
    /// creates a session and the dispatch chain must observe that creation;
    /// <c>ref</c> parameters cannot be used across <c>await</c>.
    /// </summary>
    private sealed class SessionRef
    {
        public Session? Value { get; set; }
    }

    // ---------------------------------------------------------------- routing

    private async Task<bool> RouteAsync(HttpContext ctx)
    {
        var method = ctx.Method.ToUpperInvariant();
        var path = ctx.Path.TrimEnd('/');
        if (path.Length == 0) path = "/";

        try
        {
            if (!IsLoopbackHost(ctx.Header("Host")))
            {
                await ctx.WriteJsonAsync(
                    Json.Serialize(new { error = "host_not_allowed", message = "Host header must be a loopback address" }),
                    403, "Forbidden").ConfigureAwait(false);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(ctx.Header("Origin")))
            {
                await ctx.WriteJsonAsync(
                    Json.Serialize(new { error = "origin_not_allowed", message = "cross-origin browser requests are rejected" }),
                    403, "Forbidden").ConfigureAwait(false);
                return true;
            }

            if (method == "OPTIONS")
            {
                await ctx.WriteEmptyAsync(405, "Method Not Allowed").ConfigureAwait(false);
                return true;
            }

            if (path == "/" && method == "GET")
            {
                await ctx.WriteJsonAsync(Json.Serialize(new
                {
                    server = ServerName,
                    version = ServerVersion,
                    localInstanceId = LocalInstanceId.ToString("N"),
                    authRequired = !string.IsNullOrEmpty(TokenProvider()),
                    transport = new
                    {
                        streamableHttp = "/mcp",
                        legacySse = "/sse",
                        legacyMessages = "/messages",
                    },
                    endpoints = new { health = "/health", tools = "/tools" },
                })).ConfigureAwait(false);
                return true;
            }

            if (!Authorize(ctx))
            {
                await ctx.WriteJsonAsync(
                    Json.Serialize(new { error = "unauthorized", message = "missing or invalid bearer token" }),
                    401, "Unauthorized").ConfigureAwait(false);
                return true;
            }

            switch (path)
            {
                case "/health" when method == "GET":
                    await HandleHealthAsync(ctx).ConfigureAwait(false);
                    return true;

                case "/tools" when method == "GET":
                    await HandleToolCatalogAsync(ctx).ConfigureAwait(false);
                    return true;

                case "/mcp":
                    return await HandleStreamableHttpAsync(ctx, method).ConfigureAwait(false);

                case "/sse" when method == "GET":
                    return await HandleLegacySseAsync(ctx).ConfigureAwait(false);

                case "/messages":
                    return await HandleLegacyMessageAsync(ctx, method).ConfigureAwait(false);

                default:
                    await ctx.WriteJsonAsync(
                        Json.Serialize(new { error = "not_found", path = ctx.Path }),
                        404, "Not Found").ConfigureAwait(false);
                    return true;
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            log($"route {method} {path} failed: {ex.GetType().Name}: {ex.Message}");
            ctx.CloseAfterResponse = true;
            if (!ctx.ResponseStarted)
            {
                await ctx.WriteJsonAsync(
                    Json.Serialize(new { error = "internal", message = ex.Message }),
                    500, "Internal Server Error").ConfigureAwait(false);
            }

            return false;
        }
    }

    private static bool IsLoopbackHost(string hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader)) return true;
        var host = hostHeader.Trim();
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']');
            if (close < 0) return false;
            var addr = host[1..close];
            if (close + 1 < host.Length && host[close + 1] != ':') return false;
            if (close + 1 < host.Length && !int.TryParse(host[(close + 2)..], out _)) return false;
            return string.Equals(addr, "::1", StringComparison.Ordinal);
        }
        var colon = host.LastIndexOf(':');
        if (colon >= 0)
        {
            if (!int.TryParse(host[(colon + 1)..], out _)) return false;
            host = host[..colon];
        }
        return host.Equals("127.0.0.1", StringComparison.Ordinal) ||
               host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool FixedEquals(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private bool Authorize(HttpContext ctx)
    {
        var expected = TokenProvider();
        if (string.IsNullOrEmpty(expected)) return true;

        var header = ctx.Header("Authorization");
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return FixedEquals(header[7..].Trim(), expected);

        var query = ctx.QueryParam("token");
        return query is not null && FixedEquals(query, expected);
    }

    private async Task HandleHealthAsync(HttpContext ctx)
    {
        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var mode = NormalizeDefaultMode();
        var enabledToolsets = NormalizeDefaultToolsets();
        var catalog = BuildCatalog(snapshot.Tools, allowMutating, mode, new HashSet<string>(enabledToolsets, StringComparer.Ordinal));
        await ctx.WriteJsonAsync(Json.Serialize(new
        {
            status = "ok",
            server = ServerName,
            version = ServerVersion,
            buildMvid = typeof(McpServer).Module.ModuleVersionId,
            protocolVersions = SupportedProtocolVersions,
            tools = snapshot.Tools.Length,
            totalTools = registry.Count,
            exposedTools = catalog.Tools.Length,
            exposureMode = mode,
            enabledToolsets,
            toolListChanged = true,
            toolCatalogRevision = snapshot.Revision,
            mutatingToolsEnabled = allowMutating,
            sessions = SessionCount(),
            authRequired = !string.IsNullOrEmpty(TokenProvider()),
            agentGuidance = GuidanceMetadataProvider?.Invoke(),
        })).ConfigureAwait(false);
    }

    private async Task HandleToolCatalogAsync(HttpContext ctx)
    {
        if (!TryParseExposureQuery(ctx, out var modeOverride, out var toolsetsOverride, out var error))
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "invalid_params", message = error }),
                400, "Bad Request").ConfigureAwait(false);
            return;
        }

        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var mode = modeOverride ?? NormalizeDefaultMode();
        var active = toolsetsOverride ?? new HashSet<string>(NormalizeDefaultToolsets(), StringComparer.Ordinal);
        var catalog = BuildCatalog(snapshot.Tools, allowMutating, mode, active);
        var payload = catalog.Tools.Select(t => new
        {
            name = t.Value<string>("name"),
            title = t.Value<string>("title"),
            description = t.Value<string>("description"),
            toolset = GetCatalogItemToolset(t, snapshot.Tools),
            mutating = t["annotations"]?.Value<bool?>("destructiveHint") == true,
        });
        await ctx.WriteJsonAsync(Json.Serialize(new
        {
            exposureMode = mode,
            activeToolsets = active.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            totalAvailable = snapshot.Tools.Length,
            tools = payload,
        })).ConfigureAwait(false);
    }

    // ------------------------------------------------- streamable HTTP (new)

    private async Task<bool> HandleStreamableHttpAsync(HttpContext ctx, string method)
    {
        switch (method)
        {
            case "POST":
                return await StreamablePostAsync(ctx).ConfigureAwait(false);

            case "GET":
                return await StreamableGetAsync(ctx).ConfigureAwait(false);

            case "DELETE":
            {
                var id = ctx.Header("Mcp-Session-Id");
                if (!string.IsNullOrEmpty(id)) DropSession(id);
                await ctx.WriteEmptyAsync(204, "No Content").ConfigureAwait(false);
                return true;
            }

            default:
                await ctx.WriteEmptyAsync(405, "Method Not Allowed").ConfigureAwait(false);
                return true;
        }
    }

    private async Task<bool> StreamablePostAsync(HttpContext ctx)
    {
        var body = ctx.BodyText;
        if (string.IsNullOrWhiteSpace(body))
        {
            await ctx.WriteJsonAsync(Json.Serialize(new { error = "empty_body" }), 400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        JToken parsed;
        try
        {
            parsed = JToken.Parse(body);
        }
        catch (Exception ex)
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "parse_error", message = ex.Message }), 400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        var incomingSessionId = ctx.Header("Mcp-Session-Id");

        // Everything except the handshake itself must carry the session minted by
        // `initialize`. Without it the negotiated protocol version and the session's
        // stream queue are silently dropped, and a client that lost its id would keep
        // working against a session nobody is tracking.
        if (string.IsNullOrEmpty(incomingSessionId) && RequiresSession(parsed))
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new
                {
                    error = "session_required",
                    message = "this server requires the Mcp-Session-Id issued by initialize",
                }),
                400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        var sessionRef = new SessionRef();
        if (!string.IsNullOrEmpty(incomingSessionId))
        {
            var existing = GetSession(incomingSessionId);
            if (existing is null)
            {
                // A previously valid session id that we no longer know must be
                // reported as gone so the client re-initializes instead of looping.
                await ctx.WriteJsonAsync(
                    Json.Serialize(new { error = "session_not_found" }), 404, "Not Found").ConfigureAwait(false);
                return true;
            }

            sessionRef.Value = existing;
            existing.LastSeen = DateTime.UtcNow;
        }

        var accept = ctx.Header("Accept");
        var acceptsJson = accept.Length == 0 || accept.Contains("application/json", StringComparison.OrdinalIgnoreCase)
                                              || accept.Contains("*/*", StringComparison.Ordinal);
        var acceptsSse = accept.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);

        // The spec lets the server answer a call with either a JSON body or an SSE
        // stream. JSON is preferred whenever the client accepts it: a one-shot SSE
        // response must be terminated (and its socket closed) after the single frame,
        // which costs the client its pooled keep-alive connection on every call.
        // The stream is only used when SSE is the sole supported encoding.
        var wantsSse = acceptsSse && !acceptsJson;

        // A JSON-RPC batch never contains a request that must stream (notifications
        // are the only batchable member in practice), so handle it as one payload.
        if (parsed is JArray batch)
        {
            if (batch.Count == 0)
            {
                await ctx.WriteJsonAsync(
                    Json.Error(null, -32600, "Invalid Request: empty batch").ToString(Newtonsoft.Json.Formatting.None),
                    200, "OK").ConfigureAwait(false);
                return true;
            }

            var responses = new JArray();
            foreach (var item in batch)
            {
                if (item is not JObject reqObj)
                {
                    responses.Add(Json.Error(null, -32600, "Invalid Request: batch element must be an object"));
                    continue;
                }
                var response = await DispatchAsync(reqObj, sessionRef, ctx).ConfigureAwait(false);
                if (response is not null) responses.Add(response);
            }

            var batchHeaders = new List<KeyValuePair<string, string>>();
            AddSessionHeader(sessionRef.Value, batchHeaders);

            if (responses.Count == 0)
            {
                await ctx.WriteResponseAsync(202, "Accepted", "application/json; charset=utf-8",
                    Array.Empty<byte>(), batchHeaders).ConfigureAwait(false);
                return true;
            }

            await ctx.WriteResponseAsync(200, "OK", "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes(responses.ToString(Newtonsoft.Json.Formatting.None)),
                batchHeaders).ConfigureAwait(false);
            return true;
        }

        if (parsed is not JObject request)
        {
            await ctx.WriteJsonAsync(Json.Serialize(new { error = "invalid_request" }), 400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        var isCall = StringField(request, "method") == "tools/call";

        // Long-running tool calls may be answered either immediately as JSON or
        // streamed as SSE. Honor the client's Accept preference when it asks for SSE.
        if (wantsSse && isCall)
        {
            // The stream is completed and the socket closed below, so the head must
            // say "close" - otherwise the client pools a connection that is already gone.
            ctx.CloseAfterResponse = true;
            var sseHeaders = new List<KeyValuePair<string, string>>();
            AddSessionHeader(sessionRef.Value, sseHeaders);
            await ctx.BeginEventStreamAsync(extraHeaders: sseHeaders).ConfigureAwait(false);
            var response = await DispatchAsync(request, sessionRef, ctx).ConfigureAwait(false);
            if (response is not null)
                await ctx.SendEventAsync("message", response.ToString(Newtonsoft.Json.Formatting.None)).ConfigureAwait(false);
            await ctx.EndChunkedResponseAsync().ConfigureAwait(false);
            return false; // stream is complete; connection closes
        }

        var single = await DispatchAsync(request, sessionRef, ctx).ConfigureAwait(false);

        var extraHeaders = new List<KeyValuePair<string, string>>();
        AddSessionHeader(sessionRef.Value, extraHeaders);

        if (single is null)
        {
            await ctx.WriteResponseAsync(202, "Accepted", "application/json; charset=utf-8",
                Array.Empty<byte>(), extraHeaders).ConfigureAwait(false);
            return true;
        }

        await ctx.WriteResponseAsync(200, "OK", "application/json; charset=utf-8",
            Encoding.UTF8.GetBytes(single.ToString(Newtonsoft.Json.Formatting.None)),
            extraHeaders).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// True when this payload must arrive on an established session. Only
    /// <c>initialize</c> may create one, so it is the sole method allowed through
    /// without <c>Mcp-Session-Id</c>.
    /// </summary>
    private static string? StringField(JObject? obj, string name) =>
        obj is not null && obj.TryGetValue(name, out var tok) && tok.Type == JTokenType.String
            ? tok.Value<string>()
            : null;

    private static bool RequiresSession(JToken parsed)
    {
        static bool IsHandshake(JObject o) =>
            string.Equals(StringField(o, "method"), "initialize", StringComparison.Ordinal);

        return parsed switch
        {
            JObject single => !IsHandshake(single),
            JArray batch => !batch.OfType<JObject>().Any(IsHandshake),
            _ => true,
        };
    }

    private void AddSessionHeader(Session? session, List<KeyValuePair<string, string>> headers)
    {
        if (session is not null)
        {
            headers.Add(new KeyValuePair<string, string>("Mcp-Session-Id", session.Id));
            headers.Add(new KeyValuePair<string, string>("Mcp-Protocol-Version", session.ProtocolVersion));
        }
    }

    private async Task<bool> StreamableGetAsync(HttpContext ctx)
    {
        var id = ctx.Header("Mcp-Session-Id");
        if (string.IsNullOrEmpty(id))
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "session_required", message = "GET /mcp requires a valid Mcp-Session-Id header" }),
                400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        var session = GetSession(id);
        if (session is null)
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "session_not_found" }),
                404, "Not Found").ConfigureAwait(false);
            return true;
        }

        session.LastSeen = DateTime.UtcNow;
        var currentHash = ComputeSessionCatalog(session).Hash;
        lock (sessionLock)
            if (session.Initialized && !string.Equals(session.ListedCatalogHash, currentHash, StringComparison.Ordinal))
            {
                session.LastEmittedCatalogHash = currentHash;
                QueueToolsChangedLocked(session);
            }

        // Returning false below closes the socket once the stream drains, so the
        // response head must not promise keep-alive.
        ctx.CloseAfterResponse = true;
        var sse = session.BeginSse(cts.Token);
        var sseStarted = false;
        try
        {
            await ctx.BeginEventStreamAsync(ct: sse.Token).ConfigureAwait(false);
            sseStarted = true;
            await PumpSessionSseAsync(ctx, session, sse.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* server shutting down or superseded by newer GET */ }
        catch (IOException) { /* client disconnected */ }
        catch (ObjectDisposedException) { /* client disconnected */ }
        finally
        {
            session.EndSse(sse);
            // An SSE write has no application-level acknowledgement. If a client reconnects
            // without having fetched the new catalog, retain one invalidation for that session.
            var afterHash = ComputeSessionCatalog(session).Hash;
            lock (sessionLock)
                if (notificationsEnabled && sessions.ContainsKey(session.Id) && session.Initialized &&
                    !string.Equals(session.ListedCatalogHash, afterHash, StringComparison.Ordinal))
                {
                    session.LastEmittedCatalogHash = afterHash;
                    QueueToolsChangedLocked(session);
                }
            if (sseStarted)
                await ctx.EndChunkedResponseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return false;
    }

    private async Task PumpSessionSseAsync(HttpContext ctx, Session session, CancellationToken ct)
    {
        var reader = session.Stream.Reader;
        while (!ct.IsCancellationRequested)
        {
            var waitRead = reader.WaitToReadAsync(ct).AsTask();
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var keepAlive = Task.Delay(SseKeepAliveInterval, delayCts.Token);
            var done = await Task.WhenAny(waitRead, keepAlive).ConfigureAwait(false);
            if (!ReferenceEquals(done, waitRead))
            {
                await ctx.WriteChunkAsync(Encoding.ASCII.GetBytes(": keepalive\n\n"), ct).ConfigureAwait(false);
                continue;
            }
            delayCts.Cancel();
            if (!await waitRead.ConfigureAwait(false)) break;
            while (reader.TryRead(out var message))
            {
                if (message.ToolsChanged) lock (sessionLock) session.ToolsChangedPending = false;
                await ctx.SendEventAsync("message", message.Json, ct).ConfigureAwait(false);
            }
        }
    }

    // -------------------------------------------------- legacy HTTP+SSE (old)

    private async Task<bool> HandleLegacySseAsync(HttpContext ctx)
    {
        if (!TryParseExposureQuery(ctx, out var modeOverride, out var toolsetsOverride, out var error))
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "invalid_params", message = error }),
                400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        var session = CreateSession();
        lock (sessionLock)
        {
            session.ModeOverride = modeOverride;
            session.InitialToolsetsOverride = toolsetsOverride is null ? null : new HashSet<string>(toolsetsOverride, StringComparer.Ordinal);
            session.ActiveToolsetsOverride = toolsetsOverride is null ? null : new HashSet<string>(toolsetsOverride, StringComparer.Ordinal);
        }

        // The 2024-11-05 transport has no per-request response channel: every
        // response is correlated by session over the stream opened here.
        ctx.CloseAfterResponse = true;
        await ctx.BeginEventStreamAsync().ConfigureAwait(false);
        await ctx.SendEventAsync("endpoint", $"/messages?sessionId={session.Id}").ConfigureAwait(false);

        try
        {
            await foreach (var message in session.Stream.Reader.ReadAllAsync(cts.Token).ConfigureAwait(false))
            {
                if (message.ToolsChanged) lock (sessionLock) session.ToolsChangedPending = false;
                await ctx.SendEventAsync("message", message.Json, cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* server shutting down */ }
        catch (IOException) { /* client disconnected */ }
        catch (ObjectDisposedException) { /* client disconnected */ }
        finally
        {
            await ctx.EndChunkedResponseAsync(CancellationToken.None).ConfigureAwait(false);
            DropSession(session.Id);
        }

        return false;
    }

    private async Task<bool> HandleLegacyMessageAsync(HttpContext ctx, string method)
    {
        if (method != "POST")
        {
            await ctx.WriteEmptyAsync(405, "Method Not Allowed").ConfigureAwait(false);
            return true;
        }

        var sessionId = ctx.QueryParam("sessionId");
        var session = string.IsNullOrEmpty(sessionId) ? null : GetSession(sessionId);
        if (session is null)
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "session_not_found" }), 404, "Not Found").ConfigureAwait(false);
            return true;
        }

        session.LastSeen = DateTime.UtcNow;

        JToken parsed;
        try
        {
            parsed = JToken.Parse(ctx.BodyText);
        }
        catch (Exception ex)
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "parse_error", message = ex.Message }), 400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        List<JObject> requests;
        if (parsed is JArray arr)
        {
            requests = arr.OfType<JObject>().ToList();
        }
        else if (parsed is JObject obj)
        {
            requests = new List<JObject> { obj };
        }
        else
        {
            await ctx.WriteJsonAsync(
                Json.Serialize(new { error = "invalid_request", message = "expected a JSON-RPC object or array" }),
                400, "Bad Request").ConfigureAwait(false);
            return true;
        }

        // The legacy transport acknowledges the POST immediately; results arrive on /sse.
        ctx.CloseAfterResponse = true;
        await ctx.WriteEmptyAsync(202, "Accepted").ConfigureAwait(false);

        // The session already exists (resolved above), but dispatch expects a ref holder
        // so a late `initialize` can still publish the session it created.
        var sessionRef = new SessionRef { Value = session };

        foreach (var request in requests)
        {
            var response = await DispatchAsync(request, sessionRef, ctx).ConfigureAwait(false);
            if (response is null) continue;
            if (!session.Stream.Writer.TryWrite(new SessionMessage(response.ToString(Newtonsoft.Json.Formatting.None))))
                break;
        }

        return false;
    }

    // ---------------------------------------------------------- JSON-RPC core

    /// <summary>
    /// Handles one JSON-RPC request/notification and returns the response object,
    /// or null for notifications and client responses.
    /// </summary>
    private async Task<JObject?> DispatchAsync(JObject request, SessionRef sessionRef, HttpContext ctx)
    {
        var id = request["id"];
        var method = StringField(request, "method");
        var isNotification = id is null || id.Type == JTokenType.Null;

        if (string.IsNullOrEmpty(method))
        {
            return isNotification ? null : Json.Error(id, -32600, "Invalid Request: missing method");
        }

        // Request logging is opt-in (see LogRequests). The stopwatch is only allocated when it is on,
        // so the disabled path costs one delegate call per message.
        var watch = LogRequests() ? System.Diagnostics.Stopwatch.StartNew() : null;
        if (watch is not null) log($"[mcp] -> {Describe(request, method)}");

        JObject? Finish(JObject? response)
        {
            if (watch is not null)
            {
                var outcome = response is null
                    ? "no reply (notification)"
                    : response["error"] is JObject err
                        ? $"error {err["code"]?.Value<int>()}: {err["message"]?.Value<string>()}"
                        : "ok";
                log($"[mcp] <- {method} {outcome} in {watch.ElapsedMilliseconds}ms");
            }

            return response;
        }

        // A message with no id is a notification: run it, but never answer.
        try
        {
            return Finish(await HandleMethodAsync(method, request["params"] as JObject, id, isNotification, sessionRef, ctx)
                .ConfigureAwait(false));
        }
        catch (ToolException ex)
        {
            return Finish(isNotification ? null : Json.Error(id, -32000, ex.Message));
        }
        catch (Exception ex)
        {
            log($"jsonrpc {method} failed: {ex.GetType().Name}: {ex.Message}");
            return Finish(isNotification ? null : Json.Error(id, -32603, $"{ex.GetType().Name}: {ex.Message}"));
        }
    }

    /// <summary>One-line summary of an inbound request for the request log.</summary>
    private static string Describe(JObject request, string method)
    {
        var id = request["id"];
        var suffix = id is null || id.Type == JTokenType.Null ? " (notification)" : $" id={id}";

        var p = request["params"] as JObject;
        if (method == "tools/call" && StringField(p, "name") is { } tool)
        {
            if (tool == InvokeToolName && p?["arguments"] is JObject invArgs && StringField(invArgs, "name") is { } target)
                suffix += $" tool={tool}->{target}";
            else
                suffix += $" tool={tool}";
        }

        return method + suffix;
    }

    private async Task<JObject?> HandleMethodAsync(
        string method,
        JObject? p,
        JToken? id,
        bool isNotification,
        SessionRef sessionRef,
        HttpContext ctx)
    {
        var session = sessionRef.Value;
        switch (method)
        {
            case "initialize":
            {
                var requested = p?["protocolVersion"]?.Value<string>();
                var negotiated = Negotiate(requested);

                if (session is null)
                {
                    if (!TryParseExposureQuery(ctx, out var modeOverride, out var toolsetsOverride, out var error))
                        return isNotification ? null : Json.Error(id, -32602, error!);

                    // A session is created lazily here and written back through the
                    // reference so the caller's session survives the dispatch.
                    session = sessionRef.Value = CreateSession();
                    lock (sessionLock)
                    {
                        session.ModeOverride = modeOverride;
                        session.InitialToolsetsOverride = toolsetsOverride is null ? null : new HashSet<string>(toolsetsOverride, StringComparer.Ordinal);
                        session.ActiveToolsetsOverride = toolsetsOverride is null ? null : new HashSet<string>(toolsetsOverride, StringComparer.Ordinal);
                    }
                }

                // Explicit session negotiation (2025-06-18): the client picks a revision
                // and, for the streamable transport, receives it in the response header.
                var clientSupportsLegacySseOnly =
                    string.Equals(requested, "2024-11-05", StringComparison.Ordinal)
                    && ctx.Path.TrimEnd('/') == "/sse";
                if (clientSupportsLegacySseOnly) negotiated = "2024-11-05";

                var initHash = ComputeSessionCatalog(session).Hash;
                session.ProtocolVersion = negotiated;
                session.LastSeen = DateTime.UtcNow;
                lock (sessionLock)
                {
                    session.Initialized = false;
                    session.ListedCatalogHash = initHash;
                    session.LastEmittedCatalogHash = initHash;
                }

                var result = new JObject
                {
                    ["protocolVersion"] = negotiated,
                    ["capabilities"] = new JObject
                    {
                        ["tools"] = new JObject { ["listChanged"] = true },
                    },
                    ["serverInfo"] = new JObject
                    {
                        ["name"] = ServerName,
                        ["version"] = ServerVersion,
                        ["title"] = "DalamudMCP",
                    },
                    ["_meta"] = new JObject { ["dalamud-mcp/localInstanceId"] = LocalInstanceId.ToString("N") },
                    ["instructions"] = GuidanceInstructions + McpInstructions.ServerInstructions,
                };

                if (session.ProtocolVersion == "2024-11-05") result["sessionId"] = session.Id;
                return isNotification ? null : Json.Result(id!, result);
            }

            case "notifications/initialized":
                if (session is not null)
                {
                    var currentHash = ComputeSessionCatalog(session).Hash;
                    lock (sessionLock)
                    {
                        session.Initialized = true;
                        session.LastSeen = DateTime.UtcNow;
                        if (!string.Equals(session.ListedCatalogHash, currentHash, StringComparison.Ordinal))
                        {
                            session.LastEmittedCatalogHash = currentHash;
                            QueueToolsChangedLocked(session);
                        }
                    }
                }
                return null;
            case "notifications/cancelled":
            case "notifications/progress":
            case "notifications/roots/list_changed":
                if (session is not null) session.LastSeen = DateTime.UtcNow;
                return null;

            case "ping":
                return isNotification ? null : Json.Result(id!, new JObject());

            case "tools/list":
            {
                var catalog = ComputeSessionCatalog(session);
                var all = catalog.Tools;
                var start = 0;
                if (p is not null && p.TryGetValue("cursor", out var cursorTok) && cursorTok.Type != JTokenType.Null)
                {
                    if (cursorTok.Type != JTokenType.String ||
                        !int.TryParse(cursorTok.Value<string>(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedCursor) ||
                        parsedCursor < 0)
                    {
                        return isNotification ? null : Json.Error(id, -32602, "Invalid params: cursor must be a non-negative integer string");
                    }
                    start = parsedCursor;
                }

                const int pageSize = 100;
                var page = all.Skip(start).Take(pageSize).ToList();
                var result = new JObject
                {
                    ["tools"] = new JArray(page.Select(t => (JObject)t.DeepClone())),
                };

                var next = start + page.Count;
                if (next < all.Length) result["nextCursor"] = next.ToString();

                if (session is not null && start == 0)
                {
                    lock (sessionLock)
                    {
                        session.ListedCatalogHash = catalog.Hash;
                        session.LastEmittedCatalogHash = catalog.Hash;
                    }
                }

                return isNotification ? null : Json.Result(id!, result);
            }

            case "tools/call":
                return isNotification ? null : Json.Result(id!, await CallToolAsync(p, session).ConfigureAwait(false));

            case "resources/list":
                return isNotification ? null : Json.Result(id!, new JObject { ["resources"] = new JArray() });

            case "resources/templates/list":
                return isNotification ? null : Json.Result(id!, new JObject { ["resourceTemplates"] = new JArray() });

            case "prompts/list":
                return isNotification ? null : Json.Result(id!, new JObject { ["prompts"] = new JArray() });

            case "resources/read":
                return isNotification
                    ? null
                    : Json.Error(id, -32602, "resources/read is not supported: this server exposes tools only");

            case "logging/setLevel":
                return isNotification ? null : Json.Result(id!, new JObject());

            case "completion/complete":
                return isNotification
                    ? null
                    : Json.Result(id!, new JObject { ["completion"] = new JObject { ["values"] = new JArray(), ["total"] = 0, ["hasMore"] = false } });

            default:
                return isNotification ? null : Json.Error(id, -32601, $"Method not found: {method}");
        }
    }

    private static string Negotiate(string? requested)
    {
        if (string.IsNullOrEmpty(requested)) return SupportedProtocolVersions[0];
        return SupportedProtocolVersions.Contains(requested) ? requested : SupportedProtocolVersions[0];
    }

    private static bool IsMetaTool(string name) =>
        name is SearchToolsName or InvokeToolName or ManageToolsetsName;

    private async Task<JObject> CallToolAsync(JObject? p, Session? session)
    {
        var name = StringField(p, "name");
        if (string.IsNullOrEmpty(name))
            return Json.ToolError("Missing required parameter: name");

        if (p?["arguments"] is { Type: not JTokenType.Null } argTok && argTok is not JObject)
            return Json.ToolError("arguments must be an object");

        var args = p?["arguments"] as JObject ?? new JObject();

        try
        {
            return name switch
            {
                SearchToolsName => Json.JsonResult(HandleSearchTools(args, session)),
                InvokeToolName => await HandleInvokeToolAsync(args).ConfigureAwait(false),
                ManageToolsetsName => Json.JsonResult(HandleManageToolsets(args, session)),
                _ => await CallRegisteredToolAsync(name, args).ConfigureAwait(false),
            };
        }
        catch (ToolException ex)
        {
            return Json.ToolError(ex.Message);
        }
        catch (Exception ex)
        {
            log($"tool {name} threw: {ex.GetType().Name}: {ex}");
            return Json.ToolError($"Tool '{name}' failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task<JObject> CallRegisteredToolAsync(string name, JObject args)
    {
        var tool = registry.Find(name);
        if (tool is null)
            return Json.ToolError($"Unknown tool: {name}");

        if (tool.Mutating && !registry.AllowMutating())
        {
            return Json.ToolError(
                $"Tool '{name}' changes game state and is disabled. " +
                "Enable 'Allow mutating tools' in the DalamudMCP plugin settings (or set AllowMutatingTools=true in the plugin config) to permit it.");
        }

        try
        {
            // Every Dalamud/game read must happen on the framework thread; game
            // memory is only stable while the client's own update loop is running.
            // A waiting tool is the exception: it runs off the framework thread and
            // marshals its own game-state reads, so a long wait cannot stall the client.
            var payload = tool.AsyncHandler is { } asyncHandler
                ? await asyncHandler(args).ConfigureAwait(false)
                : await gameThread.InvokeAsync(() => tool.Handler!(args)).ConfigureAwait(false);
            return Json.JsonResult(payload);
        }
        catch (ToolException ex)
        {
            return Json.ToolError(ex.Message);
        }
        catch (TargetInvocationCancelledException ex)
        {
            return Json.ToolError(ex.Message);
        }
        catch (Exception ex)
        {
            log($"tool {name} threw: {ex.GetType().Name}: {ex}");
            return Json.ToolError($"Tool '{name}' failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // --------------------------------------------------- tool exposure & meta

    private sealed record SessionCatalog(string Mode, string[] ActiveToolsets, JObject[] Tools, string Hash);

    private string NormalizeDefaultMode() =>
        ToolExposure.NormalizeMode(DefaultExposureMode()) ?? ToolExposure.Full;

    private string[] NormalizeDefaultToolsets()
    {
        var raw = DefaultToolsets();
        if (raw is null) return Array.Empty<string>();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            if (Toolsets.NormalizeId(item) is { } id && id != Toolsets.Core)
                set.Add(id);
        }
        return set.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private string ComputeDefaultExposureKey() =>
        NormalizeDefaultMode() + "|" + string.Join(",", NormalizeDefaultToolsets());

    private bool TryParseExposureQuery(
        HttpContext ctx,
        out string? modeOverride,
        out HashSet<string>? toolsetsOverride,
        out string? error)
    {
        modeOverride = null;
        toolsetsOverride = null;
        error = null;

        var modeRaw = ctx.QueryParam("mode");
        if (modeRaw is not null)
        {
            if (string.IsNullOrWhiteSpace(modeRaw) || ToolExposure.NormalizeMode(modeRaw) is not { } parsedMode)
            {
                error = $"Invalid mode parameter '{modeRaw}'. Expected one of: compact, toolsets, full";
                return false;
            }
            modeOverride = parsedMode;
        }

        var toolsetsRaw = ctx.QueryParam("toolsets");
        if (toolsetsRaw is not null)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var tokens = toolsetsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var token in tokens)
            {
                var lower = token.ToLowerInvariant();
                if (lower == "none") continue;
                if (lower == "all")
                {
                    foreach (var info in Toolsets.Optional) set.Add(info.Id);
                    continue;
                }
                if (Toolsets.NormalizeId(token) is not { } normalized)
                {
                    var valid = string.Join(", ", Toolsets.All.Select(t => t.Id)) + ", all, none";
                    error = $"Unknown toolset '{token}'. Valid toolsets: {valid}";
                    return false;
                }
                if (normalized != Toolsets.Core) set.Add(normalized);
            }

            toolsetsOverride = set;
            if (modeOverride is null && NormalizeDefaultMode() == ToolExposure.Full)
                modeOverride = ToolExposure.Toolsets;
        }

        return true;
    }

    private (string Mode, HashSet<string> Active) ResolveSessionExposure(Session? session)
    {
        var defaultMode = NormalizeDefaultMode();
        var defaultToolsets = NormalizeDefaultToolsets();
        if (session is null)
            return (defaultMode, new HashSet<string>(defaultToolsets, StringComparer.Ordinal));

        lock (sessionLock)
        {
            var mode = session.ModeOverride ?? defaultMode;
            var active = session.ActiveToolsetsOverride is not null
                ? new HashSet<string>(session.ActiveToolsetsOverride, StringComparer.Ordinal)
                : new HashSet<string>(defaultToolsets, StringComparer.Ordinal);
            return (mode, active);
        }
    }

    private SessionCatalog ComputeSessionCatalog(Session? session)
    {
        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var (mode, active) = ResolveSessionExposure(session);
        return BuildCatalog(snapshot.Tools, allowMutating, mode, active);
    }

    private static SessionCatalog BuildCatalog(McpTool[] visible, bool allowMutating, string mode, HashSet<string> active)
    {
        var list = new List<JObject>(mode == ToolExposure.Full ? visible.Length : 24);
        if (mode == ToolExposure.Full)
        {
            foreach (var tool in visible) list.Add(tool.ToJson());
        }
        else
        {
            foreach (var tool in visible)
            {
                if (tool.Toolset == Toolsets.Core || active.Contains(tool.Toolset))
                    list.Add(tool.ToJson());
            }
            list.Add(BuildSearchToolsDef());
            if (mode == ToolExposure.Compact) list.Add(BuildInvokeToolDef(allowMutating));
            list.Add(BuildManageToolsetsDef());
        }

        var json = new JArray(list).ToString(Newtonsoft.Json.Formatting.None);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        return new SessionCatalog(mode, active.OrderBy(x => x, StringComparer.Ordinal).ToArray(), list.ToArray(), hash);
    }

    private static string GetCatalogItemToolset(JObject item, McpTool[] visible)
    {
        var name = item.Value<string>("name");
        if (name is not null && IsMetaTool(name)) return "meta";
        return visible.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal))?.Toolset ?? Toolsets.Core;
    }

    private static JObject BuildSearchToolsDef() => new()
    {
        ["name"] = SearchToolsName,
        ["title"] = "Search tools",
        ["description"] = "Search all currently permitted tools by keyword, toolset, or exact names. Returns schemas automatically for exact names or <=5 matches.",
        ["inputSchema"] = Json.Schema(
            ("query", "string", "Keywords matched against names, descriptions, toolsets, and parameter names (max 256 chars).", false),
            ("toolset", "string", "Exact toolset id to filter by.", false),
            ("names", "array of string", "Exact tool names to inspect with schemas (1-10).", false),
            ("includeSchema", "boolean", "Include inputSchema (default: true for names or <=5 matches; max 10).", false),
            ("limit", "integer", "Max results, 1-50 (default 15).", false)),
        ["annotations"] = new JObject
        {
            ["readOnlyHint"] = true,
            ["destructiveHint"] = false,
        },
    };

    private static JObject BuildInvokeToolDef(bool allowMutating) => new()
    {
        ["name"] = InvokeToolName,
        ["title"] = "Invoke tool",
        ["description"] = "Invoke any permitted tool by exact name (including tools omitted from compact tools/list). Enforces the same AllowMutatingTools gate.",
        ["inputSchema"] = Json.Schema(
            ("name", "string", "Exact target tool name.", true),
            ("arguments", "object", "Arguments matching the target tool's inputSchema.", false)),
        ["annotations"] = new JObject
        {
            ["readOnlyHint"] = !allowMutating,
            ["destructiveHint"] = allowMutating,
        },
    };

    private static JObject BuildManageToolsetsDef() => new()
    {
        ["name"] = ManageToolsetsName,
        ["title"] = "Manage toolsets",
        ["description"] = "List, enable, disable, or reset optional toolsets for this session. Updates tools/list via notifications/tools/list_changed in compact/toolsets modes.",
        ["inputSchema"] = Json.SchemaWithEnum(
            "action",
            new[] { "list", "enable", "disable", "reset" },
            "Operation.",
            true,
            ("toolsets", "array of string", "Toolset ids for enable/disable (supports \"all\").", false)),
        ["annotations"] = new JObject
        {
            ["readOnlyHint"] = true,
            ["destructiveHint"] = false,
        },
    };

    private JObject HandleSearchTools(JObject args, Session? session)
    {
        string? query = null;
        if (args.TryGetValue("query", out var queryTok) && queryTok.Type != JTokenType.Null)
        {
            if (queryTok.Type != JTokenType.String) throw new ToolException("query must be a string");
            query = queryTok.Value<string>()!.Trim();
            if (query.Length > 256) throw new ToolException("query must be at most 256 characters");
        }

        string? toolsetFilter = null;
        if (args.TryGetValue("toolset", out var tsTok) && tsTok.Type != JTokenType.Null)
        {
            if (tsTok.Type != JTokenType.String) throw new ToolException("toolset must be a string");
            toolsetFilter = Toolsets.NormalizeId(tsTok.Value<string>())
                ?? throw new ToolException($"Unknown toolset '{tsTok.Value<string>()}'. Valid toolsets: {string.Join(", ", Toolsets.All.Select(t => t.Id))}");
        }

        List<string>? namesFilter = null;
        if (args.TryGetValue("names", out var namesTok) && namesTok.Type != JTokenType.Null)
        {
            if (namesTok is not JArray arr || arr.Count is < 1 or > 10)
                throw new ToolException("names must be an array of 1-10 non-empty strings");
            namesFilter = new List<string>(arr.Count);
            foreach (var item in arr)
            {
                if (item.Type != JTokenType.String || string.IsNullOrWhiteSpace(item.Value<string>()))
                    throw new ToolException("names must contain only non-empty strings");
                namesFilter.Add(item.Value<string>()!.Trim());
            }
        }

        bool? includeSchema = null;
        if (args.TryGetValue("includeSchema", out var schemaTok) && schemaTok.Type != JTokenType.Null)
        {
            if (schemaTok.Type != JTokenType.Boolean) throw new ToolException("includeSchema must be a boolean");
            includeSchema = schemaTok.Value<bool>();
        }

        var limit = DefaultSearchLimit;
        if (args.TryGetValue("limit", out var limitTok) && limitTok.Type != JTokenType.Null)
        {
            if (limitTok.Type != JTokenType.Integer) throw new ToolException("limit must be an integer");
            limit = limitTok.Value<int>();
            if (limit is < 1 or > MaxSearchLimit) throw new ToolException($"limit must be between 1 and {MaxSearchLimit}");
        }

        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var (mode, active) = ResolveSessionExposure(session);

        IEnumerable<McpTool> candidates = snapshot.Tools;
        if (toolsetFilter is not null)
            candidates = candidates.Where(t => t.Toolset == toolsetFilter);

        if (namesFilter is not null)
        {
            var namesSet = new HashSet<string>(namesFilter, StringComparer.Ordinal);
            candidates = candidates.Where(t => namesSet.Contains(t.Name));
        }

        var queryLower = query?.ToLowerInvariant() ?? string.Empty;
        var tokens = string.IsNullOrEmpty(queryLower)
            ? Array.Empty<string>()
            : queryLower.Split(new[] { ' ', '\t', '\r', '\n', '_', '-' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        List<McpTool> ordered;
        if (tokens.Length > 0)
        {
            var scored = new List<(McpTool Tool, int Score)>();
            foreach (var tool in candidates)
            {
                var score = ScoreTool(tool, queryLower, tokens);
                if (score > 0) scored.Add((tool, score));
            }
            ordered = scored
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Tool.Name, StringComparer.Ordinal)
                .Select(x => x.Tool)
                .ToList();
        }
        else if (namesFilter is not null)
        {
            var order = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < namesFilter.Count; i++) order.TryAdd(namesFilter[i], i);
            ordered = candidates
                .OrderBy(t => order.GetValueOrDefault(t.Name, int.MaxValue))
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ToList();
        }
        else
        {
            ordered = candidates
                .OrderBy(t => t.Toolset, StringComparer.Ordinal)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ToList();
        }

        var matched = ordered.Count;
        var page = ordered.Take(limit).ToList();
        var wantSchema = includeSchema ?? (namesFilter is not null || matched <= 5);
        var schemasIncluded = 0;

        var toolEntries = new JArray();
        foreach (var tool in page)
        {
            var entry = new JObject
            {
                ["name"] = tool.Name,
                ["title"] = tool.Title,
                ["description"] = tool.Description,
                ["toolset"] = tool.Toolset,
                ["mutating"] = tool.Mutating,
            };
            if (wantSchema && schemasIncluded < MaxSearchSchemas)
            {
                entry["inputSchema"] = tool.InputSchema.DeepClone();
                schemasIncluded++;
            }
            toolEntries.Add(entry);
        }

        var result = new JObject
        {
            ["mode"] = mode,
            ["mutatingToolsEnabled"] = allowMutating,
            ["activeToolsets"] = new JArray(active.OrderBy(x => x, StringComparer.Ordinal)),
            ["totalAvailable"] = snapshot.Tools.Length,
            ["matched"] = matched,
            ["schemasIncluded"] = schemasIncluded,
            ["tools"] = toolEntries,
        };

        if (tokens.Length == 0 && toolsetFilter is null && namesFilter is null)
            result["toolsets"] = BuildToolsetDirectory(snapshot.Tools, active, mode);

        return result;
    }

    private static int ScoreTool(McpTool tool, string queryLower, string[] tokens)
    {
        var name = tool.Name.ToLowerInvariant();
        var title = tool.Title.ToLowerInvariant();
        var desc = tool.Description.ToLowerInvariant();
        var toolset = tool.Toolset.ToLowerInvariant();
        var paramNames = tool.InputSchema["properties"] is JObject props
            ? string.Join(' ', props.Properties().Select(p => p.Name.ToLowerInvariant()))
            : string.Empty;

        var score = 0;
        foreach (var token in tokens)
        {
            var tokenScore = 0;
            if (name == token) tokenScore += 80;
            else if (name.Contains(token, StringComparison.Ordinal)) tokenScore += 40;
            if (toolset == token) tokenScore += 35;
            else if (toolset.Contains(token, StringComparison.Ordinal)) tokenScore += 25;
            if (title.Contains(token, StringComparison.Ordinal)) tokenScore += 20;
            if (paramNames.Contains(token, StringComparison.Ordinal)) tokenScore += 15;
            if (desc.Contains(token, StringComparison.Ordinal)) tokenScore += 10;
            if (tokenScore == 0) return 0;
            score += tokenScore;
        }

        if (name == queryLower) score += 1000;
        else if (name.StartsWith(queryLower, StringComparison.Ordinal)) score += 400;
        else if (name.Contains(queryLower, StringComparison.Ordinal)) score += 200;
        if (toolset == queryLower) score += 150;

        return score;
    }

    private async Task<JObject> HandleInvokeToolAsync(JObject args)
    {
        var name = StringField(args, "name");
        if (string.IsNullOrEmpty(name))
            return Json.ToolError("Missing required parameter: name");

        if (IsMetaTool(name))
            return Json.ToolError($"Meta-tool '{name}' cannot be invoked via {InvokeToolName}");

        if (args.TryGetValue("arguments", out var argTok) && argTok.Type != JTokenType.Null && argTok is not JObject)
            return Json.ToolError("arguments must be an object");

        var targetArgs = args["arguments"] as JObject ?? new JObject();
        return await CallRegisteredToolAsync(name, targetArgs).ConfigureAwait(false);
    }

    private JObject HandleManageToolsets(JObject args, Session? session)
    {
        var action = StringField(args, "action")?.Trim().ToLowerInvariant();
        if (action is not ("list" or "enable" or "disable" or "reset"))
            throw new ToolException("action must be one of: list, enable, disable, reset");

        var snapshot = registry.VisibleSnapshot();
        var allowMutating = registry.AllowMutating();
        var defaultMode = NormalizeDefaultMode();
        var defaultToolsets = NormalizeDefaultToolsets();

        if (action == "list")
        {
            var (mode, active) = ResolveSessionExposure(session);
            var catalog = BuildCatalog(snapshot.Tools, allowMutating, mode, active);
            return new JObject
            {
                ["mode"] = mode,
                ["activeToolsets"] = new JArray(catalog.ActiveToolsets),
                ["exposedTools"] = catalog.Tools.Length,
                ["toolsets"] = BuildToolsetDirectory(snapshot.Tools, active, mode),
            };
        }

        if (session is null)
            throw new ToolException("manage_toolsets requires an active MCP session");

        var requestedIds = ParseRequestedToolsets(args, action);

        SessionCatalog before;
        SessionCatalog after;
        HashSet<string> afterActive;
        lock (sessionLock)
        {
            var mode = session.ModeOverride ?? defaultMode;
            if (mode == ToolExposure.Full)
                throw new ToolException("manage_toolsets enable/disable/reset requires compact or toolsets mode");

            var beforeActive = session.ActiveToolsetsOverride is not null
                ? new HashSet<string>(session.ActiveToolsetsOverride, StringComparer.Ordinal)
                : new HashSet<string>(defaultToolsets, StringComparer.Ordinal);
            before = BuildCatalog(snapshot.Tools, allowMutating, mode, beforeActive);

            if (action == "reset")
            {
                session.ActiveToolsetsOverride = session.InitialToolsetsOverride is not null
                    ? new HashSet<string>(session.InitialToolsetsOverride, StringComparer.Ordinal)
                    : null;
            }
            else
            {
                session.ActiveToolsetsOverride ??= new HashSet<string>(defaultToolsets, StringComparer.Ordinal);
                if (action == "enable")
                {
                    foreach (var id in requestedIds)
                        if (id != Toolsets.Core) session.ActiveToolsetsOverride.Add(id);
                }
                else
                {
                    foreach (var id in requestedIds)
                        session.ActiveToolsetsOverride.Remove(id);
                }
            }

            afterActive = session.ActiveToolsetsOverride is not null
                ? new HashSet<string>(session.ActiveToolsetsOverride, StringComparer.Ordinal)
                : new HashSet<string>(defaultToolsets, StringComparer.Ordinal);
            after = BuildCatalog(snapshot.Tools, allowMutating, mode, afterActive);

            if (!string.Equals(before.Hash, after.Hash, StringComparison.Ordinal) &&
                notificationsEnabled && session.Initialized)
            {
                session.LastEmittedCatalogHash = after.Hash;
                QueueToolsChangedLocked(session);
            }
        }

        var beforeNames = before.Tools.Select(t => t.Value<string>("name")!).ToHashSet(StringComparer.Ordinal);
        var afterNames = after.Tools.Select(t => t.Value<string>("name")!).ToHashSet(StringComparer.Ordinal);
        var added = afterNames.Except(beforeNames, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var removed = beforeNames.Except(afterNames, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        return new JObject
        {
            ["mode"] = after.Mode,
            ["activeToolsets"] = new JArray(after.ActiveToolsets),
            ["exposedTools"] = after.Tools.Length,
            ["changed"] = !string.Equals(before.Hash, after.Hash, StringComparison.Ordinal),
            ["added"] = new JArray(added),
            ["removed"] = new JArray(removed),
            ["toolsets"] = BuildToolsetDirectory(snapshot.Tools, afterActive, after.Mode),
        };
    }

    private static List<string> ParseRequestedToolsets(JObject args, string action)
    {
        if (action == "reset") return new List<string>();
        if (args["toolsets"] is not JArray arr || arr.Count == 0)
            throw new ToolException($"toolsets must be a non-empty array of toolset ids for '{action}'");

        var result = new List<string>();
        foreach (var item in arr)
        {
            if (item.Type != JTokenType.String || string.IsNullOrWhiteSpace(item.Value<string>()))
                throw new ToolException("toolsets must contain only non-empty strings");
            var raw = item.Value<string>()!.Trim();
            if (string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var info in Toolsets.Optional) result.Add(info.Id);
                continue;
            }
            var normalized = Toolsets.NormalizeId(raw)
                ?? throw new ToolException($"Unknown toolset '{raw}'. Valid toolsets: {string.Join(", ", Toolsets.All.Select(t => t.Id))}, all");
            if (action == "disable" && normalized == Toolsets.Core)
                throw new ToolException("the core toolset cannot be disabled");
            result.Add(normalized);
        }
        return result;
    }

    private static JArray BuildToolsetDirectory(McpTool[] visible, HashSet<string> active, string mode)
    {
        var counts = visible.GroupBy(t => t.Toolset, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var arr = new JArray();
        foreach (var info in Toolsets.All)
        {
            var enabled = mode == ToolExposure.Full || info.Id == Toolsets.Core || active.Contains(info.Id);
            arr.Add(new JObject
            {
                ["id"] = info.Id,
                ["description"] = info.Description,
                ["availableTools"] = counts.GetValueOrDefault(info.Id, 0),
                ["enabled"] = enabled,
            });
        }
        return arr;
    }

    // ------------------------------------------------------------- sessions

    private int SessionCount()
    {
        lock (sessionLock) return sessions.Count;
    }

    /// <summary>Live MCP session count, exposed so the plugin settings window can display it.</summary>
    public int ActiveSessions => SessionCount();

    private Session CreateSession()
    {
        var session = new Session { Id = Guid.NewGuid().ToString("N") };
        lock (sessionLock)
        {
            PruneSessionsLocked();
            sessions[session.Id] = session;
        }

        return session;
    }

    private Session? GetSession(string id)
    {
        lock (sessionLock)
        {
            if (!sessions.TryGetValue(id, out var s)) return null;
            s.LastSeen = DateTime.UtcNow;
            return s;
        }
    }

    private void DropSession(string id)
    {
        Session? removed;
        lock (sessionLock)
        {
            if (!sessions.Remove(id, out removed)) return;
        }

        removed.CancelSse();
        removed.Stream.Writer.TryComplete();
    }

    private void PruneSessionsLocked()
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromHours(2);
        foreach (var id in sessions.Where(kv => kv.Value.LastSeen < cutoff).Select(kv => kv.Key).ToList())
        {
            if (sessions.Remove(id, out var dead))
            {
                dead.CancelSse();
                dead.Stream.Writer.TryComplete();
            }
        }
        while (sessions.Count >= MaxSessions)
        {
            var oldest = sessions.OrderBy(kv => kv.Value.LastSeen).First().Key;
            if (sessions.Remove(oldest, out var dead))
            {
                dead.CancelSse();
                dead.Stream.Writer.TryComplete();
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Stop();
        try { cts.Cancel(); } catch { /* already disposed */ }
        lock (sessionLock)
        {
            foreach (var s in sessions.Values)
            {
                s.CancelSse();
                s.Stream.Writer.TryComplete();
            }

            sessions.Clear();
        }

        http.Dispose();
        var drain = http.DrainTask;
        if (drain.IsCompleted)
        {
            try { cts.Dispose(); } catch (ObjectDisposedException) { }
        }
        else
        {
            _ = drain.ContinueWith(
                static (_, state) =>
                {
                    try { ((CancellationTokenSource)state!).Dispose(); } catch (ObjectDisposedException) { }
                },
                cts,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}

/// <summary>Raised when the framework thread never became available for a call.</summary>
public sealed class TargetInvocationCancelledException : Exception
{
    public TargetInvocationCancelledException(string message) : base(message) { }
}
