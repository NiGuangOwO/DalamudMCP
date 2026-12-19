using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using DalamudMCP.Mcp;
using Vector3 = System.Numerics.Vector3;

namespace DalamudMCP.Tools;

/// <summary>Matches Navex's <c>NavigationPlanMode</c> integer contract.</summary>
internal enum NavPlanMode
{
    Hybrid = 0,
    Ground = 1,
    Flight = 2,
}

/// <summary>
/// Plans separately from following so a cancelled plan cannot start moving later.
/// Supports both Navex (preferred when loaded and ready) and vnavmesh.
/// All IPC calls run on the framework thread.
/// </summary>
internal sealed class OwnedNavPath
{
    private const int NavexStatePlanning = 1;
    private const int NavexStateReady = 2;
    private const int NavexStateMoving = 3;

    private static readonly Vector3 NavexGroundHalfExtents = new(4f, 5f, 4f);

    private readonly IFramework? framework;
    private readonly bool useNavex;

    // Navex IPC gates
    private readonly ICallGateSubscriber<long>? navexEpoch;
    private readonly ICallGateSubscriber<bool>? navexReady;
    private readonly ICallGateSubscriber<bool>? navexGroundReady;
    private readonly ICallGateSubscriber<bool>? navexFlightReady;
    private readonly ICallGateSubscriber<Vector3, Vector3, int, float, ulong>? navexPlanCreate;
    private readonly ICallGateSubscriber<ulong, bool>? navexPlanCancel;
    private readonly ICallGateSubscriber<ulong, (int State, int PathStatus, int CurrentStep, int TotalSteps, int CurrentAction, Vector3? Destination, List<Vector3> Waypoints)>? navexPlanGetInfo;
    private readonly ICallGateSubscriber<ulong, object>? navexPlanRelease;
    private readonly ICallGateSubscriber<ulong, bool>? navexMoveExecute;
    private readonly ICallGateSubscriber<ulong>? navexCurrentPlanId;
    private readonly ICallGateSubscriber<object>? navexMoveStop;
    private readonly ICallGateSubscriber<Vector3, Vector3, Vector3?>? navexNearestGroundPoint;

    // vnavmesh IPC gates
    private readonly ICallGateSubscriber<bool>? vnavReady;
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>? vnavPlan;
    private readonly ICallGateSubscriber<List<Vector3>, bool, object>? vnavMove;
    private readonly ICallGateSubscriber<bool>? vnavStop;
    private readonly ICallGateSubscriber<bool>? vnavRunning;
    private readonly ICallGateSubscriber<bool>? vnavPending;
    private readonly ICallGateSubscriber<List<Vector3>>? vnavWaypoints;
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?>? vnavPointOnFloor;

    private List<Vector3>? ownedPath;
    private ulong ownedPlanId;
    private long ownedPlanEpoch;
    private ulong pendingPlanId;
    private long pendingPlanEpoch;

