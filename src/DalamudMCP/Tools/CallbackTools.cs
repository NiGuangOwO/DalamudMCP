using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DalamudMCP.Mcp;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using InteropGenerator.Runtime;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>
/// Semantic addon callbacks and duty finder agent control.
///
/// <para>
/// This set calls the game's higher level entry points directly: <c>AtkUnitBase.FireCallback</c>
/// with a caller supplied <c>AtkValue</c> payload, and the <c>AgentContentsFinder</c> methods
/// the native UI itself uses when a player clicks through the duty finder.
/// </para>
/// <para>
/// Both are reached through FFXIVClientStructs member function pointers, so nothing here needs a
/// plugin specific assembly, a signature scan of its own, or a screen coordinate. Everything is
/// opt in behind the mutating tools switch.
/// </para>
/// </summary>
internal static class CallbackTools
{
    private const int MaxCallbackValues = 32;
    private const int MaxCallbackStringBytes = 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static void Register(ToolRegistry registry, GameServices svc)
    {
        var callbackSchema = Json.Schema(
            ("addon", "string", "Exact loaded name from list_loaded_addons; alternatively supply addonId.", false),
            ("addonId", "integer", "Observed loaded addon ID. If addon is also supplied, both must match.", false),
            ("values", "array of integer", "Observed callback payload, up to 32 signed 32-bit integers. Defaults to empty.", false),
            ("types", "array of string", "Optional per-value types: int (default), uint, bool, float, string. If nonempty, same length as values.", false),
            ("strings", "array of string", "Optional string entries, up to 1024 UTF-8 bytes each. If nonempty, same length as values.", false),
            ("close", "boolean", "Native callback update-state flag (default false); use the observed contract.", false),
            ("dryRun", "boolean", "Validate exact visible addon and describe the supplied payload without dispatching.", false));
        foreach (var key in new[] { "values", "types", "strings" })
            callbackSchema["properties"]![key]!["maxItems"] = MaxCallbackValues;
        registry.Add(
            "fire_addon_callback",
            "Dispatch a verified native addon callback",
            "Calls AtkUnitBase.FireCallback on one exact visible, ready addon using a known AtkValue contract. Prefer a typed adapter if available. " +
            "Discover the exact addon name and ID, and obtain the callback payload from an observed or documented contract. " +
            "dryRun validates target, payload shape and the SDK entry point; it cannot infer or certify the addon's callback semantics. " +
            "Do not guess callback numbers or use virtual keys if no adapter exists. Read resulting UI state after dispatch.",
            callbackSchema,
            args => FireAddonCallback(args),
            mutating: true);

        registry.Add(
            "get_contents_finder_state",
            "Read duty finder state",
            "Reads the highlighted duty, checked queue entries, queue state and current content finder condition id. Use checkedDuties to verify that a duty was checked before queueing.",
            Json.Schema(),
            _ => ContentsFinderState());

        registry.Add(
            "open_duty_finder_duty",
            "Open a duty in the duty finder",
            "Opens and highlights a duty with AgentContentsFinder.OpenRegularDuty, optionally setting unrestricted party first. The highlight updates asynchronously and does not check the duty for queueing. Poll get_contents_finder_state, then use check_duty_finder_duty.",
            Json.Schema(
                ("cfc", "integer", "ContentFinderCondition row id of the duty to select, for example 290.", true),
                ("unrestricted", "boolean", "Set the unrestricted party (undersized) flag before selecting. Omit to leave it untouched.", false),
                ("hideIfShown", "boolean", "Pass true to hide the duty finder window if it is already open. Defaults to false.", false)),
            args => OpenDutyFinderDuty(args),
            mutating: true);

        registry.Add(
            "check_duty_finder_duty",
            "Check the highlighted Duty Finder duty",
            "Checks one regular duty whose highlighted ContentFinderCondition ID and native row label both match. Start with dryRun (default true). Refuses to change any existing different selection. Verifies the result against the native checked entries. Does not join or accept a duty.",
            Json.Schema(
                ("addonId", "integer", "Exact visible ContentsFinder addon id from get_contents_finder_state.", true),
                ("cfc", "integer", "Exact highlighted regular ContentFinderCondition row id.", true),
                ("expectedName", "string", "Exact localized highlighted row label from get_duty_list.", true),
                ("dryRun", "boolean", "Report current and planned state without dispatch (default true).", false)),
            args => CheckDutyFinderDuty(args),
            mutating: true);

        registry.Add(
            "get_duty_list",
            "Read the duty finder duty list",
            "Walks the duty finder's duty list component (AddonContentsFinder.DutyList) and reports every entry the native list is holding: the category headers, their nested duties, the selected row index and the callback that would toggle the selected group open. Use this to drive the list by index instead of by screen coordinate.",
            Json.Schema(
                ("addon", "string", "Name of the loaded duty finder addon. Defaults to ContentsFinder.", false),
                ("addonId", "integer", "Raw addon id of the duty finder window, used when the name is ambiguous.", false),
                ("maxItems", "integer", "Maximum number of list entries to return. Defaults to 200, capped at 2000.", false),
                ("includeNames", "boolean", "Read each entry's own row text. Defaults to true; set false for a cheap index and group overview.", false)),
            args => DutyList(args));

        registry.Add(
            "select_duty_list_group",
            "Toggle the selected duty list group",
            "Dispatches the legacy ContentsFinder list callback 3 with the ordinal of the highlighted row's section. This does not verify any change. Use check_duty_finder_duty to check a regular duty for queueing.",
            Json.Schema(
                ("addon", "string", "Name of the loaded duty finder addon. Defaults to ContentsFinder.", false),
                ("addonId", "integer", "Raw addon id of the duty finder window, used when the name is ambiguous.", false),
                ("hideIfShown", "boolean", "Open the duty finder first with the given duty if the window is not loaded. Omit to require an already loaded window.", false),
                ("cfc", "integer", "Duty to select through the agent before toggling a group, used together with hideIfShown.", false)),
            args => SelectDutyListGroup(args),
            mutating: true);
    }

