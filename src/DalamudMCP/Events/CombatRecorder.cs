using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DalamudMCP.Mcp;
using DalamudMCP.Chat;
using DalamudMCP.Tools;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace DalamudMCP.Events;

/// <summary>Persistent background combat capture. Native data is copied immediately; game APIs run only on Update.</summary>
internal sealed class CombatRecorder : IDisposable
{
    private readonly GameServices svc;
    private Hook<ActionEffectHandler.Delegates.Receive>? hook;
    private readonly ConcurrentQueue<(long Time, uint Source, CombatPacketReader.PooledPacket Packet)> pending = new();
    private CombatRecording recording = new();
    private readonly CombatArchive? archive;
    private readonly Dictionary<uint, (uint Owner, ulong Id)> actors = new();
    private readonly Dictionary<(uint TargetId, uint StatusId, uint SourceId), ushort> statuses = new();
    private readonly Dictionary<uint, uint> casts = new();
    private readonly Dictionary<uint, bool> deaths = new();
    private readonly Dictionary<uint, string> actionNames = new();
    private readonly HashSet<(uint TargetId, uint StatusId, uint SourceId)> currentStatuses = new();
    private readonly HashSet<uint> unavailableActors = new();
    private readonly List<(uint TargetId, uint StatusId, uint SourceId)> staleStatuses = new();
    private readonly List<uint> staleCasts = new();
    private volatile bool enabled;
    private int inFlight;
    private int pendingCount;
    private int droppedPackets;
    private int invalidPackets;
    private int analyzing;
    private uint localId;
    private uint territory;
    private bool allActors;
    private bool hasOwnedActor;
    private long deadline;
    private long deadlineTick;
    private long lastSampleTick;
    private long lastActorRefreshTick;
    private bool firstFrame;
    private long nextStartAttemptTick;
    private string? startError;
    private bool startFaulted;
    private bool disposed;
    private const string Coverage = "Server action effects + 100ms sampled casts/statuses/deaths (not an FFLogs parser; no DoT/HoT tick attribution, cast requests, or upload).";

    public CombatRecorder(ToolRegistry registry, GameServices services, ChatLogHub chat, CancellationToken lifetime)
    {
        svc = services;
        allActors = svc.Config.CombatRecordingScope == "all";
        var directory = svc.PluginInterface?.GetPluginConfigDirectory();
        if (!string.IsNullOrWhiteSpace(directory)) archive = new CombatArchive(Path.Combine(directory, "combat-recordings", "auto"));
        recording = NewRecording();
        registry.Add("combat_recording_configure", "Configure combat recording",
            "Persistently enable/disable background combat recording (auto-archives encounters as gzip). " + Coverage,
            Json.Schema(("enabled", "boolean", "Enable or disable capture", true),
                ("scope", "string", "all (default, nearby visible actors), or local (own/pet actions plus effects targeting self); omitted preserves the saved scope", false),
                ("maxEvents", "integer", "Events per encounter, 100-50000 (default 20000)", false),
                ("maxEncounters", "integer", "Retained encounters, 1-10 (default 5)", false),
                ("durationSeconds", "integer", "0=continuous (default), or 10-1800 seconds then persistently disable", false)), Configure, mutating: true);
        registry.AddAsync("combat_recording_query", "Query, wait, analyze, or export combat recordings",
            "Inspect recorder status (status), list memory/archive encounters (list), wait for ended/archived (wait), page timeline (read), analyze (analyze), or export JSON (export). " + Coverage,
            QuerySchema(), async args =>
            {
                var action = args.Value<string>("action");
                return action switch
                {
                    "status" => await svc.Framework.RunOnFrameworkThread<object?>(Status).ConfigureAwait(false),
                    "list" => await svc.Framework.RunOnFrameworkThread<object?>(() => new
                    {
                        encounters = recording.Encounters.Select(e => e.Summary()).ToArray(),
                        recording.EvictedEncounters,
                        archives = archive?.List(),
                    }).ConfigureAwait(false),
                    "wait" => await WaitForEncounter(args, chat, lifetime).ConfigureAwait(false),
                    "read" => await Read(args).ConfigureAwait(false),
                    "analyze" => await Analyze(args).ConfigureAwait(false),
                    "export" => await ExportAsync(args).ConfigureAwait(false),
                    _ => throw new ToolException("action must be one of: status, list, wait, read, analyze, export"),
                };
            });
        svc.Framework.Update += Watch;
    }

