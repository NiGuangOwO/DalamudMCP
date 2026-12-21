using System;
using System.Linq;
using Dalamud.Plugin.Services;
using DalamudMCP.Mcp;
using DalamudMCP.Network;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

internal sealed class NetworkPacketTools : IDisposable
{
    private readonly GameServices svc;
    private readonly PacketHookSource source;
    private readonly OpcodeCatalog opcodeCatalog;
    private readonly PacketSchemaUpdates schemaUpdates;
    private readonly NetworkStartupUpdates startupUpdates;
    private PacketCapture? capture;
    private bool disposed;
    internal const string Coverage = "Zone IPC only (not TCP/PCAP/lobby/chat). Send is an attempted call, not server receipt; opcode labels and schemas are reference claims.";

    internal NetworkPacketTools(ToolRegistry registry, GameServices services)
    {
        svc = services;
        source = new PacketHookSource(svc);
        opcodeCatalog = OpcodeCatalog.Create(svc.PluginInterface?.GetPluginConfigDirectory(), () => !disposed && svc.Config.AllowMutatingTools);
        schemaUpdates = new PacketSchemaUpdates(PacketSchemas.Bundled.Value.Summary());
        startupUpdates = new NetworkStartupUpdates(() => schemaUpdates.CheckAsync(new JObject { ["force"] = true }),
            () => opcodeCatalog.CheckAtStartupAsync(), (name, message) => svc.Log.Information("[network updates] {Source}: {Summary}", name, message));
        registry.AddAsync("network_packet_schema_check_updates", "Check upstream packet schema updates",
            "Read-only check of fixed upstream elpis npm metadata, GitHub structure directory, and opcode-worker catalog without applying updates. Null fields mean unknown.",
            Json.Schema(("force", "boolean", "Bypass the in-memory result cache, default false; concurrent checks are refused", false)),
            args => schemaUpdates.CheckAsync(args));
        registry.Add("network_opcode_lookup", "Look up zone opcode names",
            "Look up FFXIVOpcodes zone labels by region, direction, and opcode or name substring. No cross-region fallback; unknown numeric queries stay explicit.",
            Json.Schema(("region", "string", "Exact dataset region, default CN; current source includes Global, CN, KR, TW", false),
                ("direction", "string", "send, receive or both (default both)", false),
                ("opcodes", "array of integer", "Optional 0-65535 opcode allowlist, at most 64; explicit unknowns are returned", false),
                ("contains", "string", "Optional literal name substring, 1-128 characters, case-insensitive", false),
                ("cursor", "integer", "Offset 0-8192, default 0", false),
                ("count", "integer", "1-100, default 30", false)),
            args => opcodeCatalog.Snapshot().ForRegion(PacketAnalysis.Text(args, "region", "CN")).Lookup(args));
        registry.AddAsync("network_opcode_refresh", "Refresh the fixed opcode dataset",
            "Fetch and atomically replace the cached FFXIVOpcodes JSON from jsDelivr (existing captures keep their pinned mapping).",
            Json.Schema(), _ => opcodeCatalog.RefreshAsync(), mutating: true);
        registry.Add("network_capture_start", "Start a bounded network capture",
            "Install zone IPC hooks after ABI validation (requires login); auto-stops on deadline, limit, logout, or unload. Pins the world's region opcode table. " + Coverage,
            Json.Schema(("direction", "string", "send, receive or both (default both)", false),
                ("opcodes", "array of integer", "Optional numeric opcode allowlist, 0-65535, at most 64; omitted/empty means all", false),
                ("durationSeconds", "integer", "1-120, default 10", false),
                ("maxPackets", "integer", "1-4096, default 1000; capture stops when full", false),
                ("maxBytesPerPacket", "integer", "32-4096, default 512; larger packets are explicitly truncated", false)), Start, mutating: true);
        registry.Add("network_capture_stop", "Stop network observation",
            "Stop this capture session and remove its hooks while retaining captured packets.",
            SessionSchema(), args => { RequireMutation(); var current = Current(args); Stop("requested"); return Status(); }, mutating: true);
        registry.Add("network_capture_status", "Network capture status",
            "Return hook availability, active/last session, loss counters, opcode catalog, schema summary, and per-load startup update status. " + Coverage,
            Json.Schema(), _ => Status());
        registry.Add("network_packet_schema", "Inspect bundled packet schemas",
            "List bundled elpis packet schemas or page a schema's fields (pass structureId with name for child structs).",
            Json.Schema(("name", "string", "Exact canonical schema name; omit to list schemas", false),
                ("structureId", "string", "Child structure id returned by this schema; requires name", false),
                ("direction", "string", "send, receive or both, default both", false),
                ("contains", "string", "Literal name/alias search when listing", false),
                ("cursor", "integer", "Schema or field offset 0-8192, default 0", false),
                ("count", "integer", "1-100, default 30", false)), args => PacketSchemas.Bundled.Value.Lookup(args));
        registry.Add("network_capture_parse", "Parse a captured packet with a bundled schema",
            "Parse a captured packet using its pinned opcode schema (or explicit schemaName), skipping capture headers automatically (send 32, receive 16). Returns paged flat fields; unknown/ambiguous names are not guessed.",
            PacketSchema(("schemaName", "string", "Optional exact canonical schema name; omit for automatic name/alias selection", false),
                ("cursor", "integer", "Expanded field cursor 0-8192, default 0", false),
                ("count", "integer", "1-128, default 40", false)), args => PacketSchemas.Bundled.Value.Parse(Packet(args), args));
        registry.Add("network_capture_list", "List captured network packets",
            "Page retained packet metadata in capture order without draining; pass lastId as afterId.",
            SessionSchema(("afterId", "integer", "Exclusive packet cursor, default 0", false),
                ("count", "integer", "1-100, default 30", false),
                ("direction", "string", "send, receive or both (default both)", false),
                ("opcodes", "array of integer", "Optional numeric opcode filter; at most 64", false)), List);
        registry.Add("network_capture_read", "Read captured packet bytes",
            "Return hex/ASCII dump from a captured packet; offset 0 is the capture header, not the payload.",
            PacketSchema(("offset", "integer", "Byte offset 0-4096, default 0", false),
                ("count", "integer", "Bytes 1-1024, default 256", false)),
            args => PacketAnalysis.Read(Packet(args), PacketAnalysis.Int(args, "offset", 0, 0, 4096), PacketAnalysis.Int(args, "count", 256, 1, 1024)));
        var decode = PacketSchema(("baseOffset", "integer", "Base added to field offsets, 0-4096, default 0; no automatic header skipping", false));
        ((JObject)decode["properties"]!)["fields"] = new JObject
        {
            ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 64,
            ["items"] = new JObject
            {
                ["type"] = "object", ["additionalProperties"] = false,
                ["required"] = new JArray("name", "type", "offset"),
                ["properties"] = new JObject
                {
                    ["name"] = new JObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 128 },
                    ["type"] = new JObject { ["type"] = "string", ["enum"] = new JArray("u8", "i8", "u16", "i16", "u32", "i32", "u64", "i64", "f32", "f64", "bool", "hex", "utf8") },
                    ["offset"] = new JObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 4096 },
                    ["count"] = new JObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 256, ["description"] = "Scalar element count, or byte count for hex/utf8; default 1" },
                    ["endian"] = new JObject { ["type"] = "string", ["enum"] = new JArray("little", "big") },
                },
            },
        };
        ((JArray)decode["required"]!).Add("fields");
        registry.Add("network_capture_decode", "Decode a caller-declared packet layout",
            "Decode captured bytes with 1-64 caller-declared fields (no automatic header skipping; 64-bit ints as strings).",
            decode, args => PacketAnalysis.Decode(Packet(args), args));
        registry.Add("network_capture_compare", "Compare two captured packets",
            "Return byte diffs between two packets in the same session (uncaptured bytes appear as null).",
            SessionSchema(("leftPacketId", "integer", "Left retained packet id", true),
                ("rightPacketId", "integer", "Right retained packet id", true),
                ("offset", "integer", "Offset 0-4096, default 0", false),
                ("count", "integer", "Positions 1-256, default 128", false)), args =>
                {
                    var current = Current(args);
                    return PacketAnalysis.Compare(current.Get(PacketAnalysis.Int(args, "leftPacketId", 0, 1, 4096)),
                        current.Get(PacketAnalysis.Int(args, "rightPacketId", 0, 1, 4096)),
                        PacketAnalysis.Int(args, "offset", 0, 0, 4096), PacketAnalysis.Int(args, "count", 128, 1, 256));
                });
        svc.Framework.Update += Watch;
    }

    private static JObject SessionSchema(params (string, string, string, bool)[] extra) =>
        Json.Schema(new[] { ("sessionId", "string", "Exact sessionId from network_capture_start/status", true) }.Concat(extra).ToArray());
    private static JObject PacketSchema(params (string, string, string, bool)[] extra) =>
        SessionSchema(new[] { ("packetId", "integer", "Retained packet id from network_capture_list", true) }.Concat(extra).ToArray());

    private void RequireMutation()
    {
        if (disposed || !svc.Config.AllowMutatingTools) throw new ToolException("Network observation requires mutation access and a loaded plugin");
    }

    private object Start(JObject args)
    {
        RequireMutation();
        var direction = PacketAnalysis.Direction(args);
        var opcodes = PacketAnalysis.Opcodes(args);
        var duration = PacketAnalysis.Int(args, "durationSeconds", 10, 1, 120);
        var maxPackets = PacketAnalysis.Int(args, "maxPackets", 1000, 1, 4096);
        var maxBytes = PacketAnalysis.Int(args, "maxBytesPerPacket", 512, 32, 4096);
        if (capture?.Active == true) throw new ToolException("A capture is active; stop it before starting another");
        if (!svc.ClientState.IsLoggedIn || svc.ObjectTable.LocalPlayer is not { } player)
            throw new ToolException("Network capture requires a logged-in local player; no hooks installed");
        var region = OpcodeDataset.CaptureRegion(player.CurrentWorld.ValueNullable?.DataCenter.ValueNullable?.Region.RowId);
        var mapping = region == null ? null : opcodeCatalog.Snapshot().ForRegion(region);
        var next = new PacketCapture(direction, opcodes, duration, maxPackets, maxBytes, mapping);
        source.Stop();
        // A failed start preserves the old retained session.
        try { source.Start(next); }
        catch { next.Stop("start_failed"); source.Stop(); throw; }
        capture = next;
        return Status();
    }

    private PacketCapture Current(JObject args)
    {
        var id = PacketAnalysis.Text(args, "sessionId");
        if (capture == null || capture.SessionId != id) throw new ToolException("Unknown/replaced capture session; read network_capture_status");
        return capture;
    }
    private CapturedPacket Packet(JObject args) => Current(args).Get(PacketAnalysis.Int(args, "packetId", 0, 1, 4096));

    private object List(JObject args)
    {
        var current = Current(args);
        var after = PacketAnalysis.Int(args, "afterId", 0, 0, 4096);
        var count = PacketAnalysis.Int(args, "count", 30, 1, 100);
        var direction = PacketAnalysis.Direction(args);
        var opcodes = PacketAnalysis.Opcodes(args);
        var rows = current.Snapshot().Where(p => p.Id > after && (direction == "both" || p.Direction == direction)
            && (opcodes.Length == 0 || opcodes.Contains(p.Opcode))).Take(count + 1).ToArray();
        var page = rows.Take(count).ToArray();
        return new JObject { ["sessionId"] = current.SessionId, ["active"] = current.Active,
            ["opcodeMapping"] = current.Mapping?.Summary(),
            ["packets"] = new JArray(page.Select(p => p.Metadata())), ["count"] = page.Length,
            ["lastId"] = page.Length == 0 ? after : page[^1].Id, ["hasMore"] = rows.Length > count };
    }

    private object Status()
    {
        // Reading the capture snapshot can itself observe its monotonic deadline before
        // the next framework watcher. Reconcile hooks before returning an ended snapshot.
        var snapshot = capture?.Status(source.Stop);
        return new JObject
        {
            ["capture"] = snapshot, ["hooks"] = source.Status(), ["coverage"] = Coverage,
            ["opcodeCatalog"] = opcodeCatalog.Status(),
            ["packetSchemas"] = PacketSchemas.Bundled.Value.Summary(),
            ["startupUpdates"] = startupUpdates.Status(),
            ["buildMvid"] = typeof(NetworkPacketTools).Assembly.ManifestModule.ModuleVersionId.ToString(),
        };
    }

    internal void StartStartupChecks() => startupUpdates.Start(svc.Config.CheckNetworkUpdatesOnLoad);

    private void Watch(IFramework _)
    {
        if (capture == null) return;
        if (!svc.Config.AllowMutatingTools) Stop("mutation_gate_closed");
        else if (!svc.ClientState.IsLoggedIn || svc.ObjectTable.LocalPlayer == null) Stop("logout");
        else if (!capture.Active) source.Stop();
    }

    private void Stop(string reason) { capture?.Stop(reason); source.Stop(); }
    public void Dispose()
    {
        disposed = true;
        startupUpdates.Dispose();
        svc.Framework.Update -= Watch;
        Stop("unload");
        source.Dispose();
        opcodeCatalog.Dispose();
        schemaUpdates.Dispose();
    }
}