    private static unsafe object FireAddonCallback(JObject args)
    {
        var dryRun = CheckboxTools.StrictBoolean(args, "dryRun", false);
        var close = CheckboxTools.StrictBoolean(args, "close", false);
        var values = ReadCallbackValues(args);
        var types = ReadCallbackArray(args, "types", JTokenType.String);
        var strings = ReadCallbackArray(args, "strings", JTokenType.String);
        if (types.Count != 0 && types.Count != values.Count)
            throw new ToolException("types must have the same length as values");
        if (strings.Count != 0 && strings.Count != values.Count)
            throw new ToolException("strings must have the same length as values");

        var payload = new AtkValue[values.Count];
        var managedStrings = new string?[values.Count];
        var described = new JArray();

        for (var i = 0; i < values.Count; i++)
        {
            var requested = types.Count > 0 ? types[i].Value<string>()! : "int";
            var text = strings.Count > 0 ? strings[i].Value<string>()! : string.Empty;
            var token = values[i];

            switch (requested.ToLowerInvariant())
            {
                case "int":
                    if (token.Type != JTokenType.Integer || !int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                        throw new ToolException($"values[{i}] must be a signed 32-bit integer");
                    payload[i].Type = AtkValueType.Int;
                    payload[i].Int = intVal;
                    described.Add(new JObject { ["type"] = "int", ["value"] = intVal });
                    break;

                case "uint":
                {
                    if (token.Type != JTokenType.Integer)
                        throw new ToolException($"values[{i}] must be an integer for uint");
                    uint uintVal;
                    if (uint.TryParse(token.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var u))
                        uintVal = u;
                    else if (int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
                        uintVal = unchecked((uint)s);
                    else
                        throw new ToolException($"values[{i}] is out of range for uint");
                    payload[i].Type = AtkValueType.UInt;
                    payload[i].UInt = uintVal;
                    described.Add(new JObject { ["type"] = "uint", ["value"] = uintVal });
                    break;
                }

                case "bool":
                    if (token.Type != JTokenType.Integer || !int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var boolNum))
                        throw new ToolException($"values[{i}] must be an integer (0/1) for bool");
                    payload[i].Type = AtkValueType.Bool;
                    payload[i].Byte = boolNum == 0 ? (byte)0 : (byte)1;
                    described.Add(new JObject { ["type"] = "bool", ["value"] = boolNum != 0 });
                    break;

                case "float":
                {
                    if (token.Type is not (JTokenType.Float or JTokenType.Integer) ||
                        !float.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var floatVal) ||
                        !float.IsFinite(floatVal))
                        throw new ToolException($"values[{i}] must be a finite number for float");
                    payload[i].Type = AtkValueType.Float;
                    payload[i].Float = floatVal;
                    described.Add(new JObject { ["type"] = "float", ["value"] = floatVal });
                    break;
                }

                case "string":
                    ValidateCallbackString(text, i);
                    managedStrings[i] = text;
                    described.Add(new JObject { ["type"] = "string", ["value"] = text });
                    break;

                default:
                    throw new ToolException($"types[{i}] must be int, uint, bool, float or string");
            }
        }

