using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Mcp;

internal static class LocalCooperation
{
    private const int DiscoveryLimit = 16;

    public static void Register(ToolRegistry registry, Func<string> token, CancellationToken lifetime, string? directory = null)
    {
        var active = 0;
        registry.AddAsync("list_local_clients", "Discover local game clients",
            "Read the running DalamudMCP instances registered by this Windows user. Verify each loopback listener and read its current character, position and zone. Use its listener instanceId together with the exact character contentId for a cooperative workflow. " +
            "An instance changes identity when its listener restarts. Clients with a different bearer token are reported as unavailable.",
            Json.Schema(("offset", "integer", "Next offset from the previous page (default 0)", false),
                ("limit", "integer", "Maximum listeners to verify on this page, 1 to 16 (default 16)", false)),
            async args => await Discover(args, token(), lifetime, directory).ConfigureAwait(false));

        var schema = Json.SchemaWithEnum("mode", ["prefer_flight", "flight", "walk"],
            "Movement mode (default prefer_flight)", false,
            ("targets", "array", "One to eight explicit local participants and world positions. Discover these with list_local_clients", true),
            ("expectedTerritoryId", "integer", "Exact current territory row ID shared by all participants", true),
            ("expectedWorldId", "integer", "Exact current world row ID shared by all participants", true),
            ("expectedInstance", "integer", "Exact current territory instance shared by all participants, including zero", true),
            ("arrivalRadius", "number", "3D tolerance in yalms, 0.5 to 15 (default 3)", false),
            ("timeoutMs", "integer", "Movement deadline per client, 1000 to 45000 ms (default 30000)", false),
            ("dryRun", "boolean", "Default true. Automatically move only when explicitly false", false));
        var targetSchema = Json.Schema(("instanceId", "string", "Observed listener instance ID", true),
            ("contentId", "string", "Exact decimal content ID of the character observed on that listener", true),
            ("position", "object", "Observed world destination for this character", true));
        targetSchema["properties"]!["position"] = Json.Schema(("x", "number", "World X", true),
            ("y", "number", "World Y (height)", true), ("z", "number", "World Z", true));
        schema["properties"]!["targets"]!["items"] = targetSchema;
        schema["properties"]!["targets"]!["minItems"] = 1;
        schema["properties"]!["targets"]!["maxItems"] = 8;
        registry.AddAsync("move_local_clients_and_wait", "Move local clients and verify every arrival",
            "Preflight every explicitly selected character and destination before starting any movement. " +
            "Multiple participants must be in the same local party, world and territory instance. " +
            "Runs controlled Navex or vnavmesh travel in parallel through each client's move_and_wait workflow. " +
            "Every participant must allow mutating tools. Defaults to dry-run. Review per-client results and do not replay an ambiguous submission.",
            schema, async args =>
            {
                if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
                    throw new ToolException("another local cooperative movement workflow is active");
                try { return await Move(args, registry.AllowMutating, token(), lifetime, directory).ConfigureAwait(false); }
                finally { Volatile.Write(ref active, 0); }
            }, mutating: true);
    }

    private static async Task<JObject> Discover(JObject args, string token, CancellationToken lifetime, string? directory)
    {
        var offset = args["offset"] is null ? 0 : (int)ReadUInt(args, "offset", 0, int.MaxValue - DiscoveryLimit);
        var limit = args["limit"] is null ? DiscoveryLimit : (int)ReadUInt(args, "limit", 1, DiscoveryLimit);
        var addresses = LocalClientRegistration.Read(directory).OrderBy(a => a.ProcessId).ThenBy(a => a.InstanceId)
            .Skip(offset).Take(limit + 1).ToArray();
        var clients = await Task.WhenAll(addresses.Take(limit).Select(a => DiscoverOne(a, token, lifetime))).ConfigureAwait(false);
        return new JObject
        {
            ["clients"] = new JArray(clients),
            ["nextOffset"] = addresses.Length > limit ? offset + limit : null,
        };
    }

    private static async Task<JObject> DiscoverOne(LocalClientAddress address, string token, CancellationToken lifetime)
    {
        var report = AddressReport(address);
        await using var peer = new LocalMcpPeer(address);
        using var timeout = Deadline(lifetime, 6000);
        try
        {
            await peer.Connect(token, timeout.Token).ConfigureAwait(false);
            var (state, player) = await ReadClient(address, peer, timeout.Token).ConfigureAwait(false);
            report["status"] = !state.Value<bool>("loggedIn") ? "logged_out" :
                player.Value<bool?>("playerLoaded") == true && player.Value<string>("contentId") is not (null or "0") ? "ready" : "loading";
            report["territoryId"] = state["territoryType"]?.DeepClone();
            report["territoryName"] = state["territoryName"]?.DeepClone();
            report["instance"] = state["instance"]?.DeepClone();
            report["characterName"] = player["characterName"]?.DeepClone();
            report["contentId"] = player["contentId"]?.DeepClone();
            report["worldId"] = player["currentWorldId"]?.DeepClone();
            report["world"] = player["currentWorld"]?.DeepClone();
            report["position"] = player["position"]?.DeepClone();
        }
        catch (Exception ex) when (IsPeerFailure(ex))
        {
            report["status"] = "unavailable";
            report["reason"] = FailureReason(ex);
        }
        return report;
    }