    private static JObject QuerySchema()
    {
        var schema = Json.SchemaWithEnum("action", new[] { "status", "list", "wait", "read", "analyze", "export" }, "Query operation.", true,
            ("encounterId", "string", "Exact 32-char id (latest if omitted for read/analyze/export; required for wait).", false),
            ("phase", "string", "ended or archived (wait).", false),
            ("timeoutMs", "integer", "0..20000ms (wait, default 10000).", false),
            ("outcome", "object", "Optional local system message guard (wait).", false),
            ("afterId", "integer", "Exclusive event cursor (read, default 0).", false),
            ("count", "integer", "Page size 1-500 (read, default 100).", false),
            ("fromMs", "integer", "Inclusive start ms relative to combat start (analyze).", false),
            ("toMs", "integer", "Inclusive end ms (analyze).", false),
            ("sourceId", "integer", "Source entity filter (analyze).", false),
            ("actionId", "integer", "Action ID filter (analyze).", false),
            ("maxTimelineEvents", "integer", "Max rows 0-300 (analyze, default 80).", false),
            ("maxActions", "integer", "Max action groups 1-100 (analyze, default 32).", false));
        var properties = (JObject)schema["properties"]!;
        properties["encounterId"]!["pattern"] = "^[a-fA-F0-9]{32}$";
        properties["phase"]!["enum"] = new JArray("ended", "archived");
        properties["outcome"] = Json.Schema(
            ("chatStreamId", "string", "streamId from get_chat_log before the run", true),
            ("afterChatId", "integer", "lastId from that pre-run chat snapshot", true),
            ("expectedTerritoryId", "integer", "Exact encounter territory ID", true),
            ("clearText", "string", "Observed exact localized success system message", true),
            ("failureText", "string", "Observed exact localized failure system message", true));
        foreach (var key in new[] { "sourceId", "actionId" })
        {
            properties[key]!["minimum"] = 1;
            properties[key]!["maximum"] = uint.MaxValue;
        }
        properties["maxTimelineEvents"]!["minimum"] = 0;
        properties["maxTimelineEvents"]!["maximum"] = 300;
        properties["maxTimelineEvents"]!["default"] = 80;
        properties["maxActions"]!["minimum"] = 1;
        properties["maxActions"]!["maximum"] = 100;
        properties["maxActions"]!["default"] = 32;
        return schema;
    }

    private CombatRecording NewRecording()
    {
        var result = new CombatRecording(svc.Config.CombatRecordingMaxEvents, svc.Config.CombatRecordingMaxEncounters);
        result.EncounterEnded += fight => archive?.Enqueue(fight.Id, fight.EndedAt!.Value, Payload(fight));
        return result;
    }

    private object Payload(CombatRecording.Encounter fight) => new { formatVersion = 1, coverage = Coverage,
        buildMvid = typeof(CombatRecorder).Assembly.ManifestModule.ModuleVersionId,
        pluginVersion = typeof(CombatRecorder).Assembly.GetName().Version?.ToString(), scope = allActors ? "all" : "local",
        packetLoss = new { droppedPackets, invalidPackets }, encounter = fight.Summary(), events = fight.Events };

    private async Task<object?> Read(JObject args)
    {
        var id = args.Value<string>("encounterId");
        var after = args.Value<long?>("afterId") ?? 0;
        var count = args.Value<int?>("count") ?? 100;
        var memory = await svc.Framework.RunOnFrameworkThread(() =>
            recording.Encounters.Any(e => id == null || e.Id == id) ? recording.Read(id, after, count) : null).ConfigureAwait(false);
        return memory ?? (archive != null ? await archive.ReadPage(id, after, count).ConfigureAwait(false)
            : throw new ToolException("Combat archive directory is unavailable"));
    }