        var unit = UiTools.ResolveObservedAddon(args);
        if (MemoryProbe.Query((ulong)(nint)AtkUnitBase.MemberFunctionPointers.FireCallback)?.Executable != true)
            throw new ToolException("native addon FireCallback entry point is unavailable");
        if (managedStrings.Any(s => s is not null) &&
            MemoryProbe.Query((ulong)(nint)AtkValue.MemberFunctionPointers.SetManagedString)?.Executable != true)
            throw new ToolException("native AtkValue.SetManagedString entry point is unavailable");
        // The callback can close the addon; do not dereference its pointer after dispatch.
        var result = new JObject
        {
            ["addon"] = unit->NameString,
            ["addonId"] = unit->Id,
            ["valueCount"] = payload.Length,
            ["values"] = described,
            ["close"] = close,
            ["dryRun"] = dryRun,
            ["fired"] = false,
            ["callbackAccepted"] = JValue.CreateNull(),
            ["outcomeVerified"] = false,
        };
        if (dryRun) return result;

        try
        {
            for (var i = 0; i < managedStrings.Length; i++)
                if (managedStrings[i] is { } text)
                    payload[i].SetManagedString(text);
            fixed (AtkValue* first = payload)
                result["callbackAccepted"] = unit->FireCallback((uint)payload.Length, first, close);
            result["fired"] = true;
            return result;
        }
        finally
        {
            for (var i = 0; i < managedStrings.Length; i++)
                if (payload[i].Type == AtkValueType.ManagedString)
                    payload[i].ReleaseManagedMemory();
        }
    }

    private static unsafe object ContentsFinderState()
    {
        var result = new JObject();

        unsafe
        {
            var agent = AgentContentsFinder.Instance();
            if (agent is not null)
            {
                var checkedDuties = ReadCheckedDuties(agent);
                result["agent"] = new JObject
                {
                    ["addonId"] = agent->AddonId,
                    ["selectedDuty"] = new JObject
                    {
                        ["contentType"] = agent->SelectedDuty.ContentType.ToString(),
                        ["id"] = agent->SelectedDuty.Id,
                    },
                    ["hasRouletteSelected"] = agent->HasRouletteSelected,
                    ["dutyPenaltyMinutes"] = agent->DutyPenaltyMinutes,
                    ["listChanged"] = agent->ListChanged,
                    ["isAddonReady"] = agent->IsAddonReady(),
                    ["isAddonShown"] = agent->IsAddonShown(),
                    ["isAddonHidden"] = agent->IsAddonHidden(),
                    ["selectedDutyCount"] = checkedDuties?.Count,
                    ["checkedDuties"] = checkedDuties,
                    ["contentListCount"] = agent->ContentList.Count,
                };
            }
            else
            {
                result["agent"] = null;
            }

            var finder = ContentsFinder.Instance();
            if (finder is not null)
            {
                result["finder"] = new JObject
                {
                    ["isUnrestrictedParty"] = finder->IsUnrestrictedParty,
                    ["isMinimalIL"] = finder->IsMinimalIL,
                    ["isSilenceEcho"] = finder->IsSilenceEcho,
                    ["isExplorerMode"] = finder->IsExplorerMode,
                    ["isLevelSync"] = finder->IsLevelSync,
                    ["isLimitedLevelingRoulette"] = finder->IsLimitedLevelingRoulette,
                };

                var info = finder->GetQueueInfo();
                if (info is not null)
                {
                    result["queue"] = new JObject
                    {
                        ["queuedClassJobId"] = info->QueuedClassJobId,
                        ["enteredQueueTimestamp"] = info->EnteredQueueTimestamp,
                        ["queuedContentRouletteId"] = info->QueuedContentRouletteId,
                        ["poppedContentIsInProgress"] = info->PoppedContentIsInProgress,
                        ["poppedContentIsUnrestrictedParty"] = info->PoppedContentIsUnrestrictedParty,
                        ["poppedContentIsLevelSync"] = info->PoppedContentIsLevelSync,
                    };
                }
                else
                {
                    result["queue"] = null;
                }
            }
            else
            {
                result["finder"] = null;
            }

            var main = GameMain.Instance();
            if (main is not null)
            {
                result["gameMain"] = new JObject
                {
                    ["currentContentFinderConditionId"] = main->CurrentContentFinderConditionId,
                    ["currentTerritoryTypeId"] = main->CurrentTerritoryTypeId,
                };
            }
            else
            {
                result["gameMain"] = null;
            }
        }

