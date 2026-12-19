using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using NumericsVector3 = System.Numerics.Vector3;

namespace DalamudMCP.Tools;

/// <summary>
/// Shared binding over the Navex and vnavmesh plugins' IPC surfaces, used by every tool that walks
/// the character for us. When both plugins are loaded, Navex is preferred whenever it is available
/// and ready; vnavmesh serves as a fallback and remains fully supported on its own.
///
/// Nothing here reimplements navigation: when no navigation plugin is available, or the provider
/// refuses, the outcome carries a reason code instead of an exception thrown from inside the IPC
/// layer, so the calling tool can report the gap rather than claim the character moved.
///
/// Cancelling a move probes Navex's <c>Navex.Move.Stop</c> and the known vnavmesh candidates in
/// <see cref="StopCandidates"/>, invoking only registered call gates. Invoking an unregistered gate
/// would throw (or silently do nothing), so a guessed single name could report success while the
/// character keeps walking.
/// </summary>
internal sealed class NavmeshBridge
{
    private const string NavexReadyIpcName = "Navex.Nav.IsReady";
    private const string NavexGroundReadyIpcName = "Navex.Nav.IsGroundReady";
    private const string NavexNearestGroundPointIpcName = "Navex.Query.Ground.NearestPoint";
    private const string NavexMoveToIpcName = "Navex.Move.To";
    private const string NavexCurrentPlanIdIpcName = "Navex.Move.CurrentPlanID";
    private const string NavexStopIpcName = "Navex.Move.Stop";

    private const int NavexModeHybrid = 0;
    private const int NavexModeGround = 1;

    private static readonly NumericsVector3 NavexGroundHalfExtents = new(4f, 5f, 4f);

    private const string ReadyIpcName = "vnavmesh.Nav.IsReady";
    private const string PointOnFloorIpcName = "vnavmesh.Query.Mesh.PointOnFloor";
    private const string PathfindAndMoveToIpcName = "vnavmesh.SimpleMove.PathfindAndMoveTo";

    /// <summary>
    /// Optional read of "is a path being followed right now", used only to verify a stop after the
    /// fact. Nothing depends on it: if vnavmesh does not expose it the field is simply omitted.
    /// </summary>
    private const string IsRunningIpcName = "vnavmesh.Path.IsRunning";
    private const string PathfindInProgressIpcName = "vnavmesh.SimpleMove.PathfindInProgress";
    private const string PathfindCancelAllIpcName = "vnavmesh.Nav.PathfindCancelAll";

    private static readonly string[] VnavStopCandidateNames =
    {
        "vnavmesh.SimpleMove.Stop",
        "vnavmesh.Path.Stop",
        "vnavmesh.Nav.Stop",
        "vnavmesh.Query.Path.Stop",
        "vnavmesh.Move.Stop",
    };

    /// <summary>Candidate stop entry points, most preferred first.</summary>
    private static readonly string[] StopCandidateNames =
    {
        NavexStopIpcName,
        "vnavmesh.SimpleMove.Stop",
        "vnavmesh.Path.Stop",
        "vnavmesh.Nav.Stop",
        "vnavmesh.Query.Path.Stop",
        "vnavmesh.Move.Stop",
    };

    private readonly IDalamudPluginInterface? pluginInterface;

    private readonly ICallGateSubscriber<bool>? navexReady;
    private readonly ICallGateSubscriber<bool>? navexGroundReady;
    private readonly ICallGateSubscriber<NumericsVector3, NumericsVector3, NumericsVector3?>? navexNearestGroundPoint;
    private readonly ICallGateSubscriber<NumericsVector3, int, float, ulong>? navexMoveTo;
    private readonly ICallGateSubscriber<ulong>? navexCurrentPlanId;
    private readonly ICallGateSubscriber<object>? navexStop;