    public OwnedNavPath(IDalamudPluginInterface? pi, IFramework? framework = null)
    {
        if (pi is null) throw new ToolException("navigation plugin IPC (Navex or vnavmesh) is unavailable");
        this.framework = framework;

        navexEpoch = TrySubscribe<long>(pi, "Navex.Nav.SessionEpoch");
        navexReady = TrySubscribe<bool>(pi, "Navex.Nav.IsReady");
        navexGroundReady = TrySubscribe<bool>(pi, "Navex.Nav.IsGroundReady");
        navexFlightReady = TrySubscribe<bool>(pi, "Navex.Nav.IsFlightReady");
        navexPlanCreate = TrySubscribe<Vector3, Vector3, int, float, ulong>(pi, "Navex.Plan.Create");
        navexPlanCancel = TrySubscribe<ulong, bool>(pi, "Navex.Plan.Cancel");
        navexPlanGetInfo = TrySubscribe<ulong, (int, int, int, int, int, Vector3?, List<Vector3>)>(pi, "Navex.Plan.GetInfo");
        navexPlanRelease = TrySubscribe<ulong, object>(pi, "Navex.Plan.Release");
        navexMoveExecute = TrySubscribe<ulong, bool>(pi, "Navex.Move.Execute");
        navexCurrentPlanId = TrySubscribe<ulong>(pi, "Navex.Move.CurrentPlanID");
        navexMoveStop = TrySubscribe<object>(pi, "Navex.Move.Stop");
        navexNearestGroundPoint = TrySubscribe<Vector3, Vector3, Vector3?>(pi, "Navex.Query.Ground.NearestPoint");

        var hasNavex = HasFunction(navexEpoch) && HasFunction(navexReady) && HasFunction(navexGroundReady) &&
                       HasFunction(navexFlightReady) && HasFunction(navexPlanCreate) && HasFunction(navexPlanCancel) &&
                       HasFunction(navexPlanGetInfo) && HasAction(navexPlanRelease) && HasFunction(navexMoveExecute) &&
                       HasFunction(navexCurrentPlanId) && HasAction(navexMoveStop);

        vnavReady = TrySubscribe<bool>(pi, "vnavmesh.Nav.IsReady");
        vnavPlan = TrySubscribe<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>(pi, "vnavmesh.Nav.PathfindCancelable");
        vnavMove = TrySubscribe<List<Vector3>, bool, object>(pi, "vnavmesh.Path.MoveTo");
        vnavStop = TrySubscribe<bool>(pi, "vnavmesh.Path.Stop");
        vnavRunning = TrySubscribe<bool>(pi, "vnavmesh.Path.IsRunning");
        vnavPending = TrySubscribe<bool>(pi, "vnavmesh.SimpleMove.PathfindInProgress");
        vnavWaypoints = TrySubscribe<List<Vector3>>(pi, "vnavmesh.Path.ListWaypoints");
        vnavPointOnFloor = TrySubscribe<Vector3, bool, float, Vector3?>(pi, "vnavmesh.Query.Mesh.PointOnFloor");

        var hasVnav = HasFunction(vnavReady) && HasFunction(vnavPlan) && HasAction(vnavMove) &&
                      HasAction(vnavStop) && HasFunction(vnavRunning) && HasFunction(vnavPending) &&
                      HasFunction(vnavWaypoints);

        if (!hasNavex && !hasVnav)
            throw new ToolException("neither Navex nor vnavmesh exposes the required cancellable planning and path controls");

        if (hasNavex && hasVnav)
        {
            var navexAnyReady = SafeReadBool(navexGroundReady) || SafeReadBool(navexFlightReady) || SafeReadBool(navexReady);
            var vnavIsReady = SafeReadBool(vnavReady);
            useNavex = navexAnyReady || !vnavIsReady;
        }
        else
        {
            useNavex = hasNavex;
        }
    }

    public string Provider => useNavex ? "navex" : "vnavmesh";

    public bool Started => useNavex ? ownedPlanId != 0UL : ownedPath is not null;

    public bool HasPendingPlan => useNavex && pendingPlanId != 0UL;

    public bool IsGroundReady() => useNavex ? navexGroundReady!.InvokeFunc() : vnavReady!.InvokeFunc();

    public bool IsFlightReady() => useNavex ? navexFlightReady!.InvokeFunc() : vnavReady!.InvokeFunc();