        return result;
    }

    internal static unsafe JArray? ReadCheckedDuties(AgentContentsFinder* agent)
    {
        var items = agent->SelectedContent;
        var count = items.LongCount;
        if (count is < 0 or > 5)
            return null;

        var result = new JArray();
        for (var i = 0; i < count; i++)
        {
            var item = MemoryProbe.TryReadStruct<ContentsId>((ulong)(items.First + i), out _);
            if (item == null)
                return null;
            result.Add(new JObject { ["contentType"] = item.Value.ContentType.ToString(), ["id"] = item.Value.Id });
        }

        return result;
    }

    private static unsafe object CheckDutyFinderDuty(JObject args)
    {
        if (args["addonId"]?.Type != JTokenType.Integer || !uint.TryParse(args["addonId"]!.ToString(), out var addonId) || addonId == 0)
            throw new ToolException("addonId must identify the exact visible ContentsFinder window");
        if (args["cfc"]?.Type != JTokenType.Integer || !uint.TryParse(args["cfc"]!.ToString(), out var cfc) || cfc == 0)
            throw new ToolException("cfc must be a positive ContentFinderCondition id");
        var name = args.Value<string>("expectedName");
        if (args["expectedName"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace(name) || name.Length > 256)
            throw new ToolException("expectedName must be the exact localized duty row label");

        var dryRun = CheckboxTools.StrictBoolean(args, "dryRun", true);
        var unit = UiTools.ResolveAddon("ContentsFinder", args["addonId"]);
        var agent = AgentContentsFinder.Instance();
        if (unit == null || unit->NameString != "ContentsFinder" || unit->Id != addonId || !unit->IsVisible || !unit->IsReady ||
            agent == null || agent->AddonId != addonId)
            throw new ToolException("exact duty finder window and agent are not ready");
        if (agent->SelectedDuty.ContentType != ContentsType.Regular || agent->SelectedDuty.Id != cfc)
            throw new ToolException("the highlighted regular duty no longer matches cfc");

        var list = ((AddonContentsFinder*)unit)->DutyList;
        if (list == null || list->Items.LongCount is < 1 or > 2000)
            throw new ToolException("duty list is unavailable");
        var index = list->SelectedItemIndex;
        if (index < 0 || index >= list->Items.LongCount)
            throw new ToolException("no highlighted row in the duty list");
        var row = list->Items[index].Value;
        if (row == null || row->IsHidden || IsSectionHeader(row) || !string.Equals(ReadItemText(row), name, StringComparison.Ordinal))
            throw new ToolException("the highlighted native duty row is hidden or does not match expectedName");

        var before = ReadCheckedDuties(agent) ?? throw new ToolException("native checked duty list is unavailable");
        var alreadyChecked = HasCheckedRegularDuty(before, cfc);
        if (!alreadyChecked && before.Count != 0)
            throw new ToolException("another duty is already checked; existing selection was preserved");

        var renderer = row->Renderer;
        if (renderer == null || renderer->OwnerNode == null || renderer->OwnerNode->Component != (AtkComponentBase*)renderer ||
            renderer->OwnerNode->ParentNode != (AtkResNode*)list->OwnerNode || renderer->ListItemIndex != index)
            throw new ToolException("the highlighted row does not own a live list renderer");

        // ContentsFinder's regular duty row owns the checkbox at node 5. Its ButtonClick
        // listener is the row renderer, which forwards the changed state to the list and addon.
        var node = CheckboxTools.Find(renderer->UldManager, 5);
        if (!CheckboxTools.TryReadCheckbox((nint)node, out var component, out var checkedBox) ||
            NativeUiVisibility.Read((nint)node) != true || (node->NodeFlags & NodeFlags.Enabled) == 0 || checkedBox != alreadyChecked)
            throw new ToolException("the highlighted duty checkbox is unavailable or does not match the checked duty list");

        var listener = (AtkEventListener*)renderer;
        var notification = CheckboxTools.FindButtonClickNotification(node, listener);
        var nodeId = node->NodeId;
        var fired = !dryRun && !alreadyChecked;
        if (fired)
            CheckboxTools.SetCheckedAndNotify(node, component, true, notification);
        var after = fired ? ReadCheckedDuties(agent) : before;
        return new JObject
        {
            ["addonId"] = addonId,
            ["cfc"] = cfc,
            ["name"] = name,
            ["selectedIndex"] = index,
            ["checkboxNodeId"] = nodeId,
            ["eventParam"] = notification.Param,
            ["dryRun"] = dryRun,
            ["alreadyChecked"] = alreadyChecked,
            ["fired"] = fired,
            ["checkedDuties"] = after,
            ["outcomeVerified"] = after != null && HasCheckedRegularDuty(after, cfc),
        };
    }