    private readonly ICallGateSubscriber<bool>? ready;
    private readonly ICallGateSubscriber<NumericsVector3, bool, float, NumericsVector3?>? pointOnFloor;
    private readonly ICallGateSubscriber<NumericsVector3, bool, bool>? pathfind;
    private readonly ICallGateSubscriber<bool>? isRunning;
    private readonly ICallGateSubscriber<bool>? pathfindInProgress;
    private readonly ICallGateSubscriber<object>? pathfindCancelAll;

    public NavmeshBridge(IDalamudPluginInterface? pluginInterface)
    {
        this.pluginInterface = pluginInterface;
        if (pluginInterface is null) return;

        try
        {
            navexReady = pluginInterface.GetIpcSubscriber<bool>(NavexReadyIpcName);
        }
        catch (Exception)
        {
            navexReady = null;
        }

        try
        {
            navexGroundReady = pluginInterface.GetIpcSubscriber<bool>(NavexGroundReadyIpcName);
        }
        catch (Exception)
        {
            navexGroundReady = null;
        }

        try
        {
            navexNearestGroundPoint = pluginInterface.GetIpcSubscriber<NumericsVector3, NumericsVector3, NumericsVector3?>(NavexNearestGroundPointIpcName);
        }
        catch (Exception)
        {
            navexNearestGroundPoint = null;
        }

        try
        {
            navexMoveTo = pluginInterface.GetIpcSubscriber<NumericsVector3, int, float, ulong>(NavexMoveToIpcName);
        }
        catch (Exception)
        {
            navexMoveTo = null;
        }

        try
        {
            navexCurrentPlanId = pluginInterface.GetIpcSubscriber<ulong>(NavexCurrentPlanIdIpcName);
        }
        catch (Exception)
        {
            navexCurrentPlanId = null;
        }

        try
        {
            navexStop = pluginInterface.GetIpcSubscriber<object>(NavexStopIpcName);
        }
        catch (Exception)
        {
            navexStop = null;
        }

        try
        {
            ready = pluginInterface.GetIpcSubscriber<bool>(ReadyIpcName);
            pointOnFloor = pluginInterface.GetIpcSubscriber<NumericsVector3, bool, float, NumericsVector3?>(PointOnFloorIpcName);
            pathfind = pluginInterface.GetIpcSubscriber<NumericsVector3, bool, bool>(PathfindAndMoveToIpcName);
        }
        catch (Exception)
        {
            ready = null;
            pointOnFloor = null;
            pathfind = null;
        }

        // Subscribed separately: a name vnavmesh does not publish must never be able to take the
        // movement binding down with it.
        try
        {
            isRunning = pluginInterface.GetIpcSubscriber<bool>(IsRunningIpcName);
        }
        catch (Exception)
        {
            isRunning = null;
        }

        try
        {
            pathfindInProgress = pluginInterface.GetIpcSubscriber<bool>(PathfindInProgressIpcName);
        }
        catch (Exception)
        {
            pathfindInProgress = null;
        }

        try
        {
            pathfindCancelAll = pluginInterface.GetIpcSubscriber<object>(PathfindCancelAllIpcName);
        }
        catch (Exception)
        {
            pathfindCancelAll = null;
        }
    }

    /// <summary>Entry points probed by <see cref="TryStop"/>, in the order they are tried.</summary>
    public static IReadOnlyList<string> StopCandidates => StopCandidateNames;

    /// <summary>Projects a raw position onto the navigation mesh, falling back to the input.</summary>
    public NumericsVector3 PointOnFloor(NumericsVector3 raw) => TryPointOnFloor(raw) ?? raw;