    public Vector3? FloorAt(Vector3 point)
    {
        if (useNavex)
        {
            if (!HasFunction(navexNearestGroundPoint)) return null;
            try
            {
                return navexNearestGroundPoint!.InvokeFunc(point, NavexGroundHalfExtents);
            }
            catch (Exception)
            {
                return null;
            }
        }

        if (!HasFunction(vnavPointOnFloor)) return null;
        try
        {
            return vnavPointOnFloor!.InvokeFunc(point, false, 4f);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public Task<List<Vector3>> Plan(Vector3 from, Vector3 to, bool fly, CancellationToken token)
        => Plan(from, to, fly ? NavPlanMode.Hybrid : NavPlanMode.Ground, token);

    public Task<List<Vector3>> Plan(Vector3 from, Vector3 to, NavPlanMode mode, CancellationToken token)
    {
        RequireIdle();
        if (!useNavex)
            return vnavPlan!.InvokeFunc(from, to, mode != NavPlanMode.Ground, token);

        ReleaseUnstarted();

        switch (mode)
        {
            case NavPlanMode.Ground:
                if (!IsGroundReady()) throw new ToolException("Navex ground navigation data is not ready");
                break;
            case NavPlanMode.Flight:
                if (!IsFlightReady()) throw new ToolException("Navex flight navigation data is not ready");
                break;
            default:
                if (!IsGroundReady() && !IsFlightReady()) throw new ToolException("Navex is not ready");
                break;
        }

        var epoch = navexEpoch!.InvokeFunc();
        var planId = navexPlanCreate!.InvokeFunc(from, to, (int)mode, 0f);
        if (planId == 0UL)
            throw new ToolException("Navex is not ready");

        pendingPlanId = planId;
        pendingPlanEpoch = epoch;
        return WaitForNavexPlanAsync(planId, epoch, token);
    }

    public void Start(List<Vector3> path, bool fly)
    {
        RequireIdle();
        if (!useNavex)
        {
            // The follower may mutate the supplied waypoint list as it consumes it.
            ownedPath = new List<Vector3>(path);
            vnavMove!.InvokeAction(path, fly);
            return;
        }

        if (pendingPlanId == 0UL)
            throw new ToolException("Navex has no ready plan to execute");
        if (navexEpoch!.InvokeFunc() != pendingPlanEpoch)
        {
            ReleaseUnstarted();
            throw new ToolException("Navex session changed before the route could start");
        }

        var info = navexPlanGetInfo!.InvokeFunc(pendingPlanId);
        if (info.State != NavexStateReady)
        {
            ReleaseUnstarted();
            throw new ToolException("Navex plan is no longer ready to execute");
        }

        var planId = pendingPlanId;
        var epoch = pendingPlanEpoch;
        pendingPlanId = 0UL;
        pendingPlanEpoch = 0L;

        if (!navexMoveExecute!.InvokeFunc(planId))
        {
            ReleaseNavexPlanSafe(planId);
            throw new ToolException("Navex refused to execute the planned route");
        }

        ownedPlanId = planId;
        ownedPlanEpoch = epoch;
        ownedPath = new List<Vector3>(path);
    }

    public bool FollowingOwnedPath()
    {
        if (!useNavex)
            return vnavRunning!.InvokeFunc() && !vnavPending!.InvokeFunc() &&
                   IsRemainingPath(ownedPath, vnavWaypoints!.InvokeFunc());

        if (ownedPlanId == 0UL) return false;
        if (navexEpoch!.InvokeFunc() != ownedPlanEpoch) return false;
        if (navexCurrentPlanId!.InvokeFunc() != ownedPlanId) return false;
        return navexPlanGetInfo!.InvokeFunc(ownedPlanId).State == NavexStateMoving;
    }

    public bool HasActivePath => useNavex
        ? navexCurrentPlanId!.InvokeFunc() != 0UL
        : vnavRunning!.InvokeFunc() || vnavPending!.InvokeFunc();

    public void ReleaseUnstarted()
    {
        if (!useNavex || pendingPlanId == 0UL) return;
        var planId = pendingPlanId;
        pendingPlanId = 0UL;
        pendingPlanEpoch = 0L;
        CancelAndReleaseNavexPlanSafe(planId);
    }

    public string Finish()
    {
        if (!useNavex)
        {
            if (ownedPath is null) return "not_started";
            try
            {
                if (!vnavRunning!.InvokeFunc()) return "inactive";
                if (!FollowingOwnedPath()) return "other_path_left_untouched";
                vnavStop!.InvokeAction();
                return vnavRunning.InvokeFunc() ? "stop_unverified" : "stopped";
            }
            catch (Exception)
            {
                return "stop_unverified";
            }
            finally
            {
                ownedPath = null;
            }
        }

        if (ownedPlanId == 0UL)
        {
            ReleaseUnstarted();
            return "not_started";
        }

        var planId = ownedPlanId;
        var epoch = ownedPlanEpoch;
        try
        {
            var activeId = navexCurrentPlanId!.InvokeFunc();
            if (activeId == 0UL) return "inactive";
            if (navexEpoch!.InvokeFunc() != epoch || activeId != planId) return "other_path_left_untouched";
            navexMoveStop!.InvokeAction();
            return navexCurrentPlanId.InvokeFunc() == planId ? "stop_unverified" : "stopped";
        }
        catch (Exception)
        {
            return "stop_unverified";
        }
        finally
        {
            ownedPlanId = 0UL;
            ownedPlanEpoch = 0L;
            ownedPath = null;
            ReleaseNavexPlanSafe(planId);
        }
    }

    public void RequireIdle()
    {
        if (useNavex)
        {
            if (!IsGroundReady() && !IsFlightReady() && !navexReady!.InvokeFunc())
                throw new ToolException("Navex is not ready");
            if (navexCurrentPlanId!.InvokeFunc() != 0UL)
                throw new ToolException("Navex is already following or planning a move");
            if (HasFunction(vnavRunning) && HasFunction(vnavPending) &&
                (vnavRunning!.InvokeFunc() || vnavPending!.InvokeFunc()))
                throw new ToolException("vnavmesh is already following or planning a move");
            return;
        }

        if (!vnavReady!.InvokeFunc()) throw new ToolException("vnavmesh is not ready");
        if (vnavRunning!.InvokeFunc() || vnavPending!.InvokeFunc())
            throw new ToolException("vnavmesh is already following or planning a move");
        if (HasFunction(navexCurrentPlanId) && navexCurrentPlanId!.InvokeFunc() != 0UL)
            throw new ToolException("Navex is already following or planning a move");
    }

    private async Task<List<Vector3>> WaitForNavexPlanAsync(ulong planId, long epoch, CancellationToken token)
    {
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var (currentEpoch, info) = await RunOnFramework(() =>
                    (navexEpoch!.InvokeFunc(), navexPlanGetInfo!.InvokeFunc(planId)), token).ConfigureAwait(false);

                if (currentEpoch != epoch)
                {
                    await CancelAndReleaseNavexPlanAsync(planId).ConfigureAwait(false);
                    return new List<Vector3>();
                }

                if (info.State == NavexStateReady)
                    return info.Waypoints ?? new List<Vector3>();

                if (info.State != NavexStatePlanning)
                {
                    await CancelAndReleaseNavexPlanAsync(planId).ConfigureAwait(false);
                    return new List<Vector3>();
                }

                await Task.Delay(25, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            await CancelAndReleaseNavexPlanAsync(planId).ConfigureAwait(false);
            throw;
        }
    }

    private async Task CancelAndReleaseNavexPlanAsync(ulong planId)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            await RunOnFramework(() =>
            {
                if (pendingPlanId == planId)
                {
                    pendingPlanId = 0UL;
                    pendingPlanEpoch = 0L;
                }
                CancelAndReleaseNavexPlanSafe(planId);
                return true;
            }, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Best-effort cleanup after cancellation or framework unload.
        }
    }

    private void CancelAndReleaseNavexPlanSafe(ulong planId)
    {
        try
        {
            navexPlanCancel?.InvokeFunc(planId);
        }
        catch (Exception)
        {
            // Ignore errors during cancel before releasing.
        }

        ReleaseNavexPlanSafe(planId);
    }

    private void ReleaseNavexPlanSafe(ulong planId)
    {
        try
        {
            navexPlanRelease?.InvokeAction(planId);
        }
        catch (Exception)
        {
            // Ignore errors while releasing a plan handle.
        }
    }

    private Task<T> RunOnFramework<T>(Func<T> work, CancellationToken token)
    {
        if (framework is null)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(work());
        }

        return FrameworkWorkflow.Frame(framework, work, token);
    }