    private static bool HasCheckedRegularDuty(JArray duties, uint cfc) => duties.Any(duty =>
        duty.Value<string>("contentType") == nameof(ContentsType.Regular) && duty.Value<uint>("id") == cfc);

    private static unsafe object OpenDutyFinderDuty(JObject args)
    {
        var cfc = args["cfc"]?.Value<uint>() ?? 0u;
        if (cfc == 0u)
        {
            return Json.ToolError("cfc must be the ContentFinderCondition row id of the duty to select");
        }

        var unrestricted = args["unrestricted"]?.Value<bool>();
        var hideIfShown = args["hideIfShown"]?.Value<bool>() ?? false;
        var notes = new JArray();
        string? failure = null;

        unsafe
        {
            var agent = AgentContentsFinder.Instance();
            if (agent is null)
            {
                return Json.ToolError("the duty finder agent is not available yet");
            }

            if (unrestricted is { } flag)
            {
                var finder = ContentsFinder.Instance();
                if (finder is null)
                {
                    return Json.ToolError(
                        "the unrestricted party flag cannot be set because the duty finder state is not available yet");
                }

                if (finder->IsUnrestrictedParty != flag)
                {
                    finder->IsUnrestrictedParty = flag;
                    notes.Add($"unrestricted party set to {flag}");
                }
            }

            try
            {
                agent->OpenRegularDuty(cfc, hideIfShown);
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ": " + ex.Message;
            }
        }

        if (failure is not null)
        {
            return Json.ToolError($"selecting duty {cfc} through the duty finder agent failed: {failure}");
        }

        return new JObject
        {
            ["requested"] = cfc,
            ["opened"] = true,
            ["hideIfShown"] = hideIfShown,
            ["notes"] = notes,
        };
    }

    /// <summary>
    /// Reads the duty finder's own list component rather than the addon's AtkValues: the
    /// value table only ever holds the rows the native list decided to push out, while
    /// <c>DutyList-&gt;Items</c> is the full tree the list is actually driving callbacks from.
    /// </summary>
    private static unsafe object DutyList(JObject args)
    {
        var maxItems = Math.Clamp(args["maxItems"]?.Value<int>() ?? 200, 1, 2000);
        var includeNames = args["includeNames"]?.Value<bool>() ?? true;

        var addonName = args["addon"]?.Value<string>() ?? "ContentsFinder";
        var unit = UiTools.ResolveAddon(addonName, args["addonId"]);
        if (unit is null)
        {
            return Json.ToolError(
                "no loaded addon named 'ContentsFinder' was found; open the duty finder first, or pass the addon's raw addonId.");
        }

        if (!unit->IsReady || !string.Equals(unit->NameString, "ContentsFinder", StringComparison.Ordinal))
            throw new ToolException("this tool requires a ready ContentsFinder addon; refusing a different native layout");
        var list = ((AddonContentsFinder*)unit)->DutyList;
        if (list is null)
        {
            return Json.ToolError("the duty finder duty list is not loaded yet; open the duty finder first");
        }

        var items = list->Items;
        var total = Math.Min(items.Count, 4096);
        var selectedIndex = list->SelectedItemIndex;

