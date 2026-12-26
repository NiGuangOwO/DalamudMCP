using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using DalamudMCP.Tools;

namespace DalamudMCP.Events;

/// <summary>
/// Watches player, target and surroundings state every framework tick and records
/// changes into an <see cref="EventBuffer"/>. Purely additive: it never mutates game
/// state, so it can run with the mutating-tool gate off.
/// </summary>
public sealed class EventCollector : IDisposable
{
    private const int SlotCount = 17;
    private const int SlotHp = 0;
    private const int SlotMp = 1;
    private const int SlotGp = 2;
    private const int SlotJob = 3;
    private const int SlotPosition = 4;
    private const int SlotTargetChange = 5;
    private const int SlotFocusTarget = 6;
    private const int SlotTargetHp = 7;
    private const int SlotDamage = 8;
    private const int SlotCombatStart = 9;
    private const int SlotCombatEnd = 10;
    private const int SlotMount = 11;
    private const int SlotMap = 12;
    private const int SlotDuty = 13;
    private const int SlotFate = 14;
    private const int SlotNearbyEnemy = 15;
    private const int SlotNearbyPlayer = 16;

    private sealed class CompiledConfig
    {
        public readonly EventCollectionConfig Source;
        public readonly bool WatchHp;
        public readonly bool WatchMp;
        public readonly bool WatchGp;
        public readonly bool WatchJob;
        public readonly bool WatchPosition;
        public readonly bool WatchTargetChange;
        public readonly bool WatchTargetHp;
        public readonly bool WatchDamage;
        public readonly bool WatchCombatStartEnd;
        public readonly bool WatchDuty;
        public readonly bool WatchFate;
        public readonly bool WatchEnemy;
        public readonly bool WatchNearbyPlayers;
        public readonly int ObjectRange;
        public readonly int NearbyPlayerRange;
        public readonly float ObjectRangeSq;
        public readonly float NearbyPlayerRangeSq;
        public readonly int ThrottleMs;
        public readonly int ScanIntervalMs;

        public CompiledConfig(EventCollectionConfig cfg)
        {
            Source = cfg;
            WatchHp = cfg.HasPlayerStat("hp");
            WatchMp = cfg.HasPlayerStat("mp");
            WatchGp = cfg.HasPlayerStat("gp");
            WatchJob = cfg.HasPlayerStat("job");
            WatchPosition = cfg.HasPlayerStat("position");
            WatchTargetChange = cfg.HasTargetStat("targetChange");
            WatchTargetHp = cfg.HasTargetStat("hp");
            WatchDamage = cfg.HasCombatEvent("damage");
            WatchCombatStartEnd = cfg.HasCombatEvent("startEnd");
            WatchDuty = cfg.HasSystemEvent("duty");
            WatchFate = cfg.HasSystemEvent("fate");
            ObjectRange = cfg.ObjectRange;
            NearbyPlayerRange = cfg.NearbyPlayerRange;
            WatchEnemy = cfg.HasObjectType("enemy") && cfg.ObjectRange > 0;
            WatchNearbyPlayers = cfg.NearbyPlayerRange > 0;
            ObjectRangeSq = (float)cfg.ObjectRange * cfg.ObjectRange;
            NearbyPlayerRangeSq = (float)cfg.NearbyPlayerRange * cfg.NearbyPlayerRange;
            ThrottleMs = cfg.ThrottleMs;
            ScanIntervalMs = Math.Clamp(cfg.ThrottleMs, 50, 250);
        }
    }

    private readonly GameServices svc;
    private readonly EventBuffer buffer;
    private readonly object configLock = new();
    private volatile CompiledConfig compiled;
    private bool disposed;

    // Baseline snapshot; populated on the first tick after login so the collector does
    // not emit a burst of synthetic "change" events at startup.
    private bool initialized;
    private uint lastHp;
    private uint lastMp;
    private uint lastJob;
    private uint lastGp;
    private Vector3 lastPosition;
    private ulong? lastTargetId;
    private ulong? lastFocusTargetId;
    private long lastTargetHp;
    private ulong lastTargetHpObjectId;
    private bool lastInCombat;
    private bool lastMounted;
    private bool lastDutyStarted;
    private uint lastTerritory;