    private static ICallGateSubscriber<TRet>? TrySubscribe<TRet>(IDalamudPluginInterface pi, string name)
    {
        try { return pi.GetIpcSubscriber<TRet>(name); }
        catch (Exception) { return null; }
    }

    private static ICallGateSubscriber<T1, TRet>? TrySubscribe<T1, TRet>(IDalamudPluginInterface pi, string name)
    {
        try { return pi.GetIpcSubscriber<T1, TRet>(name); }
        catch (Exception) { return null; }
    }

    private static ICallGateSubscriber<T1, T2, TRet>? TrySubscribe<T1, T2, TRet>(IDalamudPluginInterface pi, string name)
    {
        try { return pi.GetIpcSubscriber<T1, T2, TRet>(name); }
        catch (Exception) { return null; }
    }

    private static ICallGateSubscriber<T1, T2, T3, TRet>? TrySubscribe<T1, T2, T3, TRet>(IDalamudPluginInterface pi, string name)
    {
        try { return pi.GetIpcSubscriber<T1, T2, T3, TRet>(name); }
        catch (Exception) { return null; }
    }

    private static ICallGateSubscriber<T1, T2, T3, T4, TRet>? TrySubscribe<T1, T2, T3, T4, TRet>(IDalamudPluginInterface pi, string name)
    {
        try { return pi.GetIpcSubscriber<T1, T2, T3, T4, TRet>(name); }
        catch (Exception) { return null; }
    }

    private static bool HasFunction(ICallGateSubscriber? subscriber)
    {
        if (subscriber is null) return false;
        try { return subscriber.HasFunction; }
        catch (Exception) { return false; }
    }

    private static bool HasAction(ICallGateSubscriber? subscriber)
    {
        if (subscriber is null) return false;
        try { return subscriber.HasAction; }
        catch (Exception) { return false; }
    }

    private static bool SafeReadBool(ICallGateSubscriber<bool>? subscriber)
    {
        if (!HasFunction(subscriber)) return false;
        try { return subscriber!.InvokeFunc(); }
        catch (Exception) { return false; }
    }

    internal static bool IsRemainingPath(IReadOnlyList<Vector3>? planned, IReadOnlyList<Vector3>? remaining)
    {
        if (planned is null || remaining is null || remaining.Count == 0 || remaining.Count > planned.Count)
            return false;
        var offset = planned.Count - remaining.Count;
        for (var i = 0; i < remaining.Count; i++)
            if (remaining[i] != planned[offset + i]) return false;
        return true;
    }

    internal static bool IsUsablePath(IReadOnlyList<Vector3>? path, Vector3 from, Vector3 to, float reach, float maxLength,
        int maxWaypoints = 2048)
    {
        if (path is null || path.Count < 1 || path.Count > maxWaypoints || !(Vector3.Distance(path[^1], to) <= reach))
            return false;
        var total = 0f;
        foreach (var point in path)
        {
            total += Vector3.Distance(from, point);
            from = point;
        }
        return total <= maxLength;
    }
}