        // AutoDuty's HeadersCount: the number of section headers strictly above the selected
        // row. It has to be counted over the whole list, not just the returned window.
        var section = DutySectionCallbackValue(list, selectedIndex);

        var entries = new JArray();
        var shown = Math.Min(total, maxItems);
        for (var i = 0; i < shown; i++)
        {
            var item = items[i].Value;
            if (item is null)
            {
                continue;
            }

            var entry = new JObject
            {
                ["index"] = i,
                ["header"] = IsSectionHeader(item),
                ["hidden"] = item->IsHidden,
                ["depth"] = item->Depth,
                ["height"] = item->Height,
                ["state"] = item->State.ToString(),
                ["type"] = item->Type.ToString(),
            };

            if (item->UIntValues.Count > 0)
            {
                entry["uint"] = item->UIntValues[0];
            }

            if (includeNames)
            {
                var name = ReadItemText(item);
                if (!string.IsNullOrEmpty(name))
                {
                    entry["name"] = name;
                }
            }

            if (i == selectedIndex)
            {
                entry["selected"] = true;
            }

            entries.Add(entry);
        }

        return new JObject
        {
            ["total"] = total,
            ["shown"] = shown,
            ["truncated"] = total > shown,
            ["selectedIndex"] = selectedIndex,
            ["headersAboveSelected"] = section - 1,
            ["sectionCallbackValue"] = section,
            ["entries"] = entries,
        };
    }

    /// <summary>
    /// Mirrors AutoDuty's <c>SelectDuty</c>: callback 3 on the duty finder is the list's
    /// "activate the group my row belongs to" event, and the game wants the ordinal of that
    /// group among the section headers, one based.
    /// </summary>
    private static unsafe object SelectDutyListGroup(JObject args)
    {
        var addonName = args["addon"]?.Value<string>() ?? "ContentsFinder";
        var unit = UiTools.ResolveAddon(addonName, args["addonId"]);

        if (unit is null)
        {
            var hideIfShown = args["hideIfShown"]?.Value<bool>();
            if (hideIfShown is null)
            {
                return Json.ToolError(
                    "the duty finder window is not loaded; pass hideIfShown and cfc to open it first");
            }

            var agent = AgentContentsFinder.Instance();
            if (agent is null)
            {
                return Json.ToolError("the duty finder agent is not available yet");
            }

            var cfc = args["cfc"]?.Value<uint>() ?? 0u;
            if (cfc == 0u)
            {
                return Json.ToolError("cfc is required when the duty finder window has to be opened first");
            }

            agent->OpenRegularDuty(cfc, hideIfShown.Value);

            return new JObject
            {
                ["opened"] = true,
                ["requested"] = cfc,
                ["note"] = "the duty finder was opened; call this again once the window is ready",
            };
        }

        if (!unit->IsReady || !unit->IsVisible || !string.Equals(unit->NameString, "ContentsFinder", StringComparison.Ordinal))
            throw new ToolException("this tool requires a ready, visible ContentsFinder addon; refusing a different native layout");
        var addon = (AddonContentsFinder*)unit;
        var list = addon->DutyList;
        if (list is null)
        {
            return Json.ToolError("the duty finder duty list is not loaded yet");
        }

        var selectedIndex = list->SelectedItemIndex;
        if (selectedIndex < 0 || selectedIndex >= list->Items.Count)
            return Json.ToolError($"no valid duty list row is selected (selectedIndex={selectedIndex}, count={list->Items.Count})");
        if (MemoryProbe.Query((ulong)(nint)AtkUnitBase.MemberFunctionPointers.FireCallback)?.Executable != true)
            throw new ToolException("native addon FireCallback entry point is unavailable");

        // Snapshot addon identity before close=true callback can destroy the addon.
        var addonNameSnapshot = unit->NameString;
        var addonIdSnapshot = unit->Id;
        var section = DutySectionCallbackValue(list, selectedIndex);
        var accepted = FireDutySectionCallback(unit, section);

        return new JObject
        {
            ["addon"] = addonNameSnapshot,
            ["addonId"] = addonIdSnapshot,
            ["selectedIndex"] = selectedIndex,
            ["headersAboveSelected"] = section - 1,
            ["sectionCallbackValue"] = section,
            ["fired"] = true,
            ["callbackAccepted"] = accepted,
        };
    }