    // Double-buffered collections reused across scans to eliminate per-tick GC churn.
    private HashSet<ulong> lastEnemyIds = new();
    private HashSet<ulong> currentEnemyIds = new();
    private HashSet<ulong> lastPlayerIds = new();
    private HashSet<ulong> currentPlayerIds = new();
    private Dictionary<uint, ushort> lastFates = new();
    private Dictionary<uint, ushort> currentFates = new();
    private readonly List<ICharacter> scratchEnemies = new();
    private readonly List<ICharacter> scratchPlayers = new();
    private readonly long[] lastEventTick = new long[SlotCount];
    private readonly bool[] hasEventTick = new bool[SlotCount];
    private long nextObjectScanTick;
    private long nextFateScanTick;
    private long nextDutyCheckTick;

    public EventCollector(GameServices svc, EventBuffer buffer, EventCollectionConfig config)
    {
        this.svc = svc;
        this.buffer = buffer;
        compiled = new CompiledConfig(config);
        svc.Framework.Update += OnUpdate;
    }

    public EventCollectionConfig Config => compiled.Source;

    public void UpdateConfig(EventCollectionConfig value)
    {
        lock (configLock)
        {
            compiled = new CompiledConfig(value);
            // New settings change what is comparable, so the next tick re-baselines.
            initialized = false;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        svc.Framework.Update -= OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        if (disposed) return;

        try
        {
            if (!svc.ClientState.IsLoggedIn)
            {
                initialized = false;
                return;
            }

            var player = svc.ObjectTable.LocalPlayer;
            if (player is null)
            {
                initialized = false;
                return;
            }

            var cfg = compiled;
            var tick = Environment.TickCount64;

            if (!initialized)
            {
                InitializeSnapshot(player, cfg, tick);
                initialized = true;
                return;
            }

            long utcNow = 0;
            CollectPlayerStats(player, cfg, tick, ref utcNow);
            CollectTargetStats(cfg, tick, ref utcNow);
            CollectCombatEvents(cfg, tick, ref utcNow);
            CollectMapEvents(cfg, tick, ref utcNow);
            CollectObjects(player, cfg, tick, ref utcNow);
            CollectFates(cfg, tick, ref utcNow);
        }
        catch
        {
            // A transient state mid-zone must never take down the framework tick.
        }
    }

    private void InitializeSnapshot(ICharacter player, CompiledConfig cfg, long tick)
    {
        lastHp = player.CurrentHp;
        lastMp = player.CurrentMp;
        lastJob = player.ClassJob.RowId;
        lastPosition = player.Position;
        lastGp = player.CurrentGp;

        var target = svc.TargetManager.Target;
        lastTargetId = target?.GameObjectId;
        lastFocusTargetId = svc.TargetManager.FocusTarget?.GameObjectId;
        lastTargetHp = target is ICharacter c ? c.CurrentHp : 0;
        lastTargetHpObjectId = lastTargetId ?? 0;

        lastInCombat = svc.Condition[ConditionFlag.InCombat];
        lastMounted = svc.Condition[ConditionFlag.Mounted];
        lastDutyStarted = SafeDutyStarted();
        lastTerritory = svc.ClientState.TerritoryType;

        lastEnemyIds.Clear();
        lastPlayerIds.Clear();
        if (cfg.WatchEnemy || cfg.WatchNearbyPlayers)
            ScanNearby(player, cfg.WatchEnemy, cfg.ObjectRangeSq, cfg.WatchNearbyPlayers, cfg.NearbyPlayerRangeSq,
                lastEnemyIds, null, lastPlayerIds, null);

        lastFates.Clear();
        if (cfg.WatchFate)
            ReadFatesInto(lastFates);

        Array.Clear(hasEventTick);
        nextObjectScanTick = tick + cfg.ScanIntervalMs;
        nextFateScanTick = tick + cfg.ScanIntervalMs;
        nextDutyCheckTick = tick + 250;
    }

    private void CollectPlayerStats(ICharacter player, CompiledConfig cfg, long tick, ref long utcNow)
    {
        if (cfg.WatchHp)
        {
            var hp = player.CurrentHp;
            if (lastHp != hp)
            {
                Add(SlotHp, EventTypes.HpChange, tick, ref utcNow, new { from = lastHp, to = hp, max = player.MaxHp });
                if (cfg.WatchDamage && hp < lastHp)
                {
                    Add(SlotDamage, EventTypes.CombatDamage, tick, ref utcNow, new
                    {
                        source = "player",
                        amount = lastHp - hp,
                        currentHp = hp,
                        maxHp = player.MaxHp,
                    });
                }
                lastHp = hp;
            }
        }

        if (cfg.WatchMp)
        {
            var mp = player.CurrentMp;
            if (lastMp != mp)
            {
                Add(SlotMp, EventTypes.MpChange, tick, ref utcNow, new { from = lastMp, to = mp, max = player.MaxMp });
                lastMp = mp;
            }
        }

        if (cfg.WatchGp)
        {
            var gp = player.CurrentGp;
            if (lastGp != gp)
            {
                Add(SlotGp, EventTypes.GpChange, tick, ref utcNow, new { from = lastGp, to = gp });
                lastGp = gp;
            }
        }

        if (cfg.WatchJob)
        {
            var jobId = player.ClassJob.RowId;
            if (lastJob != jobId)
            {
                var jobName = player.ClassJob.IsValid ? player.ClassJob.Value.Name.ExtractText() : null;
                Add(SlotJob, EventTypes.JobChange, tick, ref utcNow, new { from = lastJob, to = jobId, name = jobName });
                lastJob = jobId;
            }
        }

        if (cfg.WatchPosition)
        {
            var pos = player.Position;
            var distSq = Vector3.DistanceSquared(lastPosition, pos);
            if (distSq > 0.25f)
            {
                var distance = MathF.Sqrt(distSq);
                Add(SlotPosition, EventTypes.PlayerMove, tick, ref utcNow, new
                {
                    x = Conv.Round(pos.X),
                    y = Conv.Round(pos.Y),
                    z = Conv.Round(pos.Z),
                    distance = Conv.Round(distance, 1),
                });
                lastPosition = pos;
            }
        }
    }

    private void CollectTargetStats(CompiledConfig cfg, long tick, ref long utcNow)
    {
        var target = svc.TargetManager.Target;
        var targetId = target?.GameObjectId;

        if (cfg.WatchTargetChange && targetId != lastTargetId)
        {
            Add(SlotTargetChange, EventTypes.TargetChange, tick, ref utcNow, new
            {
                from = lastTargetId,
                to = targetId,
                name = target is null ? null : Conv.Str(target.Name),
                kind = target?.ObjectKind.ToString(),
            });
            lastTargetId = targetId;
            lastTargetHp = target is ICharacter tc ? tc.CurrentHp : 0;
            lastTargetHpObjectId = targetId ?? 0;
        }

        var focus = svc.TargetManager.FocusTarget;
        var focusId = focus?.GameObjectId;
        if (focusId != lastFocusTargetId)
        {
            Add(SlotFocusTarget, EventTypes.FocusTargetChange, tick, ref utcNow, new { from = lastFocusTargetId, to = focusId });
            lastFocusTargetId = focusId;
        }

        if (cfg.WatchTargetHp && target is ICharacter ch && targetId == lastTargetHpObjectId)
        {
            var hp = ch.CurrentHp;
            if (hp != lastTargetHp && ThrottleOk(SlotTargetHp, tick, cfg.ThrottleMs))
            {
                Add(SlotTargetHp, EventTypes.TargetHpChange, tick, ref utcNow, new
                {
                    targetId,
                    from = lastTargetHp,
                    to = hp,
                    max = ch.MaxHp,
                });
                lastTargetHp = hp;
            }
        }
    }

    private void CollectCombatEvents(CompiledConfig cfg, long tick, ref long utcNow)
    {
        var inCombat = svc.Condition[ConditionFlag.InCombat];
        if (inCombat != lastInCombat)
        {
            var slot = inCombat ? SlotCombatStart : SlotCombatEnd;
            var type = inCombat ? EventTypes.CombatStart : EventTypes.CombatEnd;
            if (!cfg.WatchCombatStartEnd)
            {
                lastInCombat = inCombat;
            }
            else if (ThrottleOk(slot, tick, cfg.ThrottleMs))
            {
                Add(slot, type, tick, ref utcNow, new { inCombat });
                lastInCombat = inCombat;
            }
        }

        var mounted = svc.Condition[ConditionFlag.Mounted];
        if (mounted != lastMounted)
        {
            Add(SlotMount, EventTypes.MountChange, tick, ref utcNow, new { mounted });
            lastMounted = mounted;
        }
    }

    private void CollectMapEvents(CompiledConfig cfg, long tick, ref long utcNow)
    {
        var territory = svc.ClientState.TerritoryType;
        if (territory != lastTerritory)
        {
            Add(SlotMap, EventTypes.MapChange, tick, ref utcNow, new { from = lastTerritory, to = territory });
            lastTerritory = territory;
            // Nearby sets are meaningless after a zone change; re-baseline silently.
            lastEnemyIds.Clear();
            lastPlayerIds.Clear();
            if (svc.ObjectTable.LocalPlayer is { } lp && (cfg.WatchEnemy || cfg.WatchNearbyPlayers))
                ScanNearby(lp, cfg.WatchEnemy, cfg.ObjectRangeSq, cfg.WatchNearbyPlayers, cfg.NearbyPlayerRangeSq,
                    lastEnemyIds, null, lastPlayerIds, null);
            nextObjectScanTick = tick + cfg.ScanIntervalMs;
            nextFateScanTick = tick + cfg.ScanIntervalMs;
        }

        if (tick < nextDutyCheckTick) return;
        nextDutyCheckTick = tick + 250;

        if (cfg.WatchDuty)
        {
            var dutyStarted = SafeDutyStarted();
            if (dutyStarted != lastDutyStarted && ThrottleOk(SlotDuty, tick, cfg.ThrottleMs))
            {
                Add(SlotDuty, EventTypes.DutyUpdate, tick, ref utcNow, new { isDutyStarted = dutyStarted });
                lastDutyStarted = dutyStarted;
            }
        }
        else
        {
            lastDutyStarted = SafeDutyStarted();
        }
    }

    private void CollectObjects(ICharacter player, CompiledConfig cfg, long tick, ref long utcNow)
    {
        if (!cfg.WatchEnemy && !cfg.WatchNearbyPlayers) return;
        if (tick < nextObjectScanTick) return;

        var scanEnemy = cfg.WatchEnemy && ThrottleOk(SlotNearbyEnemy, tick, cfg.ThrottleMs);
        var scanPlayers = cfg.WatchNearbyPlayers && ThrottleOk(SlotNearbyPlayer, tick, cfg.ThrottleMs);
        if (!scanEnemy && !scanPlayers)
        {
            var nextAllowed = long.MaxValue;
            if (cfg.WatchEnemy) nextAllowed = Math.Min(nextAllowed, lastEventTick[SlotNearbyEnemy] + cfg.ThrottleMs);
            if (cfg.WatchNearbyPlayers) nextAllowed = Math.Min(nextAllowed, lastEventTick[SlotNearbyPlayer] + cfg.ThrottleMs);
            nextObjectScanTick = nextAllowed == long.MaxValue ? tick + cfg.ScanIntervalMs : Math.Max(tick + 1, nextAllowed);
            return;
        }

        nextObjectScanTick = tick + cfg.ScanIntervalMs;

        if (scanEnemy)
        {
            currentEnemyIds.Clear();
            scratchEnemies.Clear();
        }
        if (scanPlayers)
        {
            currentPlayerIds.Clear();
            scratchPlayers.Clear();
        }

        // Single pass over ObjectTable gathers IDs and character refs for both enemy and player filters.
        ScanNearby(player, scanEnemy, cfg.ObjectRangeSq, scanPlayers, cfg.NearbyPlayerRangeSq,
            currentEnemyIds, scratchEnemies, currentPlayerIds, scratchPlayers);

        if (scanEnemy && !currentEnemyIds.SetEquals(lastEnemyIds))
        {
            var enemies = BuildCharacterPayload(player.Position, scratchEnemies);
            Add(SlotNearbyEnemy, EventTypes.NearbyEnemy, tick, ref utcNow, new
            {
                range = cfg.ObjectRange,
                count = enemies.Count,
                added = DiffIds(currentEnemyIds, lastEnemyIds),
                removed = DiffIds(lastEnemyIds, currentEnemyIds),
                enemies,
            });
            (lastEnemyIds, currentEnemyIds) = (currentEnemyIds, lastEnemyIds);
        }

        if (scanPlayers && !currentPlayerIds.SetEquals(lastPlayerIds))
        {
            var players = BuildCharacterPayload(player.Position, scratchPlayers);
            Add(SlotNearbyPlayer, EventTypes.NearbyPlayer, tick, ref utcNow, new
            {
                range = cfg.NearbyPlayerRange,
                count = players.Count,
                added = DiffIds(currentPlayerIds, lastPlayerIds),
                removed = DiffIds(lastPlayerIds, currentPlayerIds),
                players,
            });
            (lastPlayerIds, currentPlayerIds) = (currentPlayerIds, lastPlayerIds);
        }

        scratchEnemies.Clear();
        scratchPlayers.Clear();
    }

    private void CollectFates(CompiledConfig cfg, long tick, ref long utcNow)
    {
        if (!cfg.WatchFate) return;
        if (tick < nextFateScanTick) return;

        if (!ThrottleOk(SlotFate, tick, cfg.ThrottleMs))
        {
            nextFateScanTick = Math.Max(tick + 1, lastEventTick[SlotFate] + cfg.ThrottleMs);
            return;
        }

        nextFateScanTick = tick + cfg.ScanIntervalMs;
        currentFates.Clear();
        ReadFatesInto(currentFates);

        if (!FatesEqual(lastFates, currentFates))
        {
            var added = new List<uint>();
            var removed = new List<uint>();
            var fates = new List<object>(currentFates.Count);
            foreach (var kv in currentFates)
            {
                if (!lastFates.ContainsKey(kv.Key)) added.Add(kv.Key);
                fates.Add(new { fateId = kv.Key, progress = kv.Value });
            }
            foreach (var key in lastFates.Keys)
                if (!currentFates.ContainsKey(key)) removed.Add(key);

            Add(SlotFate, EventTypes.FateUpdate, tick, ref utcNow, new
            {
                added = added.ToArray(),
                removed = removed.ToArray(),
                fates = fates.ToArray(),
            });
            (lastFates, currentFates) = (currentFates, lastFates);
        }
    }

    private void ReadFatesInto(Dictionary<uint, ushort> destination)
    {
        foreach (var fate in svc.FateTable)
            if (svc.FateTable.IsValid(fate)) destination[fate.FateId] = fate.Progress;
    }

    private static bool FatesEqual(Dictionary<uint, ushort> left, Dictionary<uint, ushort> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var kv in right)
            if (!left.TryGetValue(kv.Key, out var p) || p != kv.Value)
                return false;
        return true;
    }