    private sealed record EncounterProgress(string State, object? Encounter, CombatArchive.ArchiveFile? Archive,
        bool Enabled, bool Hooked, int DroppedPackets, int InvalidPackets, JObject? Outcome);

    private EncounterProgress InspectEncounter(string id, ChatLogHub chat, CombatOutcomeGuard? guard)
    {
        var fight = recording.Encounters.FirstOrDefault(e => e.Id == id);
        var file = archive?.Find(id);
        var state = file is not null ? "archived" : fight is null ? "not_retained"
            : fight.EndedAt.HasValue ? "ended" : "active";
        return new(state, fight?.Summary(), file, enabled, hook?.IsEnabled == true,
            Volatile.Read(ref droppedPackets), Volatile.Read(ref invalidPackets),
            guard?.Read(chat.StreamId, chat.IsRunning, chat.Buffer, fight, recording.Encounters, Now));
    }

    private async Task<object?> WaitForEncounter(JObject args, ChatLogHub chat, CancellationToken lifetime)
    {
        if (args["encounterId"] is not { Type: JTokenType.String } idToken ||
            idToken.Value<string>() is not { Length: 32 } id || !id.All(char.IsAsciiHexDigit))
            throw new ToolException("encounterId must be exactly 32 hexadecimal characters");
        id = id.ToLowerInvariant();
        var phase = args["phase"]?.Type == JTokenType.String ? args.Value<string>("phase") : null;
        if (phase is not ("ended" or "archived")) throw new ToolException("phase must be ended or archived");
        var guard = args["outcome"] is { } outcome ? CombatOutcomeGuard.Parse(outcome) : null;
        if (guard is not null && phase != "ended") throw new ToolException("outcome requires phase ended");
        var timeout = MapTools.Integer(args, "timeoutMs", 10000, 0, 20000);
        var archiveAvailable = archive is not null;
        bool PhaseReached(EncounterProgress p) => p.State == "archived" || (phase == "ended" && p.State == "ended");
        bool Matched(EncounterProgress p) => PhaseReached(p) &&
            (guard is null || p.Outcome?.Value<string>("state") is "clear" or "failed");
        bool Done(EncounterProgress p) => Matched(p) || (guard is not null && p.Outcome?.Value<bool>("final") == true);
        var timer = Stopwatch.StartNew();
        EncounterProgress? current;
        try
        {
            var wait = phase == "archived" && !archiveAvailable ? 0 : timeout;
            current = await FrameworkWorkflow.Wait(svc.Framework, () => InspectEncounter(id, chat, guard), Done, wait, lifetime)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new { encounterId = id, phase, matched = false, state = "cancelled", elapsedMs = timer.ElapsedMilliseconds };
        }
        var matched = current is not null && Matched(current);
        return new
        {
            encounterId = id, phase, matched, state = current?.State ?? "unavailable",
            timedOut = (current is null || !Done(current)) && timeout > 0 && (phase == "ended" || archiveAvailable),
            elapsedMs = timer.ElapsedMilliseconds, archiveAvailable,
            encounter = current?.Encounter, archive = current?.Archive,
            outcome = guard is null ? null : current?.Outcome ?? new JObject { ["state"] = "unknown", ["reason"] = "unavailable" },
            capture = current is null ? null : new { enabled = current.Enabled, hooked = current.Hooked,
                droppedPackets = current.DroppedPackets, invalidPackets = current.InvalidPackets,
                packetLossBasis = "recorder_session_at_read" },
        };
    }

