using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Dalamud.Utility;
using DalamudMCP.Mcp;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;
using LuminaClassJobCategory = Lumina.Excel.Sheets.ClassJobCategory;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>
/// Read-only tools that report ability state. Everything here is derived from the game's own
/// Action rows and the ActionManager recast groups, so it can be polled between casts without
/// touching the action path or changing game state.
/// </summary>
internal static unsafe class CooldownTools
{
    /// <summary>Rows per call, capped so one poll cannot flood a caller's context.</summary>
    private const int MaxRows = 100;

    /// <summary>The recast group slots the client keeps; GetRecastGroup can report no group as -1.</summary>
    private const int RecastGroupCount = 80;

    private sealed record ActionMeta(uint ActionId, string Name, byte ClassJobLevel, byte CooldownGroup, byte AdditionalCooldownGroup);

    private static readonly ConcurrentDictionary<(uint JobId, bool InPvP), ActionMeta[]> JobActionCache = new();

    public static void Register(ToolRegistry registry, GameServices svc)
    {
        registry.Add(
            "get_cooldowns",
            "Get cooldowns",
            "Lists the current job's abilities with an active recharge, including inherited class and role actions. " +
            "remainingSeconds is the time until a charge is available (zero if one remains); " +
            "nextChargeInSeconds and fullRechargeSeconds distinguish the next charge from full recovery. " +
            "cooldownReady only describes cooldown/charges, not resources, targets or other use conditions. " +
            "totalRecastSeconds is one charge's recharge interval. Uses effective level; GCD-only actions are omitted. Read-only.",
            Json.Schema(),
            _ => GetCooldowns(svc));
    }

