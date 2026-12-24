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
        registry.AddAsync("network_capture_control", "Start/stop network capture or refresh opcodes",
            "Install zone IPC hooks (start, requires login), stop capture retaining packets (stop), or refresh cached FFXIVOpcodes JSON (refresh_opcodes). " + Coverage,
            Json.SchemaWithEnum("action", new[] { "start", "stop", "refresh_opcodes" }, "Control operation.", true,
                ("sessionId", "string", "Capture sessionId for stop.", false),
                ("direction", "string", "send, receive, or both (default both).", false),
                ("opcodes", "array of integer", "Opcode allowlist, 0-65535 (max 64).", false),
                ("durationSeconds", "integer", "1-120 (default 10).", false),
                ("maxPackets", "integer", "1-4096 (default 1000).", false),
                ("maxBytesPerPacket", "integer", "32-4096 (default 512).", false)),
            async args =>
            {
                var action = args.Value<string>("action");
                return action switch
                {
                    "start" => await svc.Framework.RunOnFrameworkThread<object?>(() => Start(args)).ConfigureAwait(false),
                    "stop" => await svc.Framework.RunOnFrameworkThread<object?>(() => { RequireMutation(); _ = Current(args); Stop("requested"); return Status(); }).ConfigureAwait(false),
                    "refresh_opcodes" => await opcodeCatalog.RefreshAsync().ConfigureAwait(false),
                    _ => throw new ToolException("action must be one of: start, stop, refresh_opcodes"),
                };
            }, mutating: true);

        registry.AddAsync("network_reference", "Look up opcodes, schemas, or upstream updates",
            "Look up FFXIVOpcodes labels (opcode_lookup), inspect bundled elpis schemas (packet_schema), or run read-only upstream update checks (check_updates).",
            Json.SchemaWithEnum("action", new[] { "opcode_lookup", "packet_schema", "check_updates" }, "Reference query.", true,
                ("region", "string", "Region (default CN; Global/CN/KR/TW).", false),
                ("direction", "string", "send, receive, or both (default both).", false),
                ("opcodes", "array of integer", "Opcode allowlist, 0-65535 (max 64).", false),
                ("contains", "string", "Name/alias substring.", false),
                ("name", "string", "Exact schema name (omit to list).", false),
                ("structureId", "string", "Child structure id (needs name).", false),
                ("cursor", "integer", "Offset 0-8192 (default 0).", false),
                ("count", "integer", "1-100 (default 30).", false),
                ("force", "boolean", "Bypass result cache for check_updates.", false)),
            async args =>
            {
                var action = args.Value<string>("action");
                return action switch
                {
                    "opcode_lookup" => opcodeCatalog.Snapshot().ForRegion(PacketAnalysis.Text(args, "region", "CN")).Lookup(args),
                    "packet_schema" => PacketSchemas.Bundled.Value.Lookup(args),
                    "check_updates" => await schemaUpdates.CheckAsync(args).ConfigureAwait(false),
                    _ => throw new ToolException("action must be one of: opcode_lookup, packet_schema, check_updates"),
                };
            });

        var inspectSchema = Json.SchemaWithEnum("action", new[] { "status", "list", "read", "parse", "decode", "compare" }, "Inspection operation.", true,
            ("sessionId", "string", "Capture sessionId (except status).", false),
            ("packetId", "integer", "Retained packet id (read/parse/decode).", false),
            ("leftPacketId", "integer", "Left packet id (compare).", false),
            ("rightPacketId", "integer", "Right packet id (compare).", false),
            ("afterId", "integer", "Exclusive cursor (list, default 0).", false),
            ("offset", "integer", "Byte offset 0-4096 (default 0).", false),
            ("baseOffset", "integer", "Decode base offset 0-4096 (default 0; raw).", false),
            ("cursor", "integer", "Field cursor 0-8192 (parse, default 0).", false),
            ("count", "integer", "Page/byte/diff count.", false),
            ("direction", "string", "send, receive, or both (default both).", false),
            ("opcodes", "array of integer", "Opcode filter (max 64).", false),
            ("schemaName", "string", "Optional exact schema name for parse.", false));
        ((JObject)inspectSchema["properties"]!)["fields"] = new JObject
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
                    ["count"] = new JObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 256, ["description"] = "Element/byte count (default 1)." },
                    ["endian"] = new JObject { ["type"] = "string", ["enum"] = new JArray("little", "big") },
                },
            },
        };
        registry.Add("network_capture_inspect", "Inspect network capture status and packets",
            "Read capture status (status), page metadata (list), dump bytes (read), parse with schema (parse), decode custom layout (decode), or diff two packets (compare). " + Coverage,
            inspectSchema, args =>
            {
                var action = args.Value<string>("action");
                return action switch
                {
                    "status" => Status(),
                    "list" => List(args),
                    "read" => PacketAnalysis.Read(Packet(args), PacketAnalysis.Int(args, "offset", 0, 0, 4096), PacketAnalysis.Int(args, "count", 256, 1, 1024)),
                    "parse" => PacketSchemas.Bundled.Value.Parse(Packet(args), args),
                    "decode" => PacketAnalysis.Decode(Packet(args), args),
                    "compare" => Compare(args),
                    _ => throw new ToolException("action must be one of: status, list, read, parse, decode, compare"),
                };
            });
        svc.Framework.Update += Watch;
    }

    private object Compare(JObject args)
    {
        var current = Current(args);
        return PacketAnalysis.Compare(
            current.Get(PacketAnalysis.Int(args, "leftPacketId", 0, 1, 4096)),
            current.Get(PacketAnalysis.Int(args, "rightPacketId", 0, 1, 4096)),
            PacketAnalysis.Int(args, "offset", 0, 0, 4096),
            PacketAnalysis.Int(args, "count", 128, 1, 256));
    }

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
        if (capture == null || capture.SessionId != id) throw new ToolException("Unknown/replaced capture session; read network_capture_inspect(action=status)");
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
