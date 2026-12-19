using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Mcp;

/// <summary>A short-lived MCP session pinned to one advertised loopback listener.</summary>
internal sealed class LocalMcpPeer(LocalClientAddress address) : IAsyncDisposable
{
    private const string Protocol = "2025-06-18";
    private static readonly object HttpLock = new();
    private static HttpClient? sharedHttp;

    private static HttpClient Http
    {
        get
        {
            lock (HttpLock)
            {
                return sharedHttp ??= new HttpClient(new SocketsHttpHandler
                {
                    UseProxy = false,
                    AllowAutoRedirect = false,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                })
                {
                    MaxResponseContentBufferSize = 2 * 1024 * 1024,
                };
            }
        }
    }

    internal static void ResetSharedHttp()
    {
        HttpClient? previous;
        lock (HttpLock)
        {
            previous = sharedHttp;
            sharedHttp = null;
        }
        try { previous?.Dispose(); } catch { }
    }

    private readonly Uri endpoint = new(address.Origin, "mcp");
    private string? token;
    private string? session;
    private int nextId;

    private static bool MatchesCurrentExecutable(int processId)
    {
        try
        {
            using var current = System.Diagnostics.Process.GetCurrentProcess();
            using var peer = System.Diagnostics.Process.GetProcessById(processId);
            var currentPath = current.MainModule?.FileName;
            var peerPath = peer.MainModule?.FileName;
            return !string.IsNullOrEmpty(currentPath) &&
                   !string.IsNullOrEmpty(peerPath) &&
                   string.Equals(currentPath, peerPath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public async Task Connect(string localToken, CancellationToken ct)
    {
        using var root = await Http.GetAsync(address.Origin, ct).ConfigureAwait(false);
        root.EnsureSuccessStatusCode();
        var info = await ReadObject(root, ct).ConfigureAwait(false);
        var identity = address.InstanceId.ToString("N");
        if (info.Value<string>("server") != McpServer.ServerName || info.Value<string>("localInstanceId") != identity)
            throw new ToolException("the advertised port no longer belongs to this DalamudMCP listener");
        if (info.Value<bool?>("authRequired") == true && !string.IsNullOrEmpty(localToken))
        {
            if (!MatchesCurrentExecutable(address.ProcessId))
                throw new ToolException("refusing to send bearer token to a process with a different executable path");
            token = localToken;
        }

        var connected = await Rpc("initialize", new JObject
        {
            ["protocolVersion"] = Protocol,
            ["capabilities"] = new JObject(),
            ["clientInfo"] = new JObject { ["name"] = "DalamudMCP local cooperation", ["version"] = "1.0" },
        }, ct).ConfigureAwait(false);
        if (connected?.Value<string>("protocolVersion") != Protocol || session is null ||
            connected["_meta"]?.Value<string>("dalamud-mcp/localInstanceId") != identity)
            throw new ToolException("the MCP handshake did not verify the advertised listener");
        await Rpc("notifications/initialized", new JObject(), ct, notification: true).ConfigureAwait(false);
    }

    public async Task<JObject> Call(string name, JObject args, CancellationToken ct)
    {
        var reply = await Rpc("tools/call", new JObject { ["name"] = name, ["arguments"] = args }, ct)
            .ConfigureAwait(false);
        var body = (reply?["content"] as JArray)?.FirstOrDefault()?.Value<string>("text");
        if (reply?.Value<bool?>("isError") == true) throw new ToolException(body ?? "the peer refused the request");
        if (body is null) throw new ToolException("the peer returned no game result");
        return JObject.Parse(body);
    }

    private async Task<JObject?> Rpc(string method, JObject args, CancellationToken ct, bool notification = false)
    {
        using var request = Request(HttpMethod.Post);
        var calls = new JObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = args };
        var id = ++nextId;
        if (!notification) calls["id"] = id;
        request.Content = new StringContent(calls.ToString(Formatting.None), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ToolException("peer authentication failed; local clients must use the same configured bearer token");
        response.EnsureSuccessStatusCode();
        if (session is null && response.Headers.TryGetValues("Mcp-Session-Id", out var sessions)) session = sessions.Single();
        if (notification) return null;
        var actual = await ReadObject(response, ct).ConfigureAwait(false);
        if (actual.Value<int?>("id") != id || actual["result"] is not JObject result)
            throw new ToolException("the peer returned an invalid MCP response");
        return result;
    }

    private HttpRequestMessage Request(HttpMethod method)
    {
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (session is null) return request;
        request.Headers.Add("Mcp-Session-Id", session);
        request.Headers.Add("Mcp-Protocol-Version", Protocol);
        return request;
    }

    private static async Task<JObject> ReadObject(HttpResponseMessage response, CancellationToken ct) =>
        JObject.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

    public async ValueTask DisposeAsync()
    {
        if (session is null) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        using var request = Request(HttpMethod.Delete);
        session = null;
        try { using var response = await Http.SendAsync(request, deadline.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
    }
}