    private static JObject GetCooldowns(GameServices svc)
    {
        if (!svc.ClientState.IsLoggedIn)
            throw new ToolException("not logged in");

        if (!svc.PlayerState.IsLoaded)
            throw new ToolException("the local player state is not loaded");

        if (svc.ObjectTable.LocalPlayer is null)
            throw new ToolException("the local player is not available");

        var manager = ActionManager.Instance();
        if (manager == null)
            throw new ToolException("the action manager is not available yet");

        var jobId = svc.PlayerState.ClassJob.RowId;
        var level = svc.PlayerState.EffectiveLevel;
        var inPvP = svc.ClientState.IsPvP;
        var job = svc.Sheet<LuminaClassJob>().GetRowOrDefault(jobId);
        var jobAbbreviation = job?.Abbreviation.ExtractText();
        var categories = svc.Sheet<LuminaClassJobCategory>();

        var actions = JobActionCache.GetOrAdd((jobId, inPvP), key =>
        {
            var list = new List<ActionMeta>();
            var flag = string.IsNullOrEmpty(jobAbbreviation)
                ? null
                : typeof(LuminaClassJobCategory).GetProperty(jobAbbreviation);
            var getter = flag is not null && flag.PropertyType == typeof(bool)
                ? (Func<LuminaClassJobCategory, bool>)(c => flag.GetValue(c) is true)
                : null;
            foreach (var action in svc.Sheet<LuminaAction>())
            {
                if (!action.IsPlayerAction || action.IsPvP != key.InPvP) continue;
                if (action.CooldownGroup == 0 && action.AdditionalCooldownGroup == 0) continue;
                if (action.CooldownGroup == CombatFrameProjection.GcdSheetGroup && action.AdditionalCooldownGroup == 0) continue;
                var belongs = action.ClassJob.IsValid && action.ClassJob.RowId == key.JobId;
                if (!belongs && getter is not null)
                {
                    var cat = categories.GetRowOrDefault(action.ClassJobCategory.RowId);
                    if (cat.HasValue) belongs = getter(cat.Value);
                }
                if (!belongs) continue;
                list.Add(new ActionMeta(action.RowId, action.Name.ExtractText(), action.ClassJobLevel,
                    action.CooldownGroup, action.AdditionalCooldownGroup));
            }
            return list.ToArray();
        });

        var rows = new List<(uint ActionId, string Name, int Group, RecastState State)>();
        var seenGroups = new HashSet<int>();

        foreach (var meta in actions)
        {
            if (!inPvP && (meta.ClassJobLevel == 0 || meta.ClassJobLevel > level)) continue;
            if (manager->GetAdjustedActionId(meta.ActionId) != meta.ActionId) continue;

            void ProbeGroup(int group)
            {
                if (group is < 0 or >= RecastGroupCount) return;
                if (group == CombatFrameProjection.GcdSheetGroup - 1) return;
                var detail = manager->GetRecastGroupDetail(group);
                if (detail == null || !detail->IsActive) return;

                var state = DescribeRecast(detail->Elapsed,
                    ActionManager.GetAdjustedRecastTime(ActionType.Action, meta.ActionId) / 1000f,
                    manager->GetCurrentCharges(meta.ActionId), ActionManager.GetMaxCharges(meta.ActionId, 0));
                if (state is null || state.FullRecharge <= 0) return;
                if (seenGroups.Add(group))
                    rows.Add((meta.ActionId, meta.Name, group, state));
            }

            if (meta.CooldownGroup is not 0 and not CombatFrameProjection.GcdSheetGroup)
                ProbeGroup(manager->GetRecastGroup((int)ActionType.Action, meta.ActionId));
            if (meta.AdditionalCooldownGroup != 0)
                ProbeGroup(manager->GetAdditionalRecastGroup(ActionType.Action, meta.ActionId));
        }

        rows.Sort(static (left, right) => right.State.FullRecharge.CompareTo(left.State.FullRecharge));
        var listed = rows.Count > MaxRows ? rows.GetRange(0, MaxRows) : rows;

        var cooldowns = new JArray();
        foreach (var row in listed)
        {
            cooldowns.Add(new JObject
            {
                ["actionId"] = row.ActionId,
                ["name"] = row.Name,
                ["recastGroup"] = row.Group,
                ["remainingSeconds"] = Conv.Round(row.State.AvailableIn, 1),
                ["totalRecastSeconds"] = Conv.Round(row.State.Interval, 1),
                ["nextChargeInSeconds"] = Conv.Round(row.State.NextCharge, 1),
                ["fullRechargeSeconds"] = Conv.Round(row.State.FullRecharge, 1),
                ["cooldownReady"] = row.State.Charges > 0,
                ["currentCharges"] = row.State.Charges,
                ["maxCharges"] = row.State.MaxCharges,
            });
        }

        var result = new JObject
        {
            ["jobId"] = jobId,
            ["job"] = jobAbbreviation,
            ["level"] = level,
            ["isPvP"] = inPvP,
            ["count"] = cooldowns.Count,
            ["truncated"] = rows.Count > listed.Count,
            ["cooldowns"] = cooldowns,
        };

        if (cooldowns.Count == 0)
            result["note"] = "no active non-GCD recharge found; this does not establish that every action is usable";

        return result;
    }

    internal sealed record RecastState(float AvailableIn, float NextCharge, float FullRecharge,
        float Interval, uint Charges, uint MaxCharges);

    /// <summary>
    /// Elapsed is a charge-resource gauge: unspent charges give whole intervals of credit.
    /// Its modulo gives the next recharge, while the native current-charge count accounts for
    /// level-sync caps. Never divide the raw Total by the current cap (Total can use a higher cap).
    /// </summary>
    internal static RecastState? DescribeRecast(float elapsed, float interval, uint charges, ushort maxCharges)
    {
        if (!float.IsFinite(elapsed) || !float.IsFinite(interval) || elapsed < 0 || interval <= 0) return null;
        var cap = Math.Max(1u, maxCharges);
        charges = Math.Min(charges, cap);
        if (charges == cap) return new RecastState(0, 0, 0, interval, charges, cap);
        var next = interval - elapsed % interval;
        var full = next + (cap - charges - 1) * interval;
        return new RecastState(charges > 0 ? 0 : next, next, full, interval, charges, cap);
    }
}