    /// <summary>Returns an observed floor point; a missing reply is not proof of ground.</summary>
    public NumericsVector3? TryPointOnFloor(NumericsVector3 raw)
    {
        var navexQueryAvailable = navexNearestGroundPoint is not null && HasFunction(navexNearestGroundPoint);
        if (navexQueryAvailable && IsNavexGroundReady() == true)
        {
            var navexPoint = InvokeNavexNearestGround(raw);
            if (navexPoint is not null) return navexPoint;
        }

        if (pointOnFloor is not null && HasFunction(pointOnFloor))
        {
            try
            {
                // Exclude unlandable surfaces; the 4-yalm half extent is in the horizontal plane.
                var vnavPoint = pointOnFloor.InvokeFunc(raw, false, 4f);
                if (vnavPoint is not null) return vnavPoint;
            }
            catch (Exception)
            {
                // Fall through to Navex if available.
            }
        }

        if (navexQueryAvailable)
            return InvokeNavexNearestGround(raw);

        return null;
    }

    /// <summary>Asks Navex (preferred when ready) or vnavmesh to path to an already-snapped destination.</summary>
    public PathfindOutcome StartPathfind(NumericsVector3 destination, bool allowFlight)
    {
        var hasNavex = navexMoveTo is not null && HasFunction(navexMoveTo) &&
                       ((navexReady is not null && HasFunction(navexReady)) ||
                        (navexGroundReady is not null && HasFunction(navexGroundReady)));
        var hasVnav = ready is not null && pathfind is not null && HasFunction(ready) && HasFunction(pathfind);

        if (!hasNavex && !hasVnav)
            return new PathfindOutcome(false, "nav_ipc_missing", null, null);

        if (hasNavex)
        {
            var mode = allowFlight ? NavexModeHybrid : NavexModeGround;
            bool navexReadyForRequest;
            try
            {
                navexReadyForRequest = allowFlight
                    ? (navexReady is not null && HasFunction(navexReady) ? navexReady.InvokeFunc() : navexGroundReady!.InvokeFunc())
                    : (navexGroundReady is not null && HasFunction(navexGroundReady) ? navexGroundReady.InvokeFunc() : navexReady!.InvokeFunc());
            }
            catch (Exception)
            {
                navexReadyForRequest = false;
            }

            if (navexReadyForRequest)
            {
                try
                {
                    var planId = navexMoveTo!.InvokeFunc(destination, mode, 0f);
                    var started = planId != 0UL;
                    return new PathfindOutcome(started, started ? null : "pathfind_start_failed", "navex", started ? planId : null);
                }
                catch (Exception)
                {
                    return new PathfindOutcome(false, "navex_ipc_error", "navex", null);
                }
            }

            if (hasVnav)
            {
                var vnavReady = false;
                try
                {
                    vnavReady = ready!.InvokeFunc();
                }
                catch (Exception)
                {
                    vnavReady = false;
                }

                if (vnavReady)
                    return StartVnavPathfind(destination, allowFlight);
            }

            return new PathfindOutcome(false, "navex_not_ready", "navex", null);
        }

        return StartVnavPathfind(destination, allowFlight);
    }

    private PathfindOutcome StartVnavPathfind(NumericsVector3 destination, bool allowFlight)
    {
        try
        {
            if (!ready!.InvokeFunc())
                return new PathfindOutcome(false, "vnavmesh_not_ready", "vnavmesh", null);

            var started = pathfind!.InvokeFunc(destination, allowFlight);
            return new PathfindOutcome(started, started ? null : "pathfind_start_failed", "vnavmesh", null);
        }
        catch (Exception)
        {
            return new PathfindOutcome(false, "vnavmesh_ipc_error", "vnavmesh", null);
        }
    }