    internal static unsafe uint DutySectionCallbackValue(AtkComponentTreeList* list, int selectedIndex)
    {
        var items = list->Items;
        var section = 1u;
        for (var i = 0; i < selectedIndex && i < items.Count; i++)
        {
            var probe = items[i].Value;
            if (probe != null && IsSectionHeader(probe))
                section++;
        }
        return section;
    }

    private static unsafe bool FireDutySectionCallback(AtkUnitBase* unit, uint section)
    {
        var payload = stackalloc AtkValue[2];
        new Span<AtkValue>(payload, 2).Clear();
        payload[0].Type = AtkValueType.Int;
        payload[0].Int = 3;
        payload[1].Type = AtkValueType.UInt;
        payload[1].UInt = section;

        return unit->FireCallback(2, payload, true);
    }

    /// <summary>Use the native discriminator; UIntValues[0] is duty/category data, not a type.</summary>
    private static unsafe bool IsSectionHeader(AtkComponentTreeListItem* item) =>
        item->Type == TreeListItemType.SectionHeader;

    /// <summary>
    /// Reads a list row's label. The row's own string values are preferred; when they are
    /// empty the renderer's text nodes are walked by field access only, so nothing here
    /// calls a reverse P/Invoke that could fault on a stale pointer.
    /// </summary>
    private static unsafe string? ReadItemText(AtkComponentTreeListItem* item)
    {
        var strCount = Math.Min(item->StringValues.Count, 32);
        for (var i = 0; i < strCount; i++)
        {
            var s = item->StringValues[i];
            if (s.HasValue && s.Value is not null)
            {
                var text = MemoryProbe.TryReadCString((ulong)(nuint)s.Value, 512, out _);
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
        }

        var renderer = item->Renderer;
        if (renderer is null)
            return null;

        var rendererCopy = MemoryProbe.TryReadStruct<AtkComponentListItemRenderer>((ulong)(nuint)renderer, out _);
        if (!rendererCopy.HasValue || rendererCopy.Value.UldManager.NodeList is null)
            return null;

        var listPtr = (nuint)rendererCopy.Value.UldManager.NodeList;
        var count = Math.Min((int)rendererCopy.Value.UldManager.NodeListCount, 128);
        for (var i = 0; i < count; i++)
        {
            var nodePtrVal = MemoryProbe.TryReadStruct<ulong>(listPtr + (nuint)(i * IntPtr.Size), out _);
            if (!nodePtrVal.HasValue || nodePtrVal.Value == 0) continue;
            var res = MemoryProbe.TryReadStruct<AtkResNode>(nodePtrVal.Value, out _);
            if (!res.HasValue || res.Value.Type != NodeType.Text) continue;
            var textNode = MemoryProbe.TryReadStruct<AtkTextNode>(nodePtrVal.Value, out _);
            if (!textNode.HasValue || textNode.Value.NodeText.StringPtr.Value is null) continue;
            var text = MemoryProbe.TryReadCString((ulong)(nuint)textNode.Value.NodeText.StringPtr.Value, 512, out _);
            if (!string.IsNullOrWhiteSpace(text))
                return text;
        }

        return null;
    }

    private static JArray ReadCallbackValues(JObject args)
    {
        if (args["values"] == null) return new JArray();
        if (args["values"] is not JArray array || array.Count > MaxCallbackValues ||
            array.Any(v => v.Type is not (JTokenType.Integer or JTokenType.Float)))
            throw new ToolException($"values must be an array of at most {MaxCallbackValues} numeric values");
        return array;
    }

    private static JArray ReadCallbackArray(JObject args, string name, JTokenType itemType)
    {
        if (args[name] == null) return new JArray();
        if (args[name] is not JArray array || array.Count > MaxCallbackValues || array.Any(value => value.Type != itemType))
            throw new ToolException($"{name} must be an array of at most {MaxCallbackValues} {itemType.ToString().ToLowerInvariant()} values");
        return array;
    }

    private static void ValidateCallbackString(string text, int index)
    {
        try
        {
            if (!text.Contains('\0') && StrictUtf8.GetByteCount(text) <= MaxCallbackStringBytes) return;
        }
        catch (EncoderFallbackException) { }
        throw new ToolException($"strings[{index}] must be valid NUL-free UTF-8 of at most {MaxCallbackStringBytes} bytes");
    }
}