    private static async Task<JObject> Move(JObject args, Func<bool> allowMutating, string token,
        CancellationToken lifetime, string? directory)
    {
        var partyTerritory = ReadUInt(args, "expectedTerritoryId", 1, int.MaxValue);
        var partyWorld = ReadUInt(args, "expectedWorldId", 1);
        var partyInstance = ReadUInt(args, "expectedInstance", 0);
        var timeout = args["timeoutMs"] is null ? 30000 : (int)ReadUInt(args, "timeoutMs", 1000, 45000);
        if (args["dryRun"] is { Type: not JTokenType.Boolean }) throw new ToolException("dryRun must be a boolean");
        var dryRun = args.Value<bool?>("dryRun") ?? true;
        var addresses = LocalClientRegistration.Read(directory).ToDictionary(a => a.InstanceId);
        var targets = ReadTargets(args, addresses);
        try
        {
            var preflight = await Task.WhenAll(targets.Select(target => Preflight(target, targets, token, args,
                partyTerritory, partyWorld, partyInstance, timeout, lifetime))).ConfigureAwait(false);
            if (!preflight.All(ready => ready)) return TravelReport("preflight_failed", targets);
            if (dryRun) return TravelReport("dry_run", targets);
            if (lifetime.IsCancellationRequested || !allowMutating()) return TravelReport("cancelled_before_dispatch", targets);

            await Task.WhenAll(targets.Select(target => Travel(target, timeout, lifetime))).ConfigureAwait(false);
            if (targets.All(t => t.Report.Value<string>("status") == "arrived"))
                await Task.WhenAll(targets.Select(target => ConfirmArrival(target, lifetime))).ConfigureAwait(false);
            return TravelReport(targets.All(t => t.Report.Value<string>("status") == "arrived") ? "arrived" : "incomplete", targets);
        }
        finally { await Task.WhenAll(targets.Select(t => t.Peer.DisposeAsync().AsTask())).ConfigureAwait(false); }
    }

    private static async Task<bool> Preflight(Target target, Target[] targets, string token, JObject args,
        uint territory, uint world, uint instance, int timeoutMs, CancellationToken lifetime)
    {
        using var deadline = Deadline(lifetime, 10000);
        var ct = deadline.Token;
        try
        {
            await target.Peer.Connect(token, ct).ConfigureAwait(false);
            var (state, player) = await ReadClient(target.Address, target.Peer, ct).ConfigureAwait(false);
            if (state.Value<bool?>("loggedIn") != true || player.Value<bool?>("playerLoaded") != true ||
                player.Value<string>("contentId") != target.ContentId)
                throw new ToolException("the selected character is not loaded on this listener");
            if (state.Value<uint?>("territoryType") != territory || state.Value<uint?>("instance") != instance ||
                player.Value<uint?>("currentWorldId") != world)
                throw new ToolException("the selected character is outside the expected world, territory or instance");

            var otherIds = targets.Where(other => other != target).Select(other => other.ContentId).ToArray();
            if (otherIds.Length > 0)
            {
                var party = await target.Peer.Call("get_party", new JObject { ["scope"] = "local" }, ct).ConfigureAwait(false);
                var members = (party["members"] as JArray)?.OfType<JObject>().Select(m => m.Value<string>("contentId"))
                    .ToHashSet(StringComparer.Ordinal);
                if (party.Value<bool?>("available") != true || party.Value<bool?>("complete") != true || members is null ||
                    otherIds.Any(id => !members.Contains(id)))
                    throw new ToolException("the complete local party roster does not contain all other participants");
                target.TravelArgs["expectedPartyContentIds"] = new JArray(otherIds);
            }

            target.TravelArgs["expectedContentId"] = target.ContentId;
            target.TravelArgs["expectedWorldId"] = world;
            target.TravelArgs["expectedTerritoryId"] = territory;
            target.TravelArgs["expectedInstance"] = instance;
            target.TravelArgs["timeoutMs"] = timeoutMs;
            foreach (var key in new[] { "mode", "arrivalRadius" })
                if (args[key] is { } value) target.TravelArgs[key] = value.DeepClone();
            target.TravelArgs["dryRun"] = true;
            var preview = await target.Peer.Call("move_and_wait", target.TravelArgs, ct).ConfigureAwait(false);
            target.Report["preflight"] = preview;
            if (preview.Value<string>("status") != "dry_run")
                throw new ToolException(preview.Value<string>("reason") ?? "the movement preflight was refused");
            target.Report["status"] = "ready";
            return true;
        }
        catch (Exception ex) when (IsPeerFailure(ex))
        {
            target.Report["status"] = "preflight_failed";
            target.Report["reason"] = FailureReason(ex);
            return false;
        }
    }