    /// <summary>
    /// Invokes available stop entry points for Navex and/or vnavmesh, and re-reads whether a path
    /// is still running so the caller can tell "asked" from "stopped".
    /// </summary>
    public StopOutcome TryStop()
    {
        var hasNavexStop = navexStop is not null && HasAction(navexStop);
        var (vnavName, vnavGate, vnavMode) = FindVnavStopCandidate();
        var hasVnavStop = vnavName is not null && vnavGate is not null && vnavMode is not null;

        if (!hasNavexStop && !hasVnavStop)
            return new StopOutcome(false, null, null, null, "nav_stop_ipc_missing", null, null);

        if (hasNavexStop && !hasVnavStop)
            return InvokeNavexStop();

        if (!hasNavexStop && hasVnavStop)
            return InvokeVnavStop(vnavName!, vnavGate!, vnavMode!);

        var navexRunning = ReadNavexRunning();
        var vnavRunning = ReadVnavmeshRunning();

        if (vnavRunning == true && navexRunning == false)
            return InvokeVnavStop(vnavName!, vnavGate!, vnavMode!);

        if (navexRunning == true && vnavRunning == false)
            return InvokeNavexStop();

        if (navexRunning == false && vnavRunning == false)
        {
            var idleStop = InvokeNavexStop();
            return new StopOutcome(
                idleStop.Available,
                idleStop.IpcName,
                idleStop.Mode,
                idleStop.Returned,
                idleStop.Reason,
                idleStop.PathRunningAfter ?? false,
                "navex");
        }

        // Both are running or at least one running state is unknown: stop both.
        var navexResult = InvokeNavexStop();
        var vnavResult = InvokeVnavStop(vnavName!, vnavGate!, vnavMode!);

        var combinedMode = vnavMode == "action" ? "action" : $"action,{vnavMode}";
        var firstError = navexResult.Reason ?? vnavResult.Reason;
        bool? runningAfter =
            navexResult.PathRunningAfter == true || vnavResult.PathRunningAfter == true
                ? true
                : navexResult.PathRunningAfter == false && vnavResult.PathRunningAfter == false
                    ? false
                    : null;

        return new StopOutcome(
            true,
            $"{NavexStopIpcName}, {vnavName}",
            combinedMode,
            vnavResult.Returned,
            firstError,
            runningAfter,
            "navex+vnavmesh");
    }

    private StopOutcome InvokeNavexStop()
    {
        try
        {
            navexStop!.InvokeAction();
            return new StopOutcome(true, NavexStopIpcName, "action", null, null, ReadNavexRunning(), "navex");
        }
        catch (Exception)
        {
            return new StopOutcome(true, NavexStopIpcName, "action", null, "navex_ipc_error", ReadNavexRunning(), "navex");
        }
    }

    private StopOutcome InvokeVnavStop(string name, ICallGateSubscriber<bool> gate, string mode)
    {
        var cancelledPathfind = TryCancelVnavPathfind();
        if (mode == "function")
        {
            try
            {
                return new StopOutcome(true, name, "function", gate.InvokeFunc(), null, ReadVnavmeshRunning(), "vnavmesh");
            }
            catch (Exception)
            {
                return new StopOutcome(true, name, "function", null, cancelledPathfind ? "vnavmesh_stop_error_after_cancel" : "vnavmesh_ipc_error", ReadVnavmeshRunning(), "vnavmesh");
            }
        }

        try
        {
            gate.InvokeAction();
            return new StopOutcome(true, name, "action", null, null, ReadVnavmeshRunning(), "vnavmesh");
        }
        catch (Exception)
        {
            return new StopOutcome(true, name, "action", null, cancelledPathfind ? "vnavmesh_stop_error_after_cancel" : "vnavmesh_ipc_error", ReadVnavmeshRunning(), "vnavmesh");
        }
    }