    private async Task<object?> Analyze(JObject args)
    {
        var options = CombatAnalysisOptions.Parse(args);
        if (Interlocked.CompareExchange(ref analyzing, 1, 0) != 0)
            throw new ToolException("another combat recording analysis is active");
        try
        {
            var memory = await svc.Framework.RunOnFrameworkThread(() =>
            {
                var fight = options.EncounterId is { } id ? recording.Encounters.FirstOrDefault(e => e.Id == id)
                    : recording.Encounters.LastOrDefault();
                return fight is null ? null : new CombatEncounterAnalysis.Input(JObject.FromObject(fight.Summary()),
                    fight.Events.ToArray(), false, allActors ? "all" : "local",
                    new JObject { ["droppedPackets"] = Volatile.Read(ref droppedPackets), ["invalidPackets"] = Volatile.Read(ref invalidPackets) },
                    new JValue(typeof(CombatRecorder).Assembly.ManifestModule.ModuleVersionId), new JValue(Coverage));
            }).ConfigureAwait(false);
            if (memory is not null)
                return await Task.Run(() => CombatEncounterAnalysis.Analyze(memory, options)).ConfigureAwait(false);
            if (archive is null) throw new ToolException("no retained combat encounter and the archive directory is unavailable");
            try
            {
                return await archive.ReadPayload(options.EncounterId, (file, data) =>
                    CombatEncounterAnalysis.FromArchive(file.encounterId, data, options)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException)
            { throw new ToolException($"combat archive unavailable: {ex.Message}"); }
        }
        finally { Volatile.Write(ref analyzing, 0); }
    }

    private bool IsDeadlineReached(long tick) =>
        deadlineTick != 0 ? tick >= deadlineTick : (deadline != 0 && Now >= deadline);

    private void Watch(IFramework framework)
    {
        if (disposed) return;
        if (!svc.Config.BackgroundCombatRecording)
        { if (enabled) Stop("disabled"); return; }
        var tick = Environment.TickCount64;
        if (IsDeadlineReached(tick))
        {
            if (enabled) Drain();
            deadline = 0;
            deadlineTick = 0;
            svc.Config.BackgroundCombatRecording = false;
            Stop("timeout");
            try { svc.PluginInterface!.SavePluginConfig(svc.Config); }
            catch (Exception ex) { startError = $"Could not save timed capture expiry: {ex.Message}"; }
            return;
        }
        if (enabled || startFaulted || tick < nextStartAttemptTick) return;
        nextStartAttemptTick = tick + 1000;
        if (!svc.Config.AllowMutatingTools || !svc.ClientState.IsLoggedIn || svc.ObjectTable.LocalPlayer == null) return;
        try { StartCapture(0, preserveDeadline: true); }
        catch (Exception ex) { startFaulted = true; startError = ex.Message; svc.LogError($"Background combat capture refused: {ex.Message}"); }
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static int Bounded(JObject args, string key, int fallback, int min, int max)
    {
        var value = args.Value<int?>(key) ?? fallback;
        if (value < min || value > max) throw new ToolException($"{key} must be {min}-{max}");
        return value;
    }

    private object Configure(JObject args)
    {
        if (args["enabled"]?.Type != JTokenType.Boolean) throw new ToolException("enabled must be a boolean");
        if (!args.Value<bool>("enabled"))
        { deadline = 0; deadlineTick = 0; svc.Config.BackgroundCombatRecording = false; svc.PluginInterface!.SavePluginConfig(svc.Config); Stop("disabled"); return Status(); }
        var scope = args.Value<string>("scope") ?? svc.Config.CombatRecordingScope;
        if (scope != "local" && scope != "all") throw new ToolException("scope must be local or all");
        var maxEvents = Bounded(args, "maxEvents", svc.Config.CombatRecordingMaxEvents, 100, 50000);
        var maxEncounters = Bounded(args, "maxEncounters", svc.Config.CombatRecordingMaxEncounters, 1, 10);
        var duration = Bounded(args, "durationSeconds", 0, 0, 1800);
        if (duration is > 0 and < 10) throw new ToolException("durationSeconds must be 0 or 10-1800");
        if (duration > 0 && (!svc.ClientState.IsLoggedIn || svc.ObjectTable.LocalPlayer == null))
            throw new ToolException("Log in before starting a timed capture; durationSeconds=0 can be armed while logged out");
        var changed = svc.Config.CombatRecordingScope != scope || recording.MaxEvents != maxEvents || recording.MaxEncounters != maxEncounters;
        if (!changed && enabled && svc.Config.BackgroundCombatRecording && duration == 0 && deadline == 0) return Status();
        Stop("reconfigured");
        svc.Config.BackgroundCombatRecording = true;
        svc.Config.CombatRecordingScope = scope;
        svc.Config.CombatRecordingMaxEvents = maxEvents;
        svc.Config.CombatRecordingMaxEncounters = maxEncounters;
        svc.PluginInterface!.SavePluginConfig(svc.Config);
        if (changed) recording = NewRecording();
        if (duration == 0) { deadline = 0; deadlineTick = 0; }
        startFaulted = false;
        startError = null;
        if (svc.ClientState.IsLoggedIn && svc.ObjectTable.LocalPlayer != null)
        {
            try { StartCapture(duration); }
            catch (Exception ex) { startFaulted = true; startError = ex.Message; throw; }
        }
        return Status();
    }

    private unsafe void StartCapture(int duration, bool preserveDeadline = false)
    {
        var address = (nint)ActionEffectHandler.MemberFunctionPointers.Receive;
        if (MemoryProbe.Query((ulong)address) is not { Executable: true, Readable: true, Guarded: false, Committed: true })
            throw new ToolException("SDK ActionEffectHandler.Receive is unresolved or non-executable; no hook installed");
        try
        {
            hook ??= svc.Interop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(address, Receive);
            allActors = svc.Config.CombatRecordingScope == "all";
            territory = svc.ClientState.TerritoryType;
            if (!preserveDeadline)
            {
                deadline = duration == 0 ? 0 : Now + duration * 1000L;
                deadlineTick = duration == 0 ? 0 : Environment.TickCount64 + duration * 1000L;
            }
            firstFrame = true;
            lastSampleTick = 0;
            lastActorRefreshTick = 0;
            enabled = true;
            svc.Framework.Update += Update;
            Update(svc.Framework);
            if (!enabled || hook is null) return;
            if (!hook.IsEnabled) hook.Enable();
        }
        catch (Exception ex)
        {
            Stop("enable_failed");
            throw new ToolException($"Combat capture could not start: {ex.Message}");
        }
    }

    private object Status() => new { enabled, hooked = hook?.IsEnabled == true, scope = allActors ? "all" : "local",
        backgroundEnabled = svc.Config.BackgroundCombatRecording, continuous = deadline == 0,
        pausedByMutationGate = !svc.Config.AllowMutatingTools, startError, archive = archive?.Status(),
        buildMvid = typeof(CombatRecorder).Assembly.ManifestModule.ModuleVersionId,
        expiresAt = enabled && deadline != 0 ? deadline : (long?)null, activeEncounterId = recording.Active?.Id,
        retainedEncounters = recording.Encounters.Count, recording.MaxEvents, recording.MaxEncounters,
        recording.EvictedEncounters, droppedPackets, invalidPackets, pendingPackets = pendingCount, coverage = Coverage };

    private unsafe void Receive(uint source, Character* caster, Vector3* position, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        Interlocked.Increment(ref inFlight);
        try
        {
            // Snapshot arguments before Original; it may consume/modify packet storage. Never dereference caller pointers.
            try
            {
                if (enabled)
                {
                    if (CombatPacketReader.TryCopyPooled((ulong)header, (ulong)effects, (ulong)targets, out var packet))
                    {
                        if (enabled && Interlocked.Increment(ref pendingCount) <= 2048)
                            pending.Enqueue((Now, source, packet));
                        else
                        {
                            packet.Return();
                            Interlocked.Decrement(ref pendingCount);
                            Interlocked.Increment(ref droppedPackets);
                        }
                    }
                    else Interlocked.Increment(ref invalidPackets);
                }
            }
            catch (Exception) { Interlocked.Increment(ref invalidPackets); }

            var currentHook = Volatile.Read(ref hook);
            if (currentHook is not null)
            {
                try { currentHook.Original(source, caster, position, header, effects, targets); }
                catch { /* never propagate across native boundary */ }
            }
        }
        finally
        {
            Interlocked.Decrement(ref inFlight);
        }
    }

    private void Update(IFramework framework)
    {
        if (!enabled) return;
        try
        {
            var tick = Environment.TickCount64;
            var player = svc.ObjectTable.LocalPlayer;
            if (!svc.Config.AllowMutatingTools) { Stop("mutation_gate_closed"); return; }
            if (IsDeadlineReached(tick))
            {
                if (Volatile.Read(ref pendingCount) != 0) Drain();
                deadline = 0;
                deadlineTick = 0;
                svc.Config.BackgroundCombatRecording = false;
                svc.PluginInterface!.SavePluginConfig(svc.Config);
                Stop("timeout");
                return;
            }
            if (player == null || !svc.ClientState.IsLoggedIn)
            {
                if (Volatile.Read(ref pendingCount) != 0) Drain();
                if (deadlineTick != 0 || deadline != 0)
                {
                    deadline = 0;
                    deadlineTick = 0;
                    svc.Config.BackgroundCombatRecording = false;
                    svc.PluginInterface!.SavePluginConfig(svc.Config);
                }
                Stop("logout");
                return;
            }
            var hasPending = Volatile.Read(ref pendingCount) != 0;
            var currentTerritory = svc.ClientState.TerritoryType;
            if (territory != currentTerritory)
            {
                if (hasPending) { Drain(); hasPending = false; }
                recording.End(Now, "territory_changed");
                territory = currentTerritory;
                statuses.Clear();
                casts.Clear();
                deaths.Clear();
                lastActorRefreshTick = 0;
            }
            localId = player.EntityId;
            var inCombat = svc.Condition[ConditionFlag.InCombat];
            if ((inCombat || hasPending) && tick - lastActorRefreshTick >= 100)
            {
                lastActorRefreshTick = tick;
                actors.Clear();
                hasOwnedActor = false;
                foreach (var actor in svc.ObjectTable)
                {
                    actors[actor.EntityId] = (actor.OwnerId, actor.GameObjectId);
                    if (!allActors && actor.OwnerId == localId) hasOwnedActor = true;
                }
            }
            if (inCombat && recording.Active == null)
            {
                recording.Begin(Now, territory, player.ClassJob.RowId, firstFrame);
                statuses.Clear();
                casts.Clear();
                deaths.Clear();
                lastSampleTick = 0;
            }
            if (hasPending) Drain();
            if (!inCombat && recording.Active != null) recording.End(Now, "combat_exit");
            firstFrame = false;
            if (recording.Active == null || tick - lastSampleTick < 100) return;
            lastSampleTick = tick;
            var now = Now;
            currentStatuses.Clear();
            unavailableActors.Clear();
            if (!allActors && !hasOwnedActor)
            {
                if (player is Dalamud.Game.ClientState.Objects.Types.IBattleChara selfActor)
                    SampleActor(selfActor, now);
            }
            else
            {
                var sampled = 0;
                foreach (var obj in svc.ObjectTable)
                {
                    if (obj is not Dalamud.Game.ClientState.Objects.Types.IBattleChara actor) continue;
                    if (sampled >= 256) break;
                    sampled++;
                    if (!actor.IsValid()) continue;
                    if (!allActors && actor.EntityId != localId && actor.OwnerId != localId) continue;
                    SampleActor(actor, now);
                }
            }
            staleStatuses.Clear();
            foreach (var key in statuses.Keys)
                if (!currentStatuses.Contains(key) && !unavailableActors.Contains(key.TargetId))
                    staleStatuses.Add(key);
            foreach (var key in staleStatuses)
            {
                recording.RecordOwned(now, new JObject { ["type"] = "status_removed_observed", ["targetId"] = key.TargetId, ["statusId"] = key.StatusId, ["sourceId"] = key.SourceId });
                statuses.Remove(key);
            }
            staleCasts.Clear();
            foreach (var id in casts.Keys)
                if (!actors.ContainsKey(id))
                    staleCasts.Add(id);
            foreach (var id in staleCasts)
            {
                casts.Remove(id);
                deaths.Remove(id);
            }
        }
        catch (Exception ex) { startFaulted = true; startError = ex.Message; svc.LogError($"Combat recorder stopped: {ex}"); Stop("collector_error"); }
    }

    private void SampleActor(Dalamud.Game.ClientState.Objects.Types.IBattleChara actor, long now)
    {
        var source = actor.EntityId;
        if (!deaths.TryGetValue(source, out var dead) || dead != actor.IsDead)
            recording.RecordOwned(now, new JObject { ["type"] = "actor_snapshot", ["sourceId"] = source,
                ["ownerId"] = actor.OwnerId, ["hp"] = actor.CurrentHp, ["dead"] = actor.IsDead, ["jobId"] = actor.ClassJob.RowId });
        deaths[source] = actor.IsDead;
        CharacterCombatRead.TryRead(actor.Address, out var hasCast, out var cast, out var hasStatus, out var manager);
        // Missing CastInfo is an unavailable sample. Keep the last observed cast and continue recording this actor.
        if (hasCast)
        {
            var action = cast.IsCasting ? cast.ActionId : 0;
            casts.TryGetValue(source, out var oldCast);
            if (action != oldCast)
                recording.RecordOwned(now, new JObject { ["type"] = action == 0 ? "cast_end_observed" : "cast_start_observed",
                    ["sourceId"] = source, ["actionId"] = action == 0 ? oldCast : action,
                    ["targetId"] = (ulong)cast.TargetId,
                    ["totalCastTime"] = float.IsFinite(cast.TotalCastTime) ? cast.TotalCastTime : null });
            casts[source] = action;
        }
        if (!hasStatus)
        {
            // Preserve previously observed statuses until this actor can be sampled again.
            unavailableActors.Add(source);
            return;
        }
        foreach (ref readonly var status in manager.Status)
        {
            if (status.StatusId == 0) continue;
            var sourceId = status.SourceObject.ObjectId;
            var key = (source, status.StatusId, sourceId);
            currentStatuses.Add(key);
            if (!statuses.TryGetValue(key, out var previous) || previous != status.Param)
                recording.RecordOwned(now, new JObject { ["type"] = "status_observed", ["targetId"] = source,
                    ["statusId"] = status.StatusId, ["sourceId"] = sourceId,
                    ["param"] = status.Param,
                    ["remainingTime"] = float.IsFinite(status.RemainingTime) ? status.RemainingTime : null });
            statuses[key] = status.Param;
        }
    }

    private void Drain()
    {
        for (var i = 0; i < 2048 && pending.TryDequeue(out var p); i++)
        {
            Interlocked.Decrement(ref pendingCount);
            try
            {
                var targetsSpan = p.Packet.Targets is { } targetBuf
                    ? targetBuf.AsSpan(0, p.Packet.TargetsLength)
                    : ReadOnlySpan<byte>.Empty;
                var effectsSpan = p.Packet.Effects is { } effectBuf
                    ? effectBuf.AsSpan(0, p.Packet.EffectsLength)
                    : ReadOnlySpan<byte>.Empty;
                var targetIds = MemoryMarshal.Cast<byte, ulong>(targetsSpan);
                actors.TryGetValue(p.Source, out var actor);
                var own = p.Source == localId || actor.Owner == localId;
                if (recording.Active == null && !own) continue;
                if (!allActors && !own && !targetIds.Contains((ulong)localId)) continue;
                var targets = new JArray();
                for (var t = 0; t < targetIds.Length; t++)
                {
                    var entries = new JArray();
                    for (var e = 0; e < 8; e++)
                    {
                        var offset = t * 64 + e * 8;
                        var effect = MemoryMarshal.Read<ActionEffectHandler.Effect>(effectsSpan.Slice(offset, 8));
                        if (effect.Type == 0) continue;
                        entries.Add(CombatEffectJson.Decode(effect.Type, effect.Param0, effect.Param1, effect.Param2, effect.Param3, effect.Param4, effect.Value));
                    }
                    targets.Add(new JObject { ["targetId"] = targetIds[t], ["effects"] = entries });
                }
                var header = p.Packet.Header;
                string? name = null;
                if ((byte)header.ActionType == 1)
                {
                    if (!actionNames.TryGetValue(header.ActionId, out name))
                    {
                        name = svc.Sheet<ActionRow>().GetRowOrDefault(header.ActionId)?.Name.ExtractText() ?? "";
                        if (actionNames.Count < 4096) actionNames[header.ActionId] = name;
                    }
                }
                recording.RecordOwned(p.Time, new JObject { ["type"] = "action_effect", ["sourceId"] = p.Source,
                    ["ownerId"] = actor.Owner, ["actionId"] = header.ActionId, ["actionName"] = name,
                    ["actionType"] = (byte)header.ActionType, ["globalSequence"] = header.GlobalSequence,
                    ["sourceSequence"] = header.SourceSequence,
                    ["animationLock"] = float.IsFinite(header.AnimationLock) ? header.AnimationLock : null,
                    ["targets"] = targets }, allowPreRoll: own);
            }
            finally
            {
                p.Packet.Return();
            }
        }
    }

    private async Task<object?> ExportAsync(JObject args)
    {
        var encounterId = args.Value<string>("encounterId");
        var snapshot = await svc.Framework.RunOnFrameworkThread(() =>
        {
            var fight = recording.Get(encounterId);
            var dir = Path.Combine(svc.PluginInterface!.GetPluginConfigDirectory(), "combat-recordings");
            return (Id: fight.Id, Dir: dir, EventCount: fight.Events.Count, Payload: Payload(fight));
        }).ConfigureAwait(false);
        return await Task.Run<object>(() =>
        {
            Directory.CreateDirectory(snapshot.Dir);
            var path = Path.Combine(snapshot.Dir, $"combat-{snapshot.Id}.json");
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                var json = JsonConvert.SerializeObject(snapshot.Payload, Formatting.Indented);
                File.WriteAllText(temp, json);
                File.Move(temp, path, true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
            foreach (var old in new DirectoryInfo(snapshot.Dir).GetFiles("combat-*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(10))
            {
                try { old.Delete(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return new { path, eventCount = snapshot.EventCount, bytes = new FileInfo(path).Length };
        }).ConfigureAwait(false);
    }

    public void Stop(string reason = "listener_stopped")
    {
        enabled = false;
        svc.Framework.Update -= Update;
        // Retain the disabled hook across Stop() so an in-flight detour never hits a disposed trampoline.
        try { if (hook?.IsEnabled == true) hook.Disable(); } catch { }
        recording.End(Now, reason);
        while (pending.TryDequeue(out var dropped))
        {
            Interlocked.Decrement(ref pendingCount);
            dropped.Packet.Return();
        }
        actors.Clear(); statuses.Clear(); casts.Clear(); deaths.Clear(); actionNames.Clear();
        currentStatuses.Clear(); unavailableActors.Clear(); staleStatuses.Clear(); staleCasts.Clear();
        hasOwnedActor = false;
    }
    public void Dispose()
    {
        disposed = true;
        svc.Framework.Update -= Watch;
        if (enabled) Drain();
        Stop("plugin_unloaded");
        var waitUntil = Environment.TickCount64 + 250;
        while (Volatile.Read(ref inFlight) > 0 && Environment.TickCount64 < waitUntil)
            Thread.Yield();
        var currentHook = Interlocked.Exchange(ref hook, null);
        try { currentHook?.Dispose(); } catch { }
        archive?.Dispose();
    }
}