    private static async Task Travel(Target target, int timeout, CancellationToken lifetime)
    {
        using var deadline = Deadline(lifetime, timeout + 3000);
        target.TravelArgs["dryRun"] = false;
        try
        {
            var result = await target.Peer.Call("move_and_wait", target.TravelArgs, deadline.Token).ConfigureAwait(false);
            target.Report["movement"] = result;
            target.Report["status"] = result.Value<string>("status") == "arrived" &&
                result.Value<bool?>("outcomeVerified") == true ? "arrived" : "not_verified";
        }
        catch (Exception ex) when (IsPeerFailure(ex))
        {
            target.Report["status"] = "not_verified";
            target.Report["reason"] = FailureReason(ex);
        }
    }

    private static async Task ConfirmArrival(Target target, CancellationToken lifetime)
    {
        using var deadline = Deadline(lifetime, 6000);
        target.TravelArgs["dryRun"] = true;
        target.Report["status"] = "not_verified";
        try
        {
            var result = await target.Peer.Call("move_and_wait", target.TravelArgs, deadline.Token).ConfigureAwait(false);
            target.Report["finalCheck"] = result;
            if (result.Value<string>("status") == "dry_run" && result.Value<bool?>("inRange") == true)
                target.Report["status"] = "arrived";
        }
        catch (Exception ex) when (IsPeerFailure(ex)) { target.Report["reason"] = FailureReason(ex); }
    }

    private static async Task<(JObject State, JObject Player)> ReadClient(LocalClientAddress address, LocalMcpPeer peer, CancellationToken ct)
    {
        var state = await peer.Call("get_client_state", new JObject(), ct).ConfigureAwait(false);
        if (state.Value<int?>("processId") != address.ProcessId)
            throw new ToolException("the listener did not verify its registered game process identity");
        var player = await peer.Call("get_local_player", new JObject(), ct).ConfigureAwait(false);
        return (state, player);
    }

    private static Target[] ReadTargets(JObject args, Dictionary<Guid, LocalClientAddress> addresses)
    {
        if (args["targets"] is not JArray { Count: >= 1 and <= 8 } list)
            throw new ToolException("targets must contain one to eight participants");
        var seenProcesses = new HashSet<int>();
        var seenCharacters = new HashSet<ulong>();
        return list.Select(item =>
        {
            if (item is not JObject entry || entry["instanceId"]?.Type != JTokenType.String ||
                !Guid.TryParseExact(entry.Value<string>("instanceId"), "N", out var id) || !addresses.TryGetValue(id, out var address))
                throw new ToolException("a selected listener is no longer registered; use list_local_clients again");
            if (entry["contentId"]?.Type != JTokenType.String ||
                !ulong.TryParse(entry.Value<string>("contentId"), NumberStyles.None, CultureInfo.InvariantCulture, out var character) || character == 0)
                throw new ToolException("each target requires an exact nonzero decimal contentId string");
            if (!seenProcesses.Add(address.ProcessId) || !seenCharacters.Add(character))
                throw new ToolException("every participant must use a distinct game process and character");
            if (entry["position"] is not JObject position) throw new ToolException("each target requires a world position");
            return new Target(address, character.ToString(CultureInfo.InvariantCulture), position);
        }).ToArray();
    }

    private static uint ReadUInt(JObject args, string key, uint min, uint max = uint.MaxValue)
    {
        if (args[key] is { Type: JTokenType.Integer } value && uint.TryParse(value.ToString(), out var result) && result >= min && result <= max)
            return result;
        throw new ToolException($"{key} must be an integer from {min} to {max}");
    }

    private static bool IsPeerFailure(Exception ex) => ex is ToolException or HttpRequestException or OperationCanceledException or
        IOException or JsonException or InvalidOperationException or ArgumentException or OverflowException;

    private static string FailureReason(Exception ex) => ex switch
    {
        ToolException => ex.Message,
        OperationCanceledException => "timed out or cancelled while waiting for the client",
        HttpRequestException http when http.StatusCode is { } status => $"peer returned HTTP {(int)status}",
        _ => "peer connection or response could not be verified",
    };

    private static CancellationTokenSource Deadline(CancellationToken lifetime, int timeoutMs)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        source.CancelAfter(timeoutMs);
        return source;
    }

    private static JObject AddressReport(LocalClientAddress address) => new()
    {
        ["instanceId"] = address.InstanceId.ToString("N"), ["processId"] = address.ProcessId, ["port"] = address.Port,
        ["endpoint"] = new Uri(address.Origin, "mcp").ToString(),
    };

    private static JObject TravelReport(string status, Target[] targets) => new()
    {
        ["status"] = status, ["outcomeVerified"] = status == "arrived", ["participants"] = new JArray(targets.Select(t => t.Report)),
    };

    private sealed class Target(LocalClientAddress address, string contentId, JObject position)
    {
        public LocalClientAddress Address { get; } = address;
        public string ContentId { get; } = contentId;
        public LocalMcpPeer Peer { get; } = new(address);
        public JObject TravelArgs { get; } = new() { ["position"] = position.DeepClone() };
        public JObject Report { get; } = new(AddressReport(address)) { ["contentId"] = contentId };
    }
}