    private bool TryCancelVnavPathfind()
    {
        if (pathfindInProgress is null || !HasFunction(pathfindInProgress)) return false;
        if (pathfindCancelAll is null || !HasAction(pathfindCancelAll)) return false;
        try
        {
            if (!pathfindInProgress.InvokeFunc()) return false;
            pathfindCancelAll.InvokeAction();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private (string? Name, ICallGateSubscriber<bool>? Gate, string? Mode) FindVnavStopCandidate()
    {
        foreach (var name in VnavStopCandidateNames)
        {
            ICallGateSubscriber<bool>? gate;
            try
            {
                gate = pluginInterface?.GetIpcSubscriber<bool>(name);
            }
            catch (Exception)
            {
                continue;
            }

            if (gate is null) continue;

            // A provider may publish this as Func<bool> or as a plain Action; both are a real
            // "stop" entry point and both must be checked before anything is invoked.
            if (HasFunction(gate)) return (name, gate, "function");
            if (HasAction(gate)) return (name, gate, "action");
        }

        return (null, null, null);
    }

    private bool? IsNavexGroundReady()
    {
        if (navexGroundReady is not null && HasFunction(navexGroundReady))
        {
            try
            {
                return navexGroundReady.InvokeFunc();
            }
            catch (Exception)
            {
                return null;
            }
        }

        if (navexReady is not null && HasFunction(navexReady))
        {
            try
            {
                return navexReady.InvokeFunc();
            }
            catch (Exception)
            {
                return null;
            }
        }

        return null;
    }

    private NumericsVector3? InvokeNavexNearestGround(NumericsVector3 raw)
    {
        try
        {
            return navexNearestGroundPoint!.InvokeFunc(raw, NavexGroundHalfExtents);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool? ReadNavexRunning()
    {
        if (navexCurrentPlanId is null || !HasFunction(navexCurrentPlanId)) return null;

        try
        {
            return navexCurrentPlanId.InvokeFunc() != 0UL;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool? ReadVnavmeshRunning()
    {
        bool? running = null;
        if (isRunning is not null && HasFunction(isRunning))
        {
            try
            {
                running = isRunning.InvokeFunc();
            }
            catch (Exception)
            {
                running = null;
            }
        }

        if (running == true) return true;

        if (pathfindInProgress is not null && HasFunction(pathfindInProgress))
        {
            try
            {
                var pending = pathfindInProgress.InvokeFunc();
                if (pending) return true;
                running ??= false;
            }
            catch (Exception)
            {
                // Preserve prior running state if PathfindInProgress fails.
            }
        }

        return running;
    }

    private static bool HasFunction(ICallGateSubscriber subscriber)
    {
        try
        {
            return subscriber.HasFunction;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool HasAction(ICallGateSubscriber subscriber)
    {
        try
        {
            return subscriber.HasAction;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// Outcome of asking Navex or vnavmesh to start a path. <see cref="Reason"/> is a stable code, so
/// callers can distinguish "plugin missing" from "plugin present but refused" without parsing prose.
/// </summary>
internal readonly struct PathfindOutcome
{
    public PathfindOutcome(bool started, string? reason, string? provider = null, ulong? planId = null)
    {
        Started = started;
        Reason = reason;
        Provider = provider;
        PlanId = planId;
    }

    public bool Started { get; }

    public string? Reason { get; }

    public string? Provider { get; }

    public ulong? PlanId { get; }
}

/// <summary>
/// Outcome of a stop attempt: which candidate entry point existed, how it was invoked, and whether
/// a navigation provider still reports an active path afterwards.
/// </summary>
internal readonly struct StopOutcome
{
    public StopOutcome(
        bool available,
        string? ipcName,
        string? mode,
        bool? returned,
        string? reason,
        bool? pathRunningAfter,
        string? provider = null)
    {
        Available = available;
        IpcName = ipcName;
        Mode = mode;
        Returned = returned;
        Reason = reason;
        PathRunningAfter = pathRunningAfter;
        Provider = provider;
    }

    /// <summary>True when a candidate call gate existed and was invoked.</summary>
    public bool Available { get; }

    public string? IpcName { get; }

    /// <summary>"function" or "action" (or "action,function" when both providers were stopped).</summary>
    public string? Mode { get; }

    /// <summary>Raw return value when the entry point is a function; null for actions.</summary>
    public bool? Returned { get; }

    /// <summary>Stable reason code when nothing was invoked.</summary>
    public string? Reason { get; }

    /// <summary>Whether a path was still running after the call, when the provider can be asked.</summary>
    public bool? PathRunningAfter { get; }

    public string? Provider { get; }
}