    private void ScanNearby(
        ICharacter player,
        bool wantEnemies, float enemyRangeSq,
        bool wantPlayers, float playerRangeSq,
        HashSet<ulong> enemyIds, List<ICharacter>? enemies,
        HashSet<ulong> playerIds, List<ICharacter>? players)
    {
        var origin = player.Position;
        foreach (var obj in svc.ObjectTable)
        {
            if (obj is not ICharacter chara || ReferenceEquals(obj, player)) continue;
            if (wantEnemies && obj is IBattleNpc)
            {
                if (Vector3.DistanceSquared(origin, obj.Position) <= enemyRangeSq)
                {
                    enemyIds.Add(obj.GameObjectId);
                    enemies?.Add(chara);
                }
            }
            else if (wantPlayers && obj is IPlayerCharacter)
            {
                if (Vector3.DistanceSquared(origin, obj.Position) <= playerRangeSq)
                {
                    playerIds.Add(obj.GameObjectId);
                    players?.Add(chara);
                }
            }
        }
    }

    private static List<object> BuildCharacterPayload(Vector3 origin, List<ICharacter> source)
    {
        var list = new List<object>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            var chara = source[i];
            list.Add(new
            {
                id = chara.GameObjectId,
                name = Conv.Str(chara.Name),
                currentHp = chara.CurrentHp,
                maxHp = chara.MaxHp,
                distance = Conv.Round(Vector3.Distance(origin, chara.Position), 1),
            });
        }
        return list;
    }

    private static ulong[] DiffIds(HashSet<ulong> source, HashSet<ulong> excluded)
    {
        var diff = new List<ulong>();
        foreach (var id in source)
            if (!excluded.Contains(id)) diff.Add(id);
        return diff.Count == 0 ? Array.Empty<ulong>() : diff.ToArray();
    }

    private bool SafeDutyStarted()
    {
        try { return svc.DutyState?.IsDutyStarted ?? false; }
        catch { return false; }
    }

    private void Add(int slot, string type, long tick, ref long utcNow, object data)
    {
        if (utcNow == 0) utcNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        buffer.Add(new EventRecord { Timestamp = utcNow, Type = type, Data = data });
        lastEventTick[slot] = tick;
        hasEventTick[slot] = true;
    }

    private bool ThrottleOk(int slot, long tick, int gapMs) =>
        !hasEventTick[slot] || tick - lastEventTick[slot] >= gapMs;
}
