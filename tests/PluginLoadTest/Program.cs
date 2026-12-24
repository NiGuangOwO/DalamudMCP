using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace PluginLoadTest;

/// <summary>
/// Runs the plugin's REAL constructor out of game.
///
/// Every other test in this repository works around the plugin: ProtocolSmokeTest
/// re-hosts the transport with a stub game thread, BridgeSmokeTest drives the bridge
/// against that re-host, LoadabilityCheck only inspects metadata. None of them ever
/// executes the shipped Plugin type.
///
/// This test closes that gap. It loads DalamudMCP.dll by path and instantiates
/// DalamudMCP.Plugin with the twenty Dalamud services it asks for, each synthesized
/// by DispatchProxy. That executes the actual load path - config load and sanitize,
/// service graph construction, all four tool sets registering into the real registry,
/// the ImGui window construction, the UiBuilder and command subscriptions, and the
/// HTTP listener binding the configured port. Then it speaks MCP to that listener over
/// real TCP.
///
/// What it can still NOT prove, and does not claim:
///   - that Dalamud's DI container resolves each of those twenty interfaces. The
///     ServiceContainer's interface map is per-instance and only populated in a running
///     client, so out of game that question is unanswerable. This test proves the ctor
///     asks for the right SHAPE of thing, not that Dalamud will hand it over.
///   - that the handlers return meaningful GAME data for everything. Most services are inert,
///     so handlers that touch them see neutral values. The one exception is the data manager:
///     when the locally installed game's sqpack files are found it is replaced by a REAL
///     Lumina-backed implementation built with Reflection.Emit (see RealDataManager.cs), so
///     the sheet tools are exercised against actual game data.
///   - anything about hooking a live client process.
/// </summary>
internal static class Program
{
    /// <summary>
    /// The number of tools the plugin registers. Update this whenever a tool is added or
    /// removed; the count assertions below exist to catch an accidental drop during
    /// registration refactors, not to pin the feature set.
    /// </summary>
    private const int ExpectedTools = 205;

    private static int checks;
    private static int failures;

    private static void Check(string label, bool ok, string detail = "")
    {
        checks++;
        if (ok)
        {
            Console.WriteLine($"  [PASS] {label}");
        }
        else
        {
            failures++;
            Console.WriteLine($"  [FAIL] {label}" + (detail.Length > 0 ? $" -> {detail}" : string.Empty));
        }
    }

    private static void Note(string message) => Console.WriteLine($"  [note] {message}");

    private static void CheckTravelWorkflow(Assembly assembly)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic;
        var route = assembly.GetType("DalamudMCP.Tools.OwnedNavPath", true)!;
        var validate = route.GetMethod("IsUsablePath", any | BindingFlags.Static)!;
        var suffix = route.GetMethod("IsRemainingPath", any | BindingFlags.Static)!;
        var progress = assembly.GetType("DalamudMCP.Tools.MoveWorkflow+MovementProgress", true)!;
        var at = new System.Numerics.Vector3(0, 0, 0);
        var target = new System.Numerics.Vector3(10, 0, 0);
        var edge = new System.Numerics.Vector3(7, 0, 0);
        bool Valid(System.Numerics.Vector3[] path) =>
            validate.Invoke(null, new object[] { path, at, target, 2.7f, 20f, 512 }) is true;
        Check("NPC travel rejects a navigable path ending outside the original reach",
            !Valid(new[] { at, edge }) && Valid(new[] { at, target }));
        Check("travel rejects non-finite or overlong substituted paths",
            !Valid(new[] { new System.Numerics.Vector3(float.NaN, 0, 0), target }) &&
            !Valid(new[] { new System.Numerics.Vector3(40, 0, 0), target }));
        bool Owns(System.Numerics.Vector3[] path) =>
            suffix.Invoke(null, new object[] { new[] { at, edge, target }, path }) is true;
        Check("only the remaining owned route is eligible for cleanup",
            Owns(new[] { edge, target }) && !Owns(new[] { edge, at }) && !Owns(Array.Empty<System.Numerics.Vector3>()));
        var monitor = Activator.CreateInstance(progress, any | BindingFlags.Instance, null, new object[] { at, 0L }, null);
        var stalled = progress.GetMethod("IsStalled", any | BindingFlags.Instance)!;
        bool Stalled(System.Numerics.Vector3 pos, long time) => stalled.Invoke(monitor, new object[] { pos, time }) is true;
        var climb = new System.Numerics.Vector3(0, 8, 0);
        Check("a climb counts as progress; only sustained lack of movement stalls",
            !Stalled(at, 3000) && !Stalled(climb, 3400) && !Stalled(climb, 6800) && Stalled(climb, 7000));
        var action = assembly.GetType("DalamudMCP.Tools.ActionReadyWorkflow", true)!
            .GetMethod("CanBecomeReady", any | BindingFlags.Static)!;
        bool Retry(uint status) => action.Invoke(null, new object[] { status }) is true;
        Check("action wait allows transient native locks, not wrong targets, jobs or missing resources",
            Retry(579) && Retry(580) && Retry(582) && !Retry(563) && !Retry(574) && !Retry(568));
    }

    private sealed class FakeIpcEnv
    {
        public readonly HashSet<string> Functions = new(StringComparer.Ordinal);
        public readonly HashSet<string> Actions = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Func<object?[]?, object?>> FuncHandlers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Action<object?[]?>> ActionHandlers = new(StringComparer.Ordinal);
        public readonly List<string> Calls = new();

        public void AddFunc(string name, Func<object?[]?, object?> handler)
        {
            Functions.Add(name);
            FuncHandlers[name] = handler;
        }

        public void AddAction(string name, Action<object?[]?> handler)
        {
            Actions.Add(name);
            ActionHandlers[name] = handler;
        }

        public object BuildPluginInterface(Assembly dalamud)
        {
            var piType = dalamud.GetType("Dalamud.Plugin.IDalamudPluginInterface", true)!;
            return Proxy(piType, (m, args) =>
            {
                if (m.Name != "GetIpcSubscriber") return Default(m.ReturnType);
                var ipcName = (string)args![0]!;
                return Proxy(m.ReturnType, (sm, sargs) => sm.Name switch
                {
                    "get_HasFunction" => Functions.Contains(ipcName),
                    "get_HasAction" => Actions.Contains(ipcName),
                    "InvokeFunc" => InvokeFunc(ipcName, sargs),
                    "InvokeAction" => InvokeAction(ipcName, sargs),
                    _ => Default(sm.ReturnType),
                });
            });
        }

        private object? InvokeFunc(string name, object?[]? args)
        {
            Calls.Add($"func:{name}");
            return FuncHandlers[name](args);
        }

        private object? InvokeAction(string name, object?[]? args)
        {
            Calls.Add($"action:{name}");
            ActionHandlers[name](args);
            return null;
        }
    }

    private static async Task CheckNavigationProviders(Assembly dalamud, Assembly pluginAssembly)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic;
        var bridgeType = pluginAssembly.GetType("DalamudMCP.Tools.NavmeshBridge", true)!;
        var ownedType = pluginAssembly.GetType("DalamudMCP.Tools.OwnedNavPath", true)!;
        var planModeType = pluginAssembly.GetType("DalamudMCP.Tools.NavPlanMode", true)!;
        var modeGround = Enum.Parse(planModeType, "Ground");
        var modeHybrid = Enum.Parse(planModeType, "Hybrid");
        var stopCandidatesProp = bridgeType.GetProperty("StopCandidates", any | BindingFlags.Static)!;
        var stopCandidates = (IReadOnlyList<string>)stopCandidatesProp.GetValue(null)!;
        Check("StopCandidates prioritizes Navex.Move.Stop before vnavmesh candidates",
            stopCandidates.Count >= 6 && stopCandidates[0] == "Navex.Move.Stop" && stopCandidates.Contains("vnavmesh.Path.Stop"));

        var raw = new System.Numerics.Vector3(1f, 2f, 3f);
        var snapped = new System.Numerics.Vector3(1f, 2.5f, 3f);
        var dest = new System.Numerics.Vector3(10f, 2.5f, 20f);
        var wp = new List<System.Numerics.Vector3> { new(5f, 2.5f, 10f), dest };

        object NewBridge(FakeIpcEnv env) =>
            Activator.CreateInstance(bridgeType, any | BindingFlags.Instance, null, new[] { env.BuildPluginInterface(dalamud) }, null)!;

        object NewOwned(FakeIpcEnv env) =>
            Activator.CreateInstance(ownedType, any | BindingFlags.Instance, null, new object?[] { env.BuildPluginInterface(dalamud), null }, null)!;

        object InvokeMethod(object target, string name, params object?[] args)
            => target.GetType().GetMethod(name, any | BindingFlags.Instance, null, args.Select(a => a?.GetType() ?? typeof(object)).ToArray(), null)!.Invoke(target, args)!;

        FakeIpcEnv MakeNavexEnv(
            Func<bool> isReady, Func<bool> isGroundReady, Func<bool> isFlightReady,
            Func<long> getEpoch, Func<ulong> getCurrentPlan, Action<ulong> setCurrentPlan,
            Dictionary<ulong, (int State, int PathStatus, int CurrentStep, int TotalSteps, int CurrentAction, System.Numerics.Vector3? Destination, List<System.Numerics.Vector3> Waypoints)> plans,
            List<ulong> canceledPlans, List<ulong> releasedPlans,
            out Func<System.Numerics.Vector3> lastHalfExtents, out List<(System.Numerics.Vector3 Dest, int Mode, float Tol)> moveToCalls)
        {
            var env = new FakeIpcEnv();
            var capturedHalf = System.Numerics.Vector3.Zero;
            var moves = new List<(System.Numerics.Vector3, int, float)>();
            lastHalfExtents = () => capturedHalf;
            moveToCalls = moves;
            ulong nextPlan = 100UL;

            env.AddFunc("Navex.Nav.SessionEpoch", _ => getEpoch());
            env.AddFunc("Navex.Nav.IsReady", _ => isReady());
            env.AddFunc("Navex.Nav.IsGroundReady", _ => isGroundReady());
            env.AddFunc("Navex.Nav.IsFlightReady", _ => isFlightReady());
            env.AddFunc("Navex.Query.Ground.NearestPoint", a =>
            {
                capturedHalf = (System.Numerics.Vector3)a![1]!;
                return (System.Numerics.Vector3?)snapped;
            });
            env.AddFunc("Navex.Plan.Create", a =>
            {
                var id = ++nextPlan;
                plans[id] = (1, -1, 0, 0, -1, (System.Numerics.Vector3)a![1]!, new List<System.Numerics.Vector3>());
                return id;
            });
            env.AddFunc("Navex.Plan.Cancel", a =>
            {
                canceledPlans.Add((ulong)a![0]!);
                return true;
            });
            env.AddFunc("Navex.Plan.GetInfo", a =>
            {
                var id = (ulong)a![0]!;
                return plans.TryGetValue(id, out var info)
                    ? info
                    : (0, -1, 0, 0, -1, (System.Numerics.Vector3?)null, new List<System.Numerics.Vector3>());
            });
            env.AddAction("Navex.Plan.Release", a => releasedPlans.Add((ulong)a![0]!));
            env.AddFunc("Navex.Move.Execute", a =>
            {
                var id = (ulong)a![0]!;
                if (!plans.TryGetValue(id, out var info) || info.State != 2) return false;
                plans[id] = (3, 1, 0, info.Waypoints.Count, 0, info.Destination, info.Waypoints);
                setCurrentPlan(id);
                return true;
            });
            env.AddFunc("Navex.Move.To", a =>
            {
                var d = (System.Numerics.Vector3)a![0]!;
                var m = (int)a[1]!;
                var t = (float)a[2]!;
                moves.Add((d, m, t));
                if (m == 2 && !isFlightReady()) return 0UL;
                var id = ++nextPlan;
                setCurrentPlan(id);
                return id;
            });
            env.AddFunc("Navex.Move.CurrentPlanID", _ => getCurrentPlan());
            env.AddAction("Navex.Move.Stop", _ => setCurrentPlan(0UL));
            return env;
        }

        FakeIpcEnv MakeVnavEnv(Func<bool> isReady, Func<bool> isRunning, Action<bool> setRunning,
            Func<bool> isPending, Func<List<System.Numerics.Vector3>> getWaypoints,
            Action<List<System.Numerics.Vector3>> setWaypoints,
            List<(System.Numerics.Vector3 Dest, bool Fly)> pathfindCalls,
            bool stopAsAction = true)
        {
            var env = new FakeIpcEnv();
            env.AddFunc("vnavmesh.Nav.IsReady", _ => isReady());
            env.AddFunc("vnavmesh.Query.Mesh.PointOnFloor", _ => (System.Numerics.Vector3?)snapped);
            env.AddFunc("vnavmesh.SimpleMove.PathfindAndMoveTo", a =>
            {
                pathfindCalls.Add(((System.Numerics.Vector3)a![0]!, (bool)a[1]!));
                setRunning(true);
                return true;
            });
            env.AddFunc("vnavmesh.Nav.PathfindCancelable", _ => Task.FromResult(new List<System.Numerics.Vector3>(wp)));
            env.AddAction("vnavmesh.Path.MoveTo", a =>
            {
                setWaypoints(new List<System.Numerics.Vector3>((List<System.Numerics.Vector3>)a![0]!));
                setRunning(true);
            });
            if (stopAsAction)
                env.AddAction("vnavmesh.Path.Stop", _ => { setRunning(false); setWaypoints(new List<System.Numerics.Vector3>()); });
            else
                env.AddFunc("vnavmesh.Path.Stop", _ => { setRunning(false); setWaypoints(new List<System.Numerics.Vector3>()); return true; });
            env.AddFunc("vnavmesh.Path.IsRunning", _ => isRunning());
            env.AddFunc("vnavmesh.SimpleMove.PathfindInProgress", _ => isPending());
            env.AddFunc("vnavmesh.Path.ListWaypoints", _ => getWaypoints());
            return env;
        }

        // 1. Navex only
        {
            bool navReady = false, navGroundReady = true, navFlightReady = false;
            long epoch = 1;
            ulong currentPlan = 0;
            var plans = new Dictionary<ulong, (int, int, int, int, int, System.Numerics.Vector3?, List<System.Numerics.Vector3>)>();
            var canceled = new List<ulong>();
            var released = new List<ulong>();
            var env = MakeNavexEnv(() => navReady, () => navGroundReady, () => navFlightReady, () => epoch,
                () => currentPlan, id => currentPlan = id, plans, canceled, released, out var halfExt, out var moveCalls);

            var bridge = NewBridge(env);
            var floored = (System.Numerics.Vector3?)InvokeMethod(bridge, "TryPointOnFloor", raw);
            Check("Navex TryPointOnFloor queries ground nearest point with (4,5,4) half-extents",
                floored == snapped && halfExt() == new System.Numerics.Vector3(4f, 5f, 4f));

            var groundStart = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("Navex StartPathfind(ground) succeeds when only IsGroundReady is true and uses mode 1",
                Equals(Prop(groundStart, "Started"), true) &&
                Equals(Prop(groundStart, "Provider"), "navex") &&
                Prop(groundStart, "PlanId") is ulong gid && gid > 0UL &&
                moveCalls.Count == 1 && moveCalls[0].Mode == 1);

            var stopped = InvokeMethod(bridge, "TryStop");
            Check("Navex TryStop invokes Navex.Move.Stop and reports stopped via CurrentPlanID",
                Equals(Prop(stopped, "Available"), true) &&
                Equals(Prop(stopped, "Provider"), "navex") &&
                Equals(Prop(stopped, "IpcName"), "Navex.Move.Stop") &&
                Equals(Prop(stopped, "Mode"), "action") &&
                Equals(Prop(stopped, "PathRunningAfter"), false));

            var flightBlocked = InvokeMethod(bridge, "StartPathfind", dest, true);
            Check("Navex StartPathfind(flight) returns navex_not_ready when IsReady is false",
                Equals(Prop(flightBlocked, "Started"), false) &&
                Equals(Prop(flightBlocked, "Reason"), "navex_not_ready") &&
                Equals(Prop(flightBlocked, "Provider"), "navex"));

            navReady = true;
            navFlightReady = true;
            var flightStart = InvokeMethod(bridge, "StartPathfind", dest, true);
            Check("Navex StartPathfind(flight) succeeds when IsReady is true and uses Hybrid mode 0",
                Equals(Prop(flightStart, "Started"), true) &&
                Equals(Prop(flightStart, "Provider"), "navex") &&
                moveCalls[^1].Mode == 0);
            currentPlan = 0;

            env.FuncHandlers["Navex.Move.To"] = _ => 0UL;
            var refused = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("Navex StartPathfind reports pathfind_start_failed when Move.To returns 0",
                Equals(Prop(refused, "Started"), false) && Equals(Prop(refused, "Reason"), "pathfind_start_failed"));

            // OwnedNavPath: Planning -> Ready -> Start -> FollowingOwnedPath -> Finish (stopped)
            var owned = NewOwned(env);
            Check("OwnedNavPath selects Navex provider", Equals(Prop(owned, "Provider"), "navex"));
            var planTask = (Task<List<System.Numerics.Vector3>>)owned.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(owned, new object[] { raw, dest, modeGround, System.Threading.CancellationToken.None })!;
            var createdId = plans.Keys.Max();
            plans[createdId] = (2, 1, 0, wp.Count, 0, dest, new List<System.Numerics.Vector3>(wp));
            var resultPath = await planTask.ConfigureAwait(false);
            Check("Navex OwnedNavPath.Plan polls Planning -> Ready and returns waypoints", resultPath.Count == 2 && resultPath[^1] == dest);
            owned.GetType().GetMethod("Start")!.Invoke(owned, new object[] { resultPath, false });
            Check("Navex OwnedNavPath.FollowingOwnedPath is true while executing own Moving plan",
                Equals(InvokeMethod(owned, "FollowingOwnedPath"), true));
            currentPlan = createdId + 99;
            Check("Navex OwnedNavPath.FollowingOwnedPath is false when another plan ID is active",
                Equals(InvokeMethod(owned, "FollowingOwnedPath"), false));
            var untouched = (string)InvokeMethod(owned, "Finish");
            Check("Navex OwnedNavPath.Finish leaves another active plan untouched and releases own plan",
                untouched == "other_path_left_untouched" && currentPlan == createdId + 99 && released.Contains(createdId));

            currentPlan = 0;
            var owned2 = NewOwned(env);
            var planTask2 = (Task<List<System.Numerics.Vector3>>)owned2.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(owned2, new object[] { raw, dest, modeHybrid, System.Threading.CancellationToken.None })!;
            var pid2 = plans.Keys.Max();
            plans[pid2] = (2, 1, 0, wp.Count, 0, dest, new List<System.Numerics.Vector3>(wp));
            var path2 = await planTask2.ConfigureAwait(false);
            owned2.GetType().GetMethod("Start")!.Invoke(owned2, new object[] { path2, true });
            var stopRes = (string)InvokeMethod(owned2, "Finish");
            Check("Navex OwnedNavPath.Finish stops and releases own active plan",
                stopRes == "stopped" && currentPlan == 0 && released.Contains(pid2));

            // Finish when inactive
            var ownedInactive = NewOwned(env);
            var planTaskInact = (Task<List<System.Numerics.Vector3>>)ownedInactive.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(ownedInactive, new object[] { raw, dest, modeGround, System.Threading.CancellationToken.None })!;
            var pidInact = plans.Keys.Max();
            plans[pidInact] = (2, 1, 0, wp.Count, 0, dest, new List<System.Numerics.Vector3>(wp));
            var pathInact = await planTaskInact.ConfigureAwait(false);
            ownedInactive.GetType().GetMethod("Start")!.Invoke(ownedInactive, new object[] { pathInact, false });
            currentPlan = 0;
            Check("Navex OwnedNavPath.Finish returns inactive when already stopped and releases plan",
                (string)InvokeMethod(ownedInactive, "Finish") == "inactive" && released.Contains(pidInact));

            // Cancel during Plan
            var ownedCancel = NewOwned(env);
            using var cts = new System.Threading.CancellationTokenSource();
            var cancelTask = (Task<List<System.Numerics.Vector3>>)ownedCancel.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(ownedCancel, new object[] { raw, dest, modeGround, cts.Token })!;
            var pidCancel = plans.Keys.Max();
            cts.Cancel();
            var threwCancel = false;
            try { await cancelTask.ConfigureAwait(false); } catch (OperationCanceledException) { threwCancel = true; }
            Check("Navex OwnedNavPath.Plan cancels and releases plan on cancellation",
                threwCancel && canceled.Contains(pidCancel) && released.Contains(pidCancel));

            // PlanFailed (8)
            var ownedFail = NewOwned(env);
            var failTask = (Task<List<System.Numerics.Vector3>>)ownedFail.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(ownedFail, new object[] { raw, dest, modeGround, System.Threading.CancellationToken.None })!;
            var pidFail = plans.Keys.Max();
            plans[pidFail] = (8, 0, 0, 0, -1, dest, new List<System.Numerics.Vector3>());
            var failPath = await failTask.ConfigureAwait(false);
            Check("Navex OwnedNavPath.Plan releases plan and returns empty list on PlanFailed",
                failPath.Count == 0 && released.Contains(pidFail));

            // Session epoch change
            var ownedEpoch = NewOwned(env);
            var epochTask = (Task<List<System.Numerics.Vector3>>)ownedEpoch.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(ownedEpoch, new object[] { raw, dest, modeGround, System.Threading.CancellationToken.None })!;
            var pidEpoch = plans.Keys.Max();
            epoch++;
            var epochPath = await epochTask.ConfigureAwait(false);
            Check("Navex OwnedNavPath.Plan releases plan and returns empty list on session epoch change",
                epochPath.Count == 0 && released.Contains(pidEpoch));

            // ReleaseUnstarted
            var ownedUnstarted = NewOwned(env);
            var unstartedTask = (Task<List<System.Numerics.Vector3>>)ownedUnstarted.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), planModeType, typeof(System.Threading.CancellationToken) })!
                .Invoke(ownedUnstarted, new object[] { raw, dest, modeGround, System.Threading.CancellationToken.None })!;
            var pidUnstarted = plans.Keys.Max();
            plans[pidUnstarted] = (2, 1, 0, wp.Count, 0, dest, new List<System.Numerics.Vector3>(wp));
            await unstartedTask.ConfigureAwait(false);
            InvokeMethod(ownedUnstarted, "ReleaseUnstarted");
            Check("Navex OwnedNavPath.ReleaseUnstarted cancels and releases unstarted plan",
                canceled.Contains(pidUnstarted) && released.Contains(pidUnstarted));
        }

        // 2. vnavmesh only
        {
            bool vReady = true, vRunning = false, vPending = false;
            var vWaypoints = new List<System.Numerics.Vector3>();
            var vCalls = new List<(System.Numerics.Vector3, bool)>();
            var env = MakeVnavEnv(() => vReady, () => vRunning, v => vRunning = v, () => vPending,
                () => vWaypoints, w => vWaypoints = w, vCalls);
            var bridge = NewBridge(env);
            var start = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("vnavmesh-only StartPathfind keeps working and reports provider vnavmesh",
                Equals(Prop(start, "Started"), true) && Equals(Prop(start, "Provider"), "vnavmesh") && vCalls.Count == 1);
            var stop = InvokeMethod(bridge, "TryStop");
            Check("vnavmesh-only TryStop invokes vnavmesh.Path.Stop and reports stopped",
                Equals(Prop(stop, "Available"), true) && Equals(Prop(stop, "Provider"), "vnavmesh") && Equals(Prop(stop, "PathRunningAfter"), false));
            var owned = NewOwned(env);
            Check("OwnedNavPath selects vnavmesh when only vnavmesh is present", Equals(Prop(owned, "Provider"), "vnavmesh"));
            var vPath = await ((Task<List<System.Numerics.Vector3>>)owned.GetType()
                .GetMethod("Plan", new[] { typeof(System.Numerics.Vector3), typeof(System.Numerics.Vector3), typeof(bool), typeof(System.Threading.CancellationToken) })!
                .Invoke(owned, new object[] { raw, dest, false, System.Threading.CancellationToken.None })!).ConfigureAwait(false);
            owned.GetType().GetMethod("Start")!.Invoke(owned, new object[] { vPath, false });
            Check("vnavmesh OwnedNavPath follows and stops own path",
                Equals(InvokeMethod(owned, "FollowingOwnedPath"), true) && (string)InvokeMethod(owned, "Finish") == "stopped");
        }

        // 3. Both Navex and vnavmesh loaded
        {
            bool navReady = true, vReady = true, vRunning = false, vPending = false;
            long epoch = 1;
            ulong currentPlan = 0;
            var plans = new Dictionary<ulong, (int, int, int, int, int, System.Numerics.Vector3?, List<System.Numerics.Vector3>)>();
            var canceled = new List<ulong>();
            var released = new List<ulong>();
            var vWaypoints = new List<System.Numerics.Vector3>();
            var vCalls = new List<(System.Numerics.Vector3, bool)>();
            var both = MakeNavexEnv(() => navReady, () => navReady, () => navReady, () => epoch,
                () => currentPlan, id => currentPlan = id, plans, canceled, released, out _, out var moveCalls);
            // Merge vnavmesh gates into same env
            both.AddFunc("vnavmesh.Nav.IsReady", _ => vReady);
            both.AddFunc("vnavmesh.Query.Mesh.PointOnFloor", _ => (System.Numerics.Vector3?)snapped);
            both.AddFunc("vnavmesh.SimpleMove.PathfindAndMoveTo", a => { vCalls.Add(((System.Numerics.Vector3)a![0]!, (bool)a[1]!)); vRunning = true; return true; });
            both.AddFunc("vnavmesh.Nav.PathfindCancelable", _ => Task.FromResult(new List<System.Numerics.Vector3>(wp)));
            both.AddAction("vnavmesh.Path.MoveTo", a => { vWaypoints = new List<System.Numerics.Vector3>((List<System.Numerics.Vector3>)a![0]!); vRunning = true; });
            both.AddAction("vnavmesh.Path.Stop", _ => { vRunning = false; vWaypoints.Clear(); });
            both.AddFunc("vnavmesh.Path.IsRunning", _ => vRunning);
            both.AddFunc("vnavmesh.SimpleMove.PathfindInProgress", _ => vPending);
            both.AddFunc("vnavmesh.Path.ListWaypoints", _ => vWaypoints);

            var bridge = NewBridge(both);
            var prefer = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("dual-loaded StartPathfind prefers Navex when Navex is ready",
                Equals(Prop(prefer, "Provider"), "navex") && moveCalls.Count == 1 && vCalls.Count == 0);
            currentPlan = 0;

            navReady = false;
            var fallback = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("dual-loaded StartPathfind falls back to vnavmesh when Navex is not ready",
                Equals(Prop(fallback, "Provider"), "vnavmesh") && vCalls.Count == 1);

            // Stop only vnavmesh when only vnavmesh is running
            both.Calls.Clear();
            var stopV = InvokeMethod(bridge, "TryStop");
            Check("dual-loaded TryStop stops only vnavmesh when only vnavmesh is running",
                Equals(Prop(stopV, "Provider"), "vnavmesh") && !both.Calls.Contains("action:Navex.Move.Stop"));

            // Stop only Navex when only Navex is running
            currentPlan = 42;
            vRunning = false;
            both.Calls.Clear();
            var stopN = InvokeMethod(bridge, "TryStop");
            Check("dual-loaded TryStop stops only Navex when only Navex is running",
                Equals(Prop(stopN, "Provider"), "navex") && !both.Calls.Contains("action:vnavmesh.Path.Stop"));

            // Stop both when both are running
            currentPlan = 43;
            vRunning = true;
            both.Calls.Clear();
            var stopBoth = InvokeMethod(bridge, "TryStop");
            Check("dual-loaded TryStop stops both providers when both are running",
                Equals(Prop(stopBoth, "Provider"), "navex+vnavmesh") &&
                both.Calls.Contains("action:Navex.Move.Stop") &&
                both.Calls.Contains("action:vnavmesh.Path.Stop") &&
                Equals(Prop(stopBoth, "PathRunningAfter"), false));

            // Cross-provider idle guard
            navReady = true;
            vRunning = true;
            currentPlan = 0;
            var ownedCross = NewOwned(both);
            var blocked = false;
            try { InvokeMethod(ownedCross, "RequireIdle"); }
            catch (TargetInvocationException ex) when (ex.InnerException?.GetType().Name == "ToolException") { blocked = true; }
            Check("dual-loaded OwnedNavPath.RequireIdle refuses when the other plugin is moving", blocked);
        }

        // 4. Neither loaded
        {
            var empty = new FakeIpcEnv();
            var bridge = NewBridge(empty);
            var missing = InvokeMethod(bridge, "StartPathfind", dest, false);
            Check("no-provider StartPathfind returns nav_ipc_missing",
                Equals(Prop(missing, "Started"), false) && Equals(Prop(missing, "Reason"), "nav_ipc_missing"));
            var missingStop = InvokeMethod(bridge, "TryStop");
            Check("no-provider TryStop returns nav_stop_ipc_missing",
                Equals(Prop(missingStop, "Available"), false) && Equals(Prop(missingStop, "Reason"), "nav_stop_ipc_missing"));
            var ownedThrew = false;
            try { NewOwned(empty); }
            catch (TargetInvocationException ex) when (ex.InnerException?.GetType().Name == "ToolException") { ownedThrew = true; }
            Check("no-provider OwnedNavPath throws ToolException", ownedThrew);
        }
    }

    private static async Task<int> Main(string[] args)
    {
        Console.WriteLine("PluginLoadTest - runs the shipped Plugin constructor out of game");
        Console.WriteLine();

        var repoRoot = FindRepoRoot();
        if (repoRoot is null)
        {
            Console.WriteLine("  [FAIL] could not locate the repository root (no src\\DalamudMCP found above the test binary)");
            return 1;
        }

        var pluginDll = args.Length > 0 ? Path.GetFullPath(args[0])
            : Path.Combine(repoRoot, "src", "DalamudMCP", "bin", "x64", "Debug", "DalamudMCP.dll");
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var devDir = new[]
        {
            Environment.GetEnvironmentVariable("DALAMUD_HOME"),
            Path.Combine(appData, "XIVLauncherCN", "addon", "Hooks", "dev"),
            Path.Combine(appData, "XIVLauncher", "addon", "Hooks", "dev"),
        }.FirstOrDefault(d => !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "Dalamud.dll")))
        ?? Path.Combine(appData, "XIVLauncher", "addon", "Hooks", "dev");

        Console.WriteLine($"  repo    : {repoRoot}");
        Console.WriteLine($"  plugin  : {pluginDll}");
        Console.WriteLine($"  dalamud : {devDir}");
        Console.WriteLine();

        // The plugin references Dalamud with Private=false, so Dalamud.dll is not next to
        // it. Without this hook the plugin type would fail to load with a
        // FileNotFoundException on Dalamud before any check could run.
        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
        {
            var simple = new AssemblyName(eventArgs.Name).Name;
            if (simple is null) return null;
            var candidate = Path.Combine(devDir, simple + ".dll");
            return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        };

        var dalamudPath = Path.Combine(devDir, "Dalamud.dll");
        Check("Dalamud.dll is present", File.Exists(dalamudPath), dalamudPath);
        Check("plugin assembly has been built", File.Exists(pluginDll), pluginDll);
        if (!File.Exists(dalamudPath) || !File.Exists(pluginDll)) return 1;

        var dalamud = Assembly.LoadFrom(dalamudPath);
        var pluginAssembly = Assembly.LoadFrom(pluginDll);

        // ---------------------------------------------------------- type shape
        var pluginType = pluginAssembly.GetType("DalamudMCP.Plugin");
        Check("DalamudMCP.Plugin type is present", pluginType is not null);
        if (pluginType is null) return 1;

        Check("Plugin type is public", pluginType.IsPublic, pluginType.Attributes.ToString());
        Check("Plugin type is sealed and not abstract", pluginType.IsSealed && !pluginType.IsAbstract);

        var pluginInterface = dalamud.GetType("Dalamud.Plugin.IDalamudPlugin");
        Check("Plugin implements Dalamud's IDalamudPlugin", pluginInterface is not null && pluginInterface.IsAssignableFrom(pluginType));
        Check("Plugin implements IDisposable", typeof(IDisposable).IsAssignableFrom(pluginType));

        var ctors = pluginType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Check("Plugin exposes exactly one public constructor", ctors.Length == 1, $"found {ctors.Length}");
        if (ctors.Length != 1) return 1;

        var parameters = ctors[0].GetParameters();
        Check("plugin has no hard Harmony assembly dependency", pluginAssembly.GetReferencedAssemblies().All(a => a.Name != "0Harmony"));
        Check("constructor takes 24 services", parameters.Length == 24, $"found {parameters.Length}");
        Check("plugin no longer injects game texture readback",
            !parameters.Any(p => p.ParameterType.Name == "ITextureReadbackProvider"));
        var captureWorker = Path.Combine(Path.GetDirectoryName(pluginDll)!, "dalamud-mcp-capture.exe");
        using (var digest = pluginAssembly.GetManifestResourceStream("DalamudMCP.WindowCapture.sha256"))
        using (var worker = File.Exists(captureWorker) ? File.OpenRead(captureWorker) : null)
        {
            using var reader = digest is not null ? new StreamReader(digest) : null;
            Check("bundled capture worker matches the hash in the plugin DLL", reader is not null && worker is not null &&
                reader.ReadToEnd().Trim() == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(worker)));
        }

        var nonInterfaces = parameters.Where(p => !p.ParameterType.IsInterface).Select(p => p.ParameterType.Name).ToArray();
        Check("every constructor parameter is an interface", nonInterfaces.Length == 0, string.Join(", ", nonInterfaces));

        var foreign = parameters
            .Where(p => !(p.ParameterType.Namespace ?? string.Empty).StartsWith("Dalamud", StringComparison.Ordinal))
            .Select(p => p.ParameterType.FullName ?? p.ParameterType.Name)
            .ToArray();
        Check("every constructor parameter is a Dalamud type", foreign.Length == 0, string.Join(", ", foreign));

        // -------------------------------------------------- service synthesis
        var port = ReserveFreePort();
        Console.WriteLine($"  port    : {port}");
        Console.WriteLine();

        var configType = pluginAssembly.GetType("DalamudMCP.Configuration");
        Check("DalamudMCP.Configuration type is present", configType is not null);
        if (configType is null) return 1;

        // IPluginConfiguration lives in Dalamud.Configuration (not Dalamud.Plugin, which
        // is where IDalamudPluginInterface lives). Resolve by name and fall back to a scan
        // so a future Dalamud that moves the type still gets an honest answer instead of
        // a false failure.
        var pluginConfigType = ResolveType(dalamud, "Dalamud.Configuration.IPluginConfiguration", "IPluginConfiguration");
        Check("Dalamud's IPluginConfiguration type was found", pluginConfigType is not null);
        Check("Configuration implements Dalamud's IPluginConfiguration",
            pluginConfigType is not null && pluginConfigType.IsAssignableFrom(configType),
            pluginConfigType?.FullName ?? "(type not found)");

        var config = Activator.CreateInstance(configType)!;
        Check("new configurations enable per-load network update checks", Equals(Prop(config, "CheckNetworkUpdatesOnLoad"), true));
        // Keep constructor smoke tests offline; fake HTTP lifecycle checks cover startup behavior separately.
        Set(config, "CheckNetworkUpdatesOnLoad", false);
        Check("new configurations default to all combat actors", Equals(Prop(config, "CombatRecordingScope"), "all"));
        Set(config, "CombatRecordingScope", "local");
        Invoke(config, "Sanitize");
        Check("existing explicit local scope survives config sanitization", Equals(Prop(config, "CombatRecordingScope"), "local"));
        Set(config, "CombatRecordingScope", "invalid");
        Invoke(config, "Sanitize");
        Check("invalid combat scope falls back to all", Equals(Prop(config, "CombatRecordingScope"), "all"));
        Check("new configurations default to compact tool exposure", Equals(Prop(config, "ToolExposureMode"), "compact"));
        Check("new configurations start with empty EnabledToolsets", (Prop(config, "EnabledToolsets") as ICollection)?.Count == 0);
        Set(config, "ToolExposureMode", "bogus");
        var rawToolsets = Prop(config, "EnabledToolsets") as IList;
        rawToolsets!.Add("core");
        rawToolsets.Add("NETWORK");
        rawToolsets.Add("network");
        rawToolsets.Add("invalid_ts");
        Invoke(config, "Sanitize");
        var cleanedToolsets = (Prop(config, "EnabledToolsets") as IEnumerable)!.Cast<object>().Select(x => x.ToString()).ToList();
        Check("invalid ToolExposureMode falls back to compact and EnabledToolsets keeps unique optional ids",
            Equals(Prop(config, "ToolExposureMode"), "compact") &&
            cleanedToolsets.Count == 1 && cleanedToolsets[0] == "network",
            $"mode={Prop(config, "ToolExposureMode")} toolsets={string.Join(",", cleanedToolsets)}");
        cleanedToolsets.Clear();
        (Prop(config, "EnabledToolsets") as IList)!.Clear();
        Set(config, "Port", port);
        Set(config, "Enabled", true);
        Set(config, "AutoStart", true);
        // Turned on BEFORE the plugin is constructed, so the live protocol checks below also
        // prove that Plugin.StartServer forwards this setting to the server it builds.
        Set(config, "LogRequests", true);
        // Mutating tools on, so tools/list exposes the full tool set over the real socket and
        // the sweep can exercise open_addon/close_addon/click_addon_element's argument validation.
        Set(config, "AllowMutatingTools", true);

        var log = new List<string>();
        var commandsAdded = new List<string>();
        var commandsRemoved = new List<string>();
        var commandInfos = new Dictionary<string, object>(StringComparer.Ordinal);
        var chatMessages = new List<string>();
        var savedConfigs = new List<object>();
        var uiSubscriptions = new List<string>();

        // The ctor reads UiBuilder twice (Draw += and OpenConfigUi +=), so the same proxy
        // must come back both times or the remove-vs-add pairing on Dispose is meaningless.
        object? uiBuilder = null;
        var frameworkUpdates = new List<Delegate>();
        object? exposedFixture = null;
        var uiOpenRequests = 0;
        object? CountUiOpen() { uiOpenRequests++; return null; }

        var gameObjectType = dalamud.GetType("Dalamud.Game.ClientState.Objects.Types.IGameObject", true)!;
        var seStringType = dalamud.GetType("Dalamud.Game.Text.SeStringHandling.SeString", true)!;
        var previewName = seStringType.GetMethod("op_Implicit", new[] { typeof(string) })!
            .Invoke(null, new object[] { "Character Preview" });
        const uint previewEntityId = 123;
        const ulong previewObjectId = 4294967419;
        var preview = Proxy(gameObjectType, (m, _) => m.Name switch
        {
            "get_Name" => previewName,
            "get_ObjectKind" => Enum.Parse(m.ReturnType, "Pc"),
            "get_EntityId" => previewEntityId,
            "get_GameObjectId" => previewObjectId,
            _ => Default(m.ReturnType), // Dalamud IsValid() returns false when the player is unloaded.
        });
        var objectSlots = Array.CreateInstance(gameObjectType, 1);
        objectSlots.SetValue(preview, 0);
        var enumerateObjects = typeof(IEnumerable<>).MakeGenericType(gameObjectType).GetMethod("GetEnumerator")!;

        object? Handler(MethodInfo method, object?[]? args)
        {
            var name = method.Name;
            var logSuffix = DescribeArguments(args);

            switch (name)
            {
                case "GetPluginConfig":
                    return config;

                case "SavePluginConfig":
                    if (args is { Length: > 0 }) savedConfigs.Add(args[0]!);
                    return null;

                case "get_UiBuilder":
                    return uiBuilder ??= Proxy(
                        method.ReturnType,
                        (m, a) => UiHandler(m, a));

                case "get_InstalledPlugins":
                    var exposedType = method.ReturnType.GetGenericArguments()[0];
                    exposedFixture ??= Proxy(exposedType, (m, a) => m.Name switch
                    {
                        "get_Name" or "get_InternalName" => "RuntimeDiscoveryFixture",
                        "get_IsLoaded" or "get_HasMainUi" => true,
                        "OpenMainUi" => CountUiOpen(),
                        _ => Default(m.ReturnType),
                    });
                    var exposedArray = Array.CreateInstance(exposedType, 1);
                    exposedArray.SetValue(exposedFixture, 0);
                    return exposedArray;

                case "Information":
                case "Debug":
                case "Error":
                case "Warning":
                case "Fatal":
                case "Verbose":
                    log.Add($"{name}: {logSuffix}");
                    return null;

                case "get_IsFrameworkUnloading":
                    return false;

                case "get_IsInFrameworkUpdateThread":
                    // The proxy runs the delegate inline on the calling thread, so this is true.
                    return true;

                case "get_LastUpdate":
                    return DateTime.UtcNow;

                case "get_UpdateDelta":
                    return TimeSpan.FromMilliseconds(16);

                case "add_Update":
                    if (args?[0] is Delegate addedUpdate) frameworkUpdates.Add(addedUpdate);
                    return null;
                case "remove_Update":
                    if (args?[0] is Delegate removedUpdate) frameworkUpdates.Remove(removedUpdate);
                    return null;

                case "RunOnFrameworkThread":
                    return RunInline(method, args);

                case "GetEnumerator" when method == enumerateObjects:
                    return enumerateObjects.Invoke(objectSlots, null);

                case "SearchByEntityId":
                    return Equals(args?[0], previewEntityId) ? preview : null;

                case "SearchById":
                    return Equals(args?[0], previewObjectId) ? preview : null;

                case "get_Commands":
                    var runtimeCommands = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(
                        typeof(string), method.ReturnType.GetGenericArguments()[1]))!;
                    foreach (var pair in commandInfos) runtimeCommands.Add(pair.Key, pair.Value);
                    return Activator.CreateInstance(method.ReturnType, new object[] { runtimeCommands });

                case "AddHandler":
                    if (args is { Length: > 0 } && args[0] is string command)
                    {
                        commandsAdded.Add(command);
                        // Keep the CommandInfo so the chat command can actually be RUN below.
                        // "the command was registered" says nothing about whether its body works,
                        // and the chat command is the only control surface a user has for
                        // start/stop/port without editing files.
                        if (args.Length > 1 && args[1] is not null) commandInfos[command] = args[1]!;
                    }

                    return true;

                case "RemoveHandler":
                    if (args is { Length: > 0 } && args[0] is string removed) commandsRemoved.Add(removed);
                    return true;

                case "Print":
                    // IChatGui.Print(string message, string messageTag = null, ushort? tagColor = null).
                    // Recorded so the command's own feedback can be asserted on: a command that runs
                    // but prints nothing leaves the user unable to tell success from failure.
                    if (args is { Length: > 0 } && args[0] is string printed) chatMessages.Add(printed);
                    return null;
            }

            return Default(method.ReturnType);
        }

        object? UiHandler(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "add_Draw":
                case "add_OpenConfigUi":
                case "remove_Draw":
                case "remove_OpenConfigUi":
                    uiSubscriptions.Add(method.Name);
                    return null;
            }

            return Default(method.ReturnType);
        }

        var services = new object[parameters.Length];
        var dataManagerType = dalamud.GetType("Dalamud.Plugin.Services.IDataManager");
        var sqpack = RealDataManager.FindSqpack();
        var realDataManager = dataManagerType is null ? null : RealDataManager.TryCreate(dalamud, sqpack);
        var usedRealDataManager = false;

        for (var i = 0; i < parameters.Length; i++)
        {
            var type = parameters[i].ParameterType;

            // The data manager gets the REAL sqpack-backed implementation when one could be
            // built, because DispatchProxy cannot relay its F-bounded generic - see
            // RealDataManager.cs for the proof. Everything else stays inert.
            if (type == dataManagerType && realDataManager?.Instance is not null)
            {
                services[i] = realDataManager.Instance;
                usedRealDataManager = true;
                continue;
            }

            services[i] = Proxy(type, Handler);
        }

        Check("all constructor services were synthesized", services.All(s => s is not null));

        if (sqpack is null)
        {
            Console.WriteLine("  [note] no sqpack directory was found, so the data manager stays inert");
            Console.WriteLine("         (set DALAMUD_MCP_SQPACK to point at one)");
        }
        else if (usedRealDataManager)
        {
            Console.WriteLine($"  [note] data manager is REAL, reading {sqpack}");
            Console.WriteLine($"  [note] Item row 1 read through the emitted manager: {realDataManager!.ProbeItemName}");
        }
        else
        {
            Console.WriteLine($"  [note] a sqpack directory was found at {sqpack} but the real data manager");
            Console.WriteLine($"         could not be built, so it stays inert: {realDataManager?.Detail}");
        }
        Console.WriteLine();

        // -------------------------------------------------------- construction
        object? plugin = null;
        try
        {
            plugin = ctors[0].Invoke(services);
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            Console.WriteLine();
            Console.WriteLine($"  [FATAL] the Plugin constructor threw: {inner.GetType().FullName}: {inner.Message}");
            Console.WriteLine(inner.StackTrace);
            Console.WriteLine();
            failures++;
            checks++;
            return 1;
        }

        Check("Plugin constructor completed without throwing", plugin is not null);
        if (plugin is null) return 1;
        Check("background combat capture is enabled by default", Equals(Prop(config, "BackgroundCombatRecording"), true));
        Check("background combat watcher subscribes during plugin load", frameworkUpdates.Any(d => d.Method.Name == "Watch" && d.Method.DeclaringType?.Name == "CombatRecorder"));
        Check("holdings observer subscribes during plugin load", frameworkUpdates.Any(d => d.Method.Name == "OnUpdate" && d.Method.DeclaringType?.Name == "ItemHoldingsTools"));
        var recorderInstance = pluginType.GetField("combatRecorder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugin)!;
        var deadlineField = recorderInstance.GetType().GetField("deadline", BindingFlags.Instance | BindingFlags.NonPublic)!;
        deadlineField.SetValue(recorderInstance, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1);
        Set(config, "AllowMutatingTools", false);
        var watch = frameworkUpdates.Single(d => d.Method.Name == "Watch" && d.Method.DeclaringType?.Name == "CombatRecorder");
        watch.DynamicInvoke(services[Array.FindIndex(parameters, p => p.ParameterType.Name == "IFramework")]);
        Check("timed capture expires even while the mutation gate is closed", Equals(Prop(config, "BackgroundCombatRecording"), false));
        Set(config, "BackgroundCombatRecording", true);
        Set(config, "AllowMutatingTools", true);
        deadlineField.SetValue(recorderInstance, 0L);

        // ---------------------------------------------------------- config load
        var loadedConfig = Prop(plugin, "Config");
        Check("Config is the instance handed back by GetPluginConfig", ReferenceEquals(loadedConfig, config));
        Check("configured port survived the load", Equals(Prop(loadedConfig!, "Port"), port), $"Port={Prop(loadedConfig!, "Port")}");

        // ------------------------------------------------------ tool registry
        var registry = Prop(plugin, "Registry");
        Check("Registry is present", registry is not null);
        CheckTravelWorkflow(plugin.GetType().Assembly);
        await CheckNavigationProviders(dalamud, plugin.GetType().Assembly).ConfigureAwait(false);

        var tools = registry is null ? null : Prop(registry, "Tools") as IEnumerable;
        var toolNames = tools is null
            ? new List<string>()
            : tools.Cast<object>().Select(t => Prop(t, "Name") as string ?? string.Empty).ToList();

        Check($"all {ExpectedTools} tools were registered", toolNames.Count == ExpectedTools, $"found {toolNames.Count}");
        Check("tool names are unique", toolNames.Distinct(StringComparer.Ordinal).Count() == toolNames.Count);
        Check("registry exposes get_conditions", toolNames.Contains("get_conditions"));
        Check("registry exposes read_memory", toolNames.Contains("read_memory"));
        Check("registry exposes query_events", toolNames.Contains("query_events"));
        Check("registry exposes call_plugin_ipc", toolNames.Contains("call_plugin_ipc"));
        foreach (var name in new[] { "add_plugin_repository", "remove_plugin_repository", "set_plugin_repository_enabled", "refresh_plugin_repositories", "install_plugin", "uninstall_plugin",
            "move_and_wait", "reload_dev_plugin", "execute_action", "set_dev_plugin_settings", "unload_dev_plugin", "remove_dev_plugin", "disable_repository_plugin", "move_inventory_item_to_armoury", "invoke_addon_action",
            "reset_striking_dummy_enmity", "move_local_clients_and_wait" })
            Check(name + " is classified as mutating", Equals(Prop(tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), name)), "Mutating"), true));
        foreach (var name in new[] { "list_plugin_repositories", "list_available_plugins", "get_plugin_operation",
            "get_combat_snapshot", "sample_combat_frames", "analyze_combat_recording", "combat_recording_wait", "list_dev_plugins", "get_armoury_inventory", "read_addon_model", "list_addon_actions",
            "convert_map_coordinates", "get_map_flags", "find_nearest_aetheryte", "get_character_tethers", "get_item_stat_breakdown", "list_local_clients" })
            Check(name + " is read-only", Equals(Prop(tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), name)), "Mutating"), false));
        var holdingsTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "search_item_holdings"));
        Check("item holdings query is read-only", Equals(Prop(holdingsTool, "Mutating"), false));
        var textTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "set_addon_text_input"));
        Check("native text editing is classified as mutating", Equals(Prop(textTool, "Mutating"), true));
        var contextTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "open_addon_context_menu"));
        Check("native context-menu opening is classified as mutating", Equals(Prop(contextTool, "Mutating"), true));
        var contextQuery = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "get_inventory_context"));
        Check("inventory context query is read-only", Equals(Prop(contextQuery, "Mutating"), false));
        var mapQuery = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "get_map_state"));
        Check("map snapshot query is read-only", Equals(Prop(mapQuery, "Mutating"), false));
        var dropQuery = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "get_addon_dropdown"));
        Check("dropdown option query is read-only", Equals(Prop(dropQuery, "Mutating"), false));
        var dropSelect = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "select_addon_dropdown_item"));
        Check("dropdown selection is classified as mutating", Equals(Prop(dropSelect, "Mutating"), true));
        var dropOpen = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "set_addon_dropdown_open"));
        Check("dropdown open state is classified as mutating", Equals(Prop(dropOpen, "Mutating"), true));
        var rowQuery = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "get_addon_list_row"));
        Check("list row query is read-only", Equals(Prop(rowQuery, "Mutating"), false));
        var rowActivate = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "activate_addon_list_row"));
        Check("list row activation is classified as mutating", Equals(Prop(rowActivate, "Mutating"), true));
        var numericTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "set_addon_numeric_input"));
        Check("native numeric editing is classified as mutating", Equals(Prop(numericTool, "Mutating"), true));
        var ipcTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "call_plugin_ipc"));
        Check("IPC invocation is classified as mutating", Equals(Prop(ipcTool, "Mutating"), true));
        var windowTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "set_game_window_state"));
        Check("game window control is classified as mutating", Equals(Prop(windowTool, "Mutating"), true));
        var combatTool = tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), "combat_recording_configure"));
        Check("combat hook configuration is classified as mutating", Equals(Prop(combatTool, "Mutating"), true));
        foreach (var name in new[] { "network_capture_start", "network_capture_stop", "network_opcode_refresh" })
            Check(name + " is classified as mutating", Equals(Prop(tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), name)), "Mutating"), true));
        foreach (var name in new[] { "network_capture_status", "network_capture_list", "network_capture_read", "network_capture_decode", "network_capture_compare", "network_opcode_lookup", "network_packet_schema", "network_capture_parse", "network_packet_schema_check_updates" })
            Check(name + " is read-only", Equals(Prop(tools!.Cast<object>().Single(t => Equals(Prop(t, "Name"), name)), "Mutating"), false));
        Check("Plugin.ToolCount agrees with the registry", Equals(Prop(plugin, "ToolCount"), toolNames.Count));

        // Toolset assignment and Localization EN/ZH parity
        var toolsetsType = pluginAssembly.GetType("DalamudMCP.Mcp.Toolsets", true)!;
        var allToolsetIds = ((IEnumerable)toolsetsType.GetField("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!)
            .Cast<object>()
            .Select(info => Prop(info, "Id") as string ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
        var assignedToolsets = tools!.Cast<object>()
            .Select(t => (Name: Prop(t, "Name") as string ?? "", Toolset: Prop(t, "Toolset") as string ?? ""))
            .ToList();
        var invalidToolsets = assignedToolsets.Where(x => !allToolsetIds.Contains(x.Toolset)).ToList();
        var coreCount = assignedToolsets.Count(x => x.Toolset == "core");
        Check("every registered tool belongs to a valid toolset", invalidToolsets.Count == 0,
            string.Join(", ", invalidToolsets.Take(5).Select(x => $"{x.Name}={x.Toolset}")));
        Check("core toolset contains exactly 15 tools", coreCount == 15, $"found {coreCount}");

        var locType = pluginAssembly.GetType("DalamudMCP.Localization", true)!;
        var enTable = (IDictionary)locType.GetField("EnglishTable", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var zhTable = (IDictionary)locType.GetField("ChineseTable", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var enKeys = enTable.Keys.Cast<string>().ToHashSet(StringComparer.Ordinal);
        var zhKeys = zhTable.Keys.Cast<string>().ToHashSet(StringComparer.Ordinal);
        Check("Localization EN and ZH tables have identical keys", enKeys.SetEquals(zhKeys),
            $"enOnly={string.Join(",", enKeys.Except(zhKeys))} zhOnly={string.Join(",", zhKeys.Except(enKeys))}");

        // ------------------------------------------------------------- running
        Check("Plugin reports the listener is running", Equals(Prop(plugin, "IsRunning"), true));
        Check("Endpoint uses the configured port",
            Equals(Prop(plugin, "Endpoint"), $"http://127.0.0.1:{port}/mcp"),
            Prop(plugin, "Endpoint")?.ToString() ?? "null");

        var listening = log.Any(l => l.Contains("MCP server listening on", StringComparison.Ordinal));
        Check("the success log line was emitted", listening, log.Count > 0 ? log[^1] : "(no log output)");
        Check("no bind failure was logged", !log.Any(l => l.Contains("failed to start MCP server", StringComparison.Ordinal)));

        // --------------------------------------------------- subscriptions made
        Check("the /dalamudmcp command was registered",
            commandsAdded.Contains("/dalamudmcp"),
            string.Join(", ", commandsAdded));
        Check("UiBuilder.Draw was subscribed", uiSubscriptions.Contains("add_Draw"));
        Check("UiBuilder.OpenConfigUi was subscribed", uiSubscriptions.Contains("add_OpenConfigUi"));

        // -------------------------------------------------------- live protocol
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var baseUrl = $"http://127.0.0.1:{port}";
        const string AuthToken = "load-test-token-value";

        try
        {
            using var health = await http.GetAsync(baseUrl + "/health").ConfigureAwait(false);
            Check("GET /health answers 200 on the plugin's port", (int)health.StatusCode == 200, $"{(int)health.StatusCode}");

            using var root = await http.GetAsync(baseUrl + "/").ConfigureAwait(false);
            var rootText = await root.Content.ReadAsStringAsync().ConfigureAwait(false);
            Check("GET / advertises the streamable endpoint", rootText.Contains("/mcp", StringComparison.Ordinal));

            // Default /mcp session uses compact mode: 15 core + 3 meta = 18 tools
            var (_, compactSession) = await InitializeAsync(http, baseUrl).ConfigureAwait(false);
            var compactListText = await ListAllToolsAsync(http, baseUrl, compactSession).ConfigureAwait(false);
            var compactCount = CountToolEntries(compactListText);
            Check("default /mcp session uses compact mode (15 core + 3 meta)", compactCount == 18, $"found {compactCount}");
            Check("compact mode hides non-core tools like network_capture_parse",
                !compactListText.Contains("\"name\":\"network_capture_parse\"", StringComparison.Ordinal));

            var compactSearch = await CallAsync(http, baseUrl, compactSession,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 220, method = "tools/call", @params = new {
                    name = "search_tools", arguments = new { query = "network_capture_parse" } } })).ConfigureAwait(false);
            var (compactSearchPayload, compactSearchError) = UnwrapToolResult(compactSearch);
            Check("search_tools finds hidden tool with inputSchema in compact mode",
                !compactSearchError && compactSearchPayload is not null &&
                compactSearchPayload.Contains("network_capture_parse", StringComparison.Ordinal) &&
                compactSearchPayload.Contains("inputSchema", StringComparison.Ordinal),
                FirstLine(compactSearchPayload));

            var compactInvokeRead = await CallAsync(http, baseUrl, compactSession,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 221, method = "tools/call", @params = new {
                    name = "invoke_tool", arguments = new { name = "network_capture_status", arguments = new { } } } })).ConfigureAwait(false);
            Check("invoke_tool executes a hidden read-only tool in compact mode", !UnwrapToolResult(compactInvokeRead).IsError);

            Set(config, "AllowMutatingTools", false);
            var compactInvokeBlocked = await CallAsync(http, baseUrl, compactSession,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 222, method = "tools/call", @params = new {
                    name = "invoke_tool", arguments = new { name = "open_addon", arguments = new { addon = "inventory" } } } })).ConfigureAwait(false);
            Check("invoke_tool enforces closed AllowMutatingTools gate", UnwrapToolResult(compactInvokeBlocked).IsError);
            Set(config, "AllowMutatingTools", true);

            var enableNet = await CallAsync(http, baseUrl, compactSession,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 223, method = "tools/call", @params = new {
                    name = "manage_toolsets", arguments = new { action = "enable", toolsets = new[] { "network" } } } })).ConfigureAwait(false);
            var compactAfterEnable = await ListAllToolsAsync(http, baseUrl, compactSession).ConfigureAwait(false);
            Check("manage_toolsets enables network toolset for that session",
                !UnwrapToolResult(enableNet).IsError &&
                compactAfterEnable.Contains("\"name\":\"network_capture_parse\"", StringComparison.Ordinal));

            var disableNet = await CallAsync(http, baseUrl, compactSession,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 224, method = "tools/call", @params = new {
                    name = "manage_toolsets", arguments = new { action = "disable", toolsets = new[] { "network" } } } })).ConfigureAwait(false);
            var compactAfterDisable = await ListAllToolsAsync(http, baseUrl, compactSession).ConfigureAwait(false);
            Check("manage_toolsets disables network toolset for that session",
                !UnwrapToolResult(disableNet).IsError &&
                !compactAfterDisable.Contains("\"name\":\"network_capture_parse\"", StringComparison.Ordinal));

            // Full-catalog session via /mcp?mode=full for all existing 205-tool checks and schema dumps
            var (initBody, sessionId) = await InitializeAsync(http, baseUrl, "/mcp?mode=full").ConfigureAwait(false);
            Check("initialize returned a session id", !string.IsNullOrEmpty(sessionId), sessionId ?? "(none)");
            Check("initialize reports serverInfo.name = dalamud-mcp", initBody.Contains("dalamud-mcp", StringComparison.Ordinal));

            // Page through tools/list: the server caps a page at 100 tools, so a single un-paged
            // call silently hides everything past the first hundred.
            var listText = await ListAllToolsAsync(http, baseUrl, sessionId).ConfigureAwait(false);
            var listed = CountToolEntries(listText);
            Check($"tools/list returns {ExpectedTools} tools over the real socket", listed == ExpectedTools, $"found {listed}");
            var discoveredCommand = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0",id=230,method="tools/call",@params=new {
                    name="list_plugin_commands",arguments=new {query="/dalamudmcp",limit=1} } })).ConfigureAwait(false);
            var (commandPayload, commandError) = UnwrapToolResult(discoveredCommand);
            using (var commandDoc = JsonDocument.Parse(commandPayload ?? "{}"))
                Check("command discovery reads the actually registered command without executing it", !commandError &&
                    commandDoc.RootElement.GetProperty("commands")[0].GetProperty("command").GetString()=="/dalamudmcp" &&
                    chatMessages.Count==0);
            var noPluginUi = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new {jsonrpc="2.0",id=231,method="tools/call",@params=new {
                    name="open_plugin_ui",arguments=new {pluginName="nonexistent",ui="main"} } })).ConfigureAwait(false);
            Check("UI discovery refuses absent plugin rather than guessing a slash command", UnwrapToolResult(noPluginUi).IsError);
            var fixtureUi = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new {jsonrpc="2.0",id=233,method="tools/call",@params=new {
                    name="open_plugin_ui",arguments=new {pluginName="RuntimeDiscoveryFixture",ui="main"} } })).ConfigureAwait(false);
            Check("supported public UI callback is invoked exactly once", !UnwrapToolResult(fixtureUi).IsError && uiOpenRequests==1);
            var unavailableUi = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new {jsonrpc="2.0",id=234,method="tools/call",@params=new {
                    name="open_plugin_ui",arguments=new {pluginName="RuntimeDiscoveryFixture",ui="config"} } })).ConfigureAwait(false);
            Check("unsupported UI callback is refused without invoking a handler", UnwrapToolResult(unavailableUi).IsError && uiOpenRequests==1);
            Set(config,"AllowMutatingTools",false);
            var gatedUi = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new {jsonrpc="2.0",id=235,method="tools/call",@params=new {
                    name="open_plugin_ui",arguments=new {pluginName="RuntimeDiscoveryFixture",ui="main"} } })).ConfigureAwait(false);
            Check("closed mutation gate blocks UI opening before invocation", UnwrapToolResult(gatedUi).IsError && uiOpenRequests==1);
            Set(config,"AllowMutatingTools",true);
            var tribalOffline = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new {jsonrpc="2.0",id=232,method="tools/call",@params=new {
                    name="get_tribal_quest_state",arguments=new {} } })).ConfigureAwait(false);
            Check("tribal state refuses logged-out clients before native access", UnwrapToolResult(tribalOffline).IsError);
            Set(config, "AllowMutatingTools", false);

            async Task<JsonDocument> ReadObjects(string name, object arguments)
            {
                var reply = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 349, method = "tools/call", @params = new { name, arguments } }))
                    .ConfigureAwait(false));
                Check(name + " returns a normal MCP result while logged out", !reply.IsError, reply.Payload ?? "");
                return JsonDocument.Parse(reply.Payload ?? "{}");
            }

            using (var listedObjects = await ReadObjects("get_game_objects", new { objectKind = "Pc", nameContains = "preview" }))
            {
                var result = listedObjects.RootElement;
                Check("logged-out listing includes the preview without a player position or distance",
                    result.TryGetProperty("objects", out var objects) && objects.GetArrayLength() == 1 &&
                    result.GetProperty("available").GetBoolean() &&
                    result.GetProperty("playerPosition").ValueKind == JsonValueKind.Null &&
                    !objects[0].TryGetProperty("distance", out _));
            }
            using (var empty = await ReadObjects("get_game_objects", new { objectKind = "Treasure" }))
                Check("logged-out listing reports an empty result when no live slots match",
                    empty.RootElement.TryGetProperty("count", out var count) && count.GetInt32() == 0);
            using (var distance = await ReadObjects("get_game_objects", new { maxDistance = 20 }))
                Check("a distance filter still requires a local player",
                    !distance.RootElement.GetProperty("available").GetBoolean() &&
                    distance.RootElement.GetProperty("reason").GetString() == "local player not loaded");

            foreach (var arguments in new object[] { new { name = "character preview" }, new { entityId = previewEntityId }, new { gameObjectId = previewObjectId } })
            {
                using var lookup = await ReadObjects("find_game_object", arguments);
                Check("logged-out lookup finds the live preview",
                    lookup.RootElement.TryGetProperty("found", out var found) && found.GetBoolean() &&
                    lookup.RootElement.GetProperty("object").GetProperty("gameObjectId").GetUInt64() == previewObjectId);
            }

            foreach (var runtimeName in new[] { "object_access", "ffcs_call", "mem_write", "mem_scan", "observe", "input", "interact_with_npc", "click_addon_button_and_wait" })
            {
                var denied = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 350, method = "tools/call", @params = new { name = runtimeName, arguments = new { } } })).ConfigureAwait(false);
                var (deniedPayload, deniedError) = UnwrapToolResult(denied);
                Check(runtimeName + " is refused by the mutation gate before runtime/native access", deniedError && deniedPayload?.Contains("disabled", StringComparison.Ordinal) == true);
            }
            var clearEvidence = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 351, method = "tools/call", @params = new { name = "evidence", arguments = new { action = "Clear" } } })).ConfigureAwait(false);
            var (clearPayload, clearError) = UnwrapToolResult(clearEvidence);
            Check("mixed evidence tool refuses Clear while read operations remain available", clearError && clearPayload?.Contains("mutation access", StringComparison.Ordinal) == true);
            var guidanceReply = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0", id=2320, method="tools/call", @params=new {name="get_agent_guidance",arguments=new {}} })).ConfigureAwait(false);
            var (guidanceText, guidanceError) = UnwrapToolResult(guidanceReply);
            using (var guidanceDoc = JsonDocument.Parse(guidanceText ?? "{}"))
                Check("bundled guidance is readable while mutations are disabled", !guidanceError &&
                    guidanceDoc.RootElement.GetProperty("manifest").GetProperty("clientInstallState").GetString() == "unknown");
            var holdingsOffline = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0", id=236, method="tools/call", @params=new {
                    name="search_item_holdings", arguments=new { itemId=10 } } })).ConfigureAwait(false);
            var (holdingsPayload, holdingsError) = UnwrapToolResult(holdingsOffline);
            using (var state = JsonDocument.Parse(holdingsPayload ?? "{}"))
                Check("read-only holdings query works with mutation gate closed and reports logged-out state before native access",
                    !holdingsError && !state.RootElement.GetProperty("available").GetBoolean() && !state.RootElement.GetProperty("complete").GetBoolean());
            var offlineModel = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0", id=2361, method="tools/call", @params=new {
                    name="read_addon_model", arguments=new { addon="Synthesis" } } })).ConfigureAwait(false));
            using (var modelDoc = JsonDocument.Parse(offlineModel.Payload ?? "{}"))
                Check("structured addon read is available with mutations closed and refuses native access when logged out",
                    !offlineModel.IsError && !modelDoc.RootElement.GetProperty("available").GetBoolean());
            foreach (var name in new[] { "get_map_flags", "get_character_tethers", "get_item_stat_breakdown" })
            {
                object arguments = name == "get_item_stat_breakdown" ? new { container="EquippedItems", slot=0, expectedItemId=51778 } : new { };
                var reply = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc="2.0", id=2364, method="tools/call", @params=new { name, arguments } })).ConfigureAwait(false));
                using var document=JsonDocument.Parse(reply.Payload ?? "{}");
                Check(name + " remains read-only with gate closed and skips native access while logged out",
                    !reply.IsError && !document.RootElement.GetProperty("available").GetBoolean());
            }
            if (usedRealDataManager)
            {
                async Task<(string? Payload,bool IsError)> ReadState(string name,object arguments) =>
                    UnwrapToolResult(await CallAsync(http,baseUrl,sessionId,JsonSerializer.Serialize(new {
                        jsonrpc="2.0",id=2365,method="tools/call",@params=new {name,arguments} })).ConfigureAwait(false));
                var converted=await ReadState("convert_map_coordinates",new {mapId=364,sourceSpace="world",position=new {x=0,z=0}});
                using (var doc=JsonDocument.Parse(converted.Payload ?? "{}"))
                    Check("explicit map conversion works offline with mutations closed and leaves height unknown",
                        !converted.IsError && doc.RootElement.GetProperty("texture").GetProperty("x").GetDouble()==1024 &&
                        !doc.RootElement.GetProperty("heightKnown").GetBoolean());
                var nearest=await ReadState("find_nearest_aetheryte",new {territoryId=129,position=new {x=0,z=0},includeAethernet=true,maxResults=20});
                using (var doc=JsonDocument.Parse(nearest.Payload ?? "{}"))
                {
                    var candidates=doc.RootElement.GetProperty("candidates").EnumerateArray().ToArray();
                    Check("static nearest-crystal query includes primary and city shards offline with mutations closed",
                        !nearest.IsError && candidates.Length>1 && candidates.Any(c=>c.GetProperty("aetheryteId").GetUInt32()==8));
                    Check("city shard fallback uses texture projection with unknown height and unlock state",
                        candidates.Any(c=>!c.GetProperty("isPrimary").GetBoolean() && !c.GetProperty("heightKnown").GetBoolean() && c.GetProperty("unlocked").ValueKind==JsonValueKind.Null));
                    Check("aetheryte output is sorted by planar distance",
                        candidates.Select(c=>c.GetProperty("distance").GetDouble()).SequenceEqual(candidates.Select(c=>c.GetProperty("distance").GetDouble()).Order()));
                }
                var filtered=await ReadState("find_nearest_aetheryte",new {territoryId=129,position=new {x=0,z=0},unlockedOnly=true});
                using (var doc=JsonDocument.Parse(filtered.Payload ?? "{}"))
                    Check("unlock filtering stays unavailable without a populated live list",
                        !filtered.IsError && !doc.RootElement.GetProperty("available").GetBoolean());
                var stats=await ReadState("get_item_stat_breakdown",new {itemId=47184,isHq=true});
                using (var doc=JsonDocument.Parse(stats.Payload ?? "{}"))
                    Check("HQ item template resolves real stat caps offline with mutations closed",
                        !stats.IsError && doc.RootElement.GetProperty("stats").EnumerateArray().Any(s=>s.GetProperty("paramId").GetUInt32()==71 && s.GetProperty("cap").GetInt32()==629));
            }
            var actionCatalog = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0", id=2362, method="tools/call", @params=new {
                    name="list_addon_actions", arguments=new { } } })).ConfigureAwait(false));
            using (var catalogDoc = JsonDocument.Parse(actionCatalog.Payload ?? "{}"))
                Check("semantic action discovery is read-only and lists only the two explicit adapters",
                    !actionCatalog.IsError && catalogDoc.RootElement.GetProperty("actions").GetArrayLength() == 2);
            var blockedSemantic = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc="2.0", id=2363, method="tools/call", @params=new {
                    name="invoke_addon_action", arguments=new { dryRun=true } } })).ConfigureAwait(false));
            Check("semantic action dry-runs are blocked before native access by the mutation gate",
                blockedSemantic.IsError && blockedSemantic.Payload?.Contains("disabled", StringComparison.Ordinal) == true);
            var noEncounter = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2322, method = "tools/call", @params = new
                {
                    name = "combat_recording_wait",
                    arguments = new { encounterId = "00000000000000000000000000000001", phase = "archived", timeoutMs = 0 },
                } })).ConfigureAwait(false);
            var (waitPayload, waitError) = UnwrapToolResult(noEncounter);
            using (var state = JsonDocument.Parse(waitPayload ?? "{}"))
                Check("exact combat wait stays read-only with mutations closed and does not substitute another recording",
                    !waitError && !state.RootElement.GetProperty("matched").GetBoolean() &&
                    state.RootElement.GetProperty("state").GetString() == "not_retained");
            Set(config, "AllowMutatingTools", true);
            var missingPrompt = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2323, method = "tools/call", @params = new
                {
                    name = "click_addon_button_and_wait",
                    arguments = new { addon = "SelectYesno", addonId = 42, nodeId = 8, componentPath = Array.Empty<int>(),
                        expectedLabel = "Yes", expectedTerritoryId = 123, result = new { kind = "source_hidden" } },
                } })).ConfigureAwait(false);
            var (promptPayload, promptError) = UnwrapToolResult(missingPrompt);
            Check("button workflow requires the observed source prompt before accessing the game",
                promptError && promptPayload?.Contains("sourceText", StringComparison.Ordinal) == true);
            async Task<(string? Payload, bool IsError)> NpcCall(object arguments) =>
                UnwrapToolResult(await CallAsync(http, baseUrl, sessionId, JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0", id = 2321, method = "tools/call",
                    @params = new { name = "interact_with_npc", arguments },
                })).ConfigureAwait(false));
            var unguardedNpcMenu = await NpcCall(new
            {
                gameObjectId = "42", expectedBaseId = 123, expectedTerritoryId = 456,
                expectedAddon = "SelectIconString", menuLabel = "Test",
            }).ConfigureAwait(false);
            Check("NPC workflow refuses a menu choice with no result guard before game access",
                unguardedNpcMenu.IsError && unguardedNpcMenu.Payload?.Contains("expectedResultAddon", StringComparison.Ordinal) == true);
            var loggedOutNpc = await NpcCall(new
            {
                gameObjectId = "42", expectedBaseId = 123, expectedTerritoryId = 456,
                expectedAddon = "SelectIconString", approach = true,
            }).ConfigureAwait(false);
            using (var result = JsonDocument.Parse(loggedOutNpc.Payload ?? "{}"))
            {
                var npcRun = result.RootElement;
                Check("NPC workflow stops before movement or native interaction while logged out",
                    !loggedOutNpc.IsError && npcRun.GetProperty("lastStage").GetString() == "preflight" &&
                    !npcRun.GetProperty("interactionAttempted").GetBoolean() &&
                    !npcRun.GetProperty("menuAttempted").GetBoolean() &&
                    !npcRun.GetProperty("outcomeVerified").GetBoolean());
            }
            using (var addonCatalog = JsonDocument.Parse(listText))
            {
                var toolsList = addonCatalog.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
                var querySchema = toolsList.Single(t => t.GetProperty("name").GetString() == "list_addon_elements")
                    .GetProperty("inputSchema").GetProperty("properties");
                Check("addon query advertises server-side filters and explicit detail enum",
                    querySchema.TryGetProperty("label", out _) && querySchema.TryGetProperty("visibleOnly", out _) &&
                    querySchema.GetProperty("detail").GetProperty("enum").EnumerateArray().Select(v => v.GetString()).SequenceEqual(new[] { "compact", "full" }));
                var addonTextTool = toolsList.Single(t => t.GetProperty("name").GetString() == "read_addon_text");
                var addonTextSchema = addonTextTool.GetProperty("inputSchema").GetProperty("properties");
                Check("addon text reader defaults to visible node and AtkValue text with bounded limits",
                    addonTextTool.GetProperty("description").GetString()!.Contains("Use this to read native UI text", StringComparison.Ordinal) &&
                    addonTextSchema.GetProperty("visibleOnly").GetProperty("default").GetBoolean() &&
                    addonTextSchema.GetProperty("includeNodeText").GetProperty("default").GetBoolean() &&
                    addonTextSchema.GetProperty("includeAtkValues").GetProperty("default").GetBoolean() &&
                    addonTextSchema.GetProperty("maxNodeTexts").GetProperty("maximum").GetInt32() == 500 &&
                    addonTextSchema.GetProperty("maxValueTexts").GetProperty("maximum").GetInt32() == 500 &&
                    addonTextSchema.GetProperty("maxTextLength").GetProperty("maximum").GetInt32() == 4096);
                Check("independent screenshot capture is advertised in tools/list",
                    toolsList.Any(t => t.GetProperty("name").GetString() == "capture") && toolsList.Any(t => t.GetProperty("name").GetString() == "capture_game_screenshot"));
                var inputTarget = toolsList.Single(t => t.GetProperty("name").GetString() == "input")
                    .GetProperty("inputSchema").GetProperty("properties").GetProperty("target").GetProperty("enum");
                Check("even with mutations enabled the catalog exposes only plugin input and no game key tools",
                    inputTarget.GetArrayLength() == 1 && inputTarget[0].GetString() == "plugin" &&
                    !toolsList.Any(t => t.GetProperty("name").GetString() is "press_game_key" or "hold_game_key"));
                var callbackTool = toolsList.Single(t => t.GetProperty("name").GetString() == "fire_addon_callback");
                Check("native callback advertises a preflight and a bounded payload",
                    callbackTool.GetProperty("inputSchema").GetProperty("properties").GetProperty("dryRun").GetProperty("type").GetString() == "boolean" &&
                    callbackTool.GetProperty("inputSchema").GetProperty("properties").GetProperty("values").GetProperty("maxItems").GetInt32() == 32);
                foreach (var name in new[] { "get_dev_plugin_state", "wait_for_dev_plugin", "get_agent_guidance", "imgui_metrics", "imgui_window_layout" })
                    Check(name + " is advertised as read-only",
                        toolsList.Single(t => t.GetProperty("name").GetString() == name)
                            .GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
                var layoutSchema = toolsList.Single(t => t.GetProperty("name").GetString() == "imgui_window_layout").GetProperty("inputSchema");
                Check("ImGui layout requires an exact window ID and bounds draw command output",
                    layoutSchema.GetProperty("required")[0].GetString() == "windowId" &&
                    layoutSchema.GetProperty("properties").GetProperty("drawCommandLimit").GetProperty("maximum").GetInt32() == 64);
                Check("ImGui input exposes target guards and bounded key leases",
                    new[] { "imgui_mouse_click", "imgui_mouse_scroll", "imgui_key_press", "imgui_key", "imgui_text" }.All(name =>
                        toolsList.Single(t => t.GetProperty("name").GetString() == name).GetProperty("inputSchema")
                            .GetProperty("properties").TryGetProperty("expectedWindow", out _)) &&
                    toolsList.Single(t => t.GetProperty("name").GetString() == "imgui_key").GetProperty("inputSchema")
                        .GetProperty("properties").GetProperty("holdMs").GetProperty("maximum").GetInt32() == 2000);
                Check("ImGui cancellation is registered behind the mutation gate",
                    toolsList.Single(t => t.GetProperty("name").GetString() == "imgui_cancel_input")
                        .GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean() == false);
                foreach (var name in new[] { "click_addon_element", "get_addon_node_snapshot", "sample_addon_nodes", "click_addon_when_node_matches" })
                {
                    var pathSchema = toolsList.Single(t => t.GetProperty("name").GetString() == name)
                        .GetProperty("inputSchema").GetProperty("properties").GetProperty("componentPath");
                    Check(name + " accepts discovered integer component paths", pathSchema.GetProperty("type").GetString() == "array" &&
                        pathSchema.GetProperty("items").GetProperty("type").GetString() == "integer");
                }
            }
            foreach (var queryArguments in new object[] { new { detail = "tiny" }, new { visibleOnly = "false" }, new { containsMatch = true } })
            {
                var queryReply = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 220, method = "tools/call",
                        @params = new { name = "list_addon_elements", arguments = queryArguments } })).ConfigureAwait(false);
                var (_, queryError) = UnwrapToolResult(queryReply);
                Check("invalid addon query rejected before accessing inert native services: " + JsonSerializer.Serialize(queryArguments), queryError);
            }

            var callText = await CallAsync(
                http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"get_conditions\",\"arguments\":{}}}").ConfigureAwait(false);
            var (payload, isError) = UnwrapToolResult(callText);
            Check("tools/call get_conditions did not error", !isError, FirstLine(payload ?? callText));
            Check("the handler ran and produced its own JSON", payload is not null && payload.Contains("\"activeConditions\"", StringComparison.Ordinal),
                FirstLine(payload ?? callText));
            var combatStatus = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 200, method = "tools/call",
                    @params = new { name = "combat_recording_status", arguments = new { } } })).ConfigureAwait(false);
            var (combatPayload, combatError) = UnwrapToolResult(combatStatus);
            using (var state = JsonDocument.Parse(combatPayload ?? "{}"))
                Check("combat recording is disabled and unhooked on plugin load", !combatError &&
                    state.RootElement.GetProperty("enabled").GetBoolean() == false &&
                    state.RootElement.GetProperty("hooked").GetBoolean() == false);
            var invalidCombat = await CallAsync(http, baseUrl, sessionId,
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 201, method = "tools/call",
                    @params = new { name = "combat_recording_configure", arguments = new { enabled = "true" } } })).ConfigureAwait(false);
            var (invalidCombatPayload, invalidCombatError) = UnwrapToolResult(invalidCombat);
            Check("combat recorder refuses string booleans before native setup", invalidCombatError &&
                invalidCombatPayload?.Contains("boolean", StringComparison.Ordinal) == true);

            // Exercise the shipped network handlers against owned synthetic bytes, never live hooks.
            async Task<(string? Payload, bool Error)> NetworkCall(string name, object arguments)
            {
                var response = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 220, method = "tools/call", @params = new { name, arguments } })).ConfigureAwait(false);
                return UnwrapToolResult(response);
            }
            Check("opcode snapshot and MIT notice are embedded in the shipped assembly",
                pluginAssembly.GetManifestResourceNames().Contains("DalamudMCP.opcodes.min.json") &&
                pluginAssembly.GetManifestResourceNames().Contains("DalamudMCP.FFXIVOpcodes.LICENSE"));
            var opcodeLookup = await NetworkCall("network_opcode_lookup", new { opcodes = new[] { 872 } });
            using (var document = JsonDocument.Parse(opcodeLookup.Payload!))
            {
                var entries = document.RootElement.GetProperty("entries");
                Check("CN opcode lookup separates send and receive names", !opcodeLookup.Error && entries.GetArrayLength() == 2 &&
                    entries[0].GetProperty("opcodeName").GetString() == "ClientTrigger" &&
                    entries[1].GetProperty("opcodeName").GetString() == "FreeCompanyDialog");
                Check("external opcode table compatibility remains explicitly unverified",
                    document.RootElement.GetProperty("mapping").GetProperty("versionMatch").GetString() == "unverified");
            }
            Set(config, "AllowMutatingTools", false);
            var bundledSchema = await NetworkCall("network_packet_schema", new { name = "NpcYell" });
            var invalidUpdateCheck = await NetworkCall("network_packet_schema_check_updates", new { force = "true" });
            Check("online schema check remains read-only with mutation gate closed and validates before HTTP",
                invalidUpdateCheck.Error && invalidUpdateCheck.Payload?.Contains("force must be a boolean", StringComparison.Ordinal) == true);
            using (var document = JsonDocument.Parse(bundledSchema.Payload!))
                Check("bundled schemas are readable behind a closed mutation gate", !bundledSchema.Error &&
                    document.RootElement.GetProperty("packet").GetProperty("minimumPayloadLength").GetInt32() == 32 &&
                    document.RootElement.GetProperty("catalog").GetProperty("packetSchemas").GetInt32() == 177);
            Check("elpis schemas and upstream license notices are embedded",
                new[] { "DalamudMCP.elpis-schemas.json", "DalamudMCP.elpis.LICENSE", "DalamudMCP.elpis-FFXIVClientStructs.LICENSE", "DalamudMCP.elpis-opcode-worker.LICENSE" }
                    .All(pluginAssembly.GetManifestResourceNames().Contains));
            var blockedRefresh = await NetworkCall("network_opcode_refresh", new { });
            Check("opcode refresh is rejected by the closed mutation gate before any HTTP request", blockedRefresh.Error &&
                blockedRefresh.Payload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
            Set(config, "AllowMutatingTools", true);
            var networkState = await NetworkCall("network_capture_status", new { });
            using (var document = JsonDocument.Parse(networkState.Payload!))
                Check("startup network opt-out is honored by the shipped plugin constructor", document.RootElement.GetProperty("startupUpdates").GetProperty("state").GetString() == "disabled");
            using (var document = JsonDocument.Parse(networkState.Payload!))
                Check("network capture is absent and hooks disabled on plugin load", !networkState.Error &&
                    document.RootElement.GetProperty("capture").ValueKind == JsonValueKind.Null &&
                    !document.RootElement.GetProperty("hooks").GetProperty("sendEnabled").GetBoolean() &&
                    !document.RootElement.GetProperty("hooks").GetProperty("receiveEnabled").GetBoolean());
            var loggedOutNetwork = await NetworkCall("network_capture_start", new { durationSeconds = 1 });
            Check("network capture refuses logout before native setup", loggedOutNetwork.Error && loggedOutNetwork.Payload?.Contains("logged-in", StringComparison.Ordinal) == true);
            var invalidNetwork = await NetworkCall("network_capture_start", new { durationSeconds = 121 });
            Check("network duration validated before client access", invalidNetwork.Error && invalidNetwork.Payload?.Contains("durationSeconds", StringComparison.Ordinal) == true);
            var networkInstance = pluginType.GetField("networkPackets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugin)!;
            var networkCaptureField = networkInstance.GetType().GetField("capture", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var networkCaptureType = pluginAssembly.GetType("DalamudMCP.Network.PacketCapture", true)!;
            var testCapture = Activator.CreateInstance(networkCaptureType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { "both", Array.Empty<ushort>(), 120, 100, 512 }, null)!;
            var addPacket = networkCaptureType.GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!;
            addPacket.Invoke(testCapture, new object?[] { "send", (ushort)12, null, 4, new byte[] { 1, 2, 3, 4 }, "synthetic" });
            addPacket.Invoke(testCapture, new object?[] { "send", (ushort)12, null, 4, new byte[] { 1, 2, 5, 4 }, "synthetic" });
            var testSession = (string)networkCaptureType.GetField("SessionId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(testCapture)!;
            networkCaptureField.SetValue(networkInstance, testCapture);
            try
            {
                var listedNetwork = await NetworkCall("network_capture_list", new { sessionId = testSession, count = 1 });
                using (var document = JsonDocument.Parse(listedNetwork.Payload!))
                    Check("network metadata paging preserves cursor without draining", !listedNetwork.Error && document.RootElement.GetProperty("lastId").GetInt32() == 1 && document.RootElement.GetProperty("hasMore").GetBoolean());
                var filteredNetwork = await NetworkCall("network_capture_list", new { sessionId = testSession, direction = "receive" });
                using (var document = JsonDocument.Parse(filteredNetwork.Payload!))
                    Check("network list applies direction filter", !filteredNetwork.Error && document.RootElement.GetProperty("count").GetInt32() == 0);
                var bytesNetwork = await NetworkCall("network_capture_read", new { sessionId = testSession, packetId = 1, offset = 1, count = 2 });
                Check("network read serves exact owned byte range", !bytesNetwork.Error && ReadString(bytesNetwork.Payload, "hex") == "0203");
                var decodedNetwork = await NetworkCall("network_capture_decode", new { sessionId = testSession, packetId = 1,
                    fields = new[] { new { name = "test", type = "u16", offset = 1 } } });
                using (var document = JsonDocument.Parse(decodedNetwork.Payload!))
                    Check("network decoder is wired to captured bytes", !decodedNetwork.Error && document.RootElement.GetProperty("fields")[0].GetProperty("value").GetInt32() == 770);
                var differenceNetwork = await NetworkCall("network_capture_compare", new { sessionId = testSession, leftPacketId = 1, rightPacketId = 2 });
                using (var document = JsonDocument.Parse(differenceNetwork.Payload!))
                    Check("network comparison is wired to two retained packets", !differenceNetwork.Error && document.RootElement.GetProperty("differences")[0].GetProperty("offset").GetInt32() == 2);
                var staleNetwork = await NetworkCall("network_capture_read", new { sessionId = "stale", packetId = 1 });
                Check("network packet ids cannot cross session identity", staleNetwork.Error && staleNetwork.Payload?.Contains("Unknown/replaced", StringComparison.Ordinal) == true);
                var duplicateNetwork = await NetworkCall("network_capture_start", new { });
                Check("active network capture cannot be silently replaced", duplicateNetwork.Error && duplicateNetwork.Payload?.Contains("capture is active", StringComparison.Ordinal) == true);
                Set(config, "AllowMutatingTools", false);
                var blockedNetwork = await NetworkCall("network_capture_start", new { });
                Check("closed mutation gate refuses native network capture", blockedNetwork.Error && blockedNetwork.Payload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var networkWatch = frameworkUpdates.Single(d => d.Method.Name == "Watch" && d.Method.DeclaringType?.Name == "NetworkPacketTools");
                networkWatch.DynamicInvoke(services[Array.FindIndex(parameters, p => p.ParameterType.Name == "IFramework")]);
                var stoppedNetwork = await NetworkCall("network_capture_status", new { });
                using (var document = JsonDocument.Parse(stoppedNetwork.Payload!))
                    Check("mutation gate closure stops active network session", !stoppedNetwork.Error && document.RootElement.GetProperty("capture").GetProperty("stopReason").GetString() == "mutation_gate_closed");
                var retainedNetwork = await NetworkCall("network_capture_read", new { sessionId = testSession, packetId = 1 });
                Check("copied packets remain readable while mutation access is closed", !retainedNetwork.Error && ReadString(retainedNetwork.Payload, "hex") == "01020304");
                Set(config, "AllowMutatingTools", true);
                var stopAgain = await NetworkCall("network_capture_stop", new { sessionId = testSession });
                Check("stopping an ended network capture remains idempotent", !stopAgain.Error);
            }
            finally { Set(config, "AllowMutatingTools", true); networkCaptureField.SetValue(networkInstance, null); }

            // get_module_info reads only scalar SigScanner properties, so it must survive
            // inert services too - a second handler exercising a different service.
            var moduleText = await CallAsync(
                http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"get_module_info\",\"arguments\":{}}}").ConfigureAwait(false);
            var (modulePayload, moduleError) = UnwrapToolResult(moduleText);
            Check("tools/call get_module_info did not error", !moduleError, FirstLine(modulePayload ?? moduleText));
            // Regression: unresolved FCS pointers must be rejected before the hook engine
            // can dereference them. The offline host intentionally has no game addresses.
            var probeText = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":104,\"method\":\"tools/call\",\"params\":{\"name\":\"probe_callback_enable\",\"arguments\":{}}}").ConfigureAwait(false);
            var (probePayload, probeError) = UnwrapToolResult(probeText);
            Check("callback probe safely rejects an unresolved function pointer",
                probeError && probePayload?.Contains("not executable", StringComparison.Ordinal) == true,
                FirstLine(probePayload ?? probeText));
            var sampleText = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":105,\"method\":\"tools/call\",\"params\":{\"name\":\"sample_addon_nodes\",\"arguments\":{\"addon\":\"Hummer\",\"nodeIds\":[],\"frames\":180}}}").ConfigureAwait(false);
            var (samplePayload, sampleError) = UnwrapToolResult(sampleText);
            Check("addon sampler rejects an empty node selection before subscribing",
                sampleError && samplePayload?.Contains("nodeIds", StringComparison.Ordinal) == true,
                FirstLine(samplePayload ?? sampleText));
            var invalidFraction = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":106,\"method\":\"tools/call\",\"params\":{\"name\":\"click_addon_when_node_matches\",\"arguments\":{\"addon\":\"BasketBall\",\"observeNodeId\":14,\"clickNodeId\":10,\"targetNodeId\":18,\"targetFraction\":0}}}").ConfigureAwait(false);
            var (fractionPayload, fractionError) = UnwrapToolResult(invalidFraction);
            Check("screen match rejects an empty target window before subscribing",
                fractionError && fractionPayload?.Contains("targetFraction", StringComparison.Ordinal) == true);
            var invalidGuard = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":107,\"method\":\"tools/call\",\"params\":{\"name\":\"click_addon_when_node_matches\",\"arguments\":{\"addon\":\"BasketBall\",\"observeNodeId\":14,\"clickNodeId\":10,\"targetNodeId\":18,\"guardValueIndex\":0}}}").ConfigureAwait(false);
            var (guardPayload, guardError) = UnwrapToolResult(invalidGuard);
            Check("screen match rejects an incomplete phase guard before subscribing",
                guardError && guardPayload?.Contains("guardValueIndex", StringComparison.Ordinal) == true);
            foreach (var allowMutating in new[] { false, true })
            {
                Set(config, "AllowMutatingTools", allowMutating);
                var removedScreenshot = await CallAsync(http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":111,\"method\":\"tools/call\",\"params\":{\"name\":\"capture_game_screenshot\",\"arguments\":{\"maxDimension\":0}}}").ConfigureAwait(false);
                var (removedPayload, removedError) = UnwrapToolResult(removedScreenshot);
                Check($"screenshot arguments validate before GPU access with mutation gate {allowMutating}",
                    removedError && removedPayload?.Contains("maxDimension", StringComparison.OrdinalIgnoreCase) == true);
            }
            foreach (var keyTool in new[] { "press_game_key", "hold_game_key" })
            {
                var removedKey = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 206, method = "tools/call",
                        @params = new { name = keyTool, arguments = new { key = "RETURN" } } })).ConfigureAwait(false);
                var (keyReply, error) = UnwrapToolResult(removedKey);
                Check($"removed game input tool {keyTool} cannot be invoked from a cached catalog",
                    error && keyReply?.Contains("Unknown tool: " + keyTool, StringComparison.Ordinal) == true);
            }
            foreach (var gameAction in new[] { "key", "click" })
            {
                var oldBatch = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 206, method = "tools/call",
                        @params = new { name = "input", arguments = new { action = "Play", target = "game", screenshot = "stale",
                            actions = new[] { new { action = gameAction, key = "RETURN", x = 100, y = 100 } } } } })).ConfigureAwait(false);
                var (batchReply, error) = UnwrapToolResult(oldBatch);
                Check($"legacy game {gameAction} batch is refused before screenshot mapping with a callback migration hint",
                    error && batchReply?.Contains("fire_addon_callback", StringComparison.Ordinal) == true);
            }
            foreach (var (arguments, field) in new (object, string)[]
            {
                (new { values = new[] { "1" } }, "values"),
                (new { values = new[] { 1L << 32 } }, "values[0]"),
                (new { values = new int[33] }, "values"),
                (new { values = new[] { 1 }, types = new[] { "int", "uint" } }, "types"),
                (new { values = new[] { 1 }, types = new[] { "string" }, strings = new[] { "invalid\0text" } }, "strings[0]"),
                (new { dryRun = "true" }, "dryRun"),
                (new { addonId = -1 }, "addonId"),
            })
            {
                var callback = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 206, method = "tools/call",
                        @params = new { name = "fire_addon_callback", arguments } })).ConfigureAwait(false);
                var (invalidReply, error) = UnwrapToolResult(callback);
                Check($"invalid callback {field} is refused before native access",
                    error && invalidReply?.Contains(field, StringComparison.Ordinal) == true);
            }
            Set(config, "AllowMutatingTools", false);
            try
            {
                var blockedCombat = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 202, method = "tools/call",
                        @params = new { name = "combat_recording_configure", arguments = new { enabled = true } } })).ConfigureAwait(false);
                var (blockedCombatPayload, blockedCombatError) = UnwrapToolResult(blockedCombat);
                Check("combat recording respects the live mutation gate", blockedCombatError &&
                    blockedCombatPayload?.Contains("disabled", StringComparison.OrdinalIgnoreCase) == true);
                var disabledIpc = await CallAsync(http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":108,\"method\":\"tools/call\",\"params\":{\"name\":\"call_plugin_ipc\",\"arguments\":{\"pluginName\":\"test\",\"methodName\":\"test\"}}}").ConfigureAwait(false);
                var (disabledPayload, disabledError) = UnwrapToolResult(disabledIpc);
                Check("closed mutation gate refuses IPC before endpoint lookup",
                    disabledError && disabledPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var disabledWindow = await CallAsync(http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":109,\"method\":\"tools/call\",\"params\":{\"name\":\"set_game_window_state\",\"arguments\":{\"state\":\"minimize\"}}}").ConfigureAwait(false);
                var (windowPayload, windowError) = UnwrapToolResult(disabledWindow);
                Check("closed mutation gate refuses window changes before touching HWND",
                    windowError && windowPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var disabledText = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 203, method = "tools/call",
                        @params = new { name = "set_addon_text_input", arguments = new { addon = "RecipeNote", nodeId = 26, text = "test", dryRun = true } } })).ConfigureAwait(false);
                var (textPayload, textError) = UnwrapToolResult(disabledText);
                Check("closed mutation gate refuses native text edits including dry runs before native access",
                    textError && textPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var disabledContext = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 204, method = "tools/call",
                        @params = new { name = "open_addon_context_menu", arguments = new { addon = "InventoryGrid0", nodeId = 7, dryRun = true } } })).ConfigureAwait(false);
                var (contextPayload, contextError) = UnwrapToolResult(disabledContext);
                Check("closed mutation gate refuses context-menu requests including dry runs before native access",
                    contextError && contextPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var disabledNumeric = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 205, method = "tools/call",
                        @params = new { name = "set_addon_numeric_input", arguments = new { addon = "InputNumeric", nodeId = 3, value = 2, dryRun = true } } })).ConfigureAwait(false);
                var (numericPayload, numericError) = UnwrapToolResult(disabledNumeric);
                Check("closed mutation gate refuses numeric editing including dry runs before native access",
                    numericError && numericPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
                var disabledCallback = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 207, method = "tools/call",
                        @params = new { name = "fire_addon_callback", arguments = new { addon = "SelectString", dryRun = true } } })).ConfigureAwait(false);
                var (callbackPayload, callbackError) = UnwrapToolResult(disabledCallback);
                Check("closed mutation gate refuses callback requests including dry runs before native access",
                    callbackError && callbackPayload?.Contains("changes game state and is disabled", StringComparison.Ordinal) == true);
            }
            finally { Set(config, "AllowMutatingTools", true); }
            var eventHub = pluginType.GetField("eventHub", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plugin)!;
            var eventBuffer = Prop(eventHub, "Buffer")!;
            var eventRecordType = pluginType.Assembly.GetType("DalamudMCP.Events.EventRecord")!;
            var recordIds = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                var record = Activator.CreateInstance(eventRecordType)!;
                Set(record, "Type", "audit_cursor");
                Set(record, "Timestamp", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                eventBuffer.GetType().GetMethod("Add")!.Invoke(eventBuffer, new[] { record });
                recordIds.Add((long)Prop(record, "Id")!);
            }
            long eventCursor = 0;
            for (var i = 0; i < 3; i++)
            {
                var eventReply = await CallAsync(http, baseUrl, sessionId,
                    JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 120 + i, method = "tools/call",
                        @params = new { name = "events_wait", arguments = new { afterId = eventCursor, count = 1, timeoutMs = 10, types = new[] { "audit_cursor" } } } })).ConfigureAwait(false);
                var (eventPayload, eventError) = UnwrapToolResult(eventReply);
                using var eventJson = JsonDocument.Parse(eventPayload!);
                var data = eventJson.RootElement;
                eventCursor = data.GetProperty("lastId").GetInt64();
                Check($"event cursor delivers backlog item {i + 1} without skipping",
                    !eventError && eventCursor == recordIds[i] && data.GetProperty("events")[0].GetProperty("Id").GetInt64() == recordIds[i]);
            }
            Check("get_module_info returned its section map",
                modulePayload is not null && modulePayload.Contains("\"sections\"", StringComparison.Ordinal),
                FirstLine(modulePayload ?? moduleText));

            // ------------------------------------------------- contract honesty
            // The server's own initialize response promises agents: "If the game is not running /
            // not logged in, most tools report that instead of failing." Two tools broke that
            // promise by throwing raw exceptions, and both are checked here so the promise is
            // enforced rather than just advertised. Neither needs real game data: they are exactly
            // the cases that failed WITH the inert services this test still uses for them.
            var (framePayload, frameError) = UnwrapToolResult(await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":31,\"method\":\"tools/call\",\"params\":{\"name\":\"get_combat_snapshot\",\"arguments\":{}}}").ConfigureAwait(false));
            Check("get_combat_snapshot reports logged-out state without touching native addresses", !frameError &&
                ReadBool(framePayload, "available") == false && ReadString(framePayload, "reason") == "not_logged_in",
                FirstLine(framePayload ?? ""));
            var tableText = await CallAsync(
                http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"get_object_table_info\",\"arguments\":{}}}").ConfigureAwait(false);
            var (tablePayload, tableError) = UnwrapToolResult(tableText);
            Check("get_object_table_info reports the resolver failure instead of throwing",
                !tableError, FirstLine(tablePayload ?? tableText));
            Check("get_object_table_info says the manager is unavailable",
                ReadBool(tablePayload, "gameObjectManagerAvailable") == false,
                FirstLine(tablePayload ?? tableText));
            Check("get_object_table_info names why the manager is unavailable",
                ReadString(tablePayload, "gameObjectManagerError") is { Length: > 0 } reason &&
                reason.Contains("GameObjectManager", StringComparison.Ordinal),
                ReadString(tablePayload, "gameObjectManagerError") ?? "(no gameObjectManagerError field)");

            // list_game_data_sheets reaching its null-Excel path needs a data manager that is
            // absent, which cannot be arranged while the real one is installed. The guarded
            // helper is therefore exercised through the tool that shares it: an unknown sheet
            // must come back phrased either way, never as a raw NullReferenceException.
            if (!usedRealDataManager)
            {
                var sheetsNullText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"list_game_data_sheets\",\"arguments\":{}}}").ConfigureAwait(false);
                var (sheetsNullPayload, _) = UnwrapToolResult(sheetsNullText);
                Check("list_game_data_sheets without sheet data is phrased, not an NRE",
                    ClassifyToolError(sheetsNullPayload) != "escaped exception",
                    FirstLine(sheetsNullPayload ?? sheetsNullText));
            }

            // --------------------------------------------------- memory safety
            // MemoryProbe reads the CURRENT process (ReadProcessMemory on GetCurrentProcess), and
            // this test hosts the plugin in its own process, so these checks are real rather than
            // simulated: the bytes come back from an address the test genuinely owns. That matters
            // because the failure mode being guarded is an access violation, which .NET cannot
            // catch and which would take the whole game client down in game.
            var marker = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x41, 0x42, 0x43, 0x44 };
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(
                marker, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                var realAddress = "0x" + pinned.AddrOfPinnedObject().ToInt64().ToString("X");

                var readText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":20,\"method\":\"tools/call\",\"params\":{\"name\":\"read_memory\",\"arguments\":{\"address\":" +
                    JsonSerializer.Serialize(realAddress) + ",\"format\":\"hexdump\",\"length\":8}}}").ConfigureAwait(false);
                var (readPayload, readError) = UnwrapToolResult(readText);
                Check("read_memory reads a real address without error", !readError, FirstLine(readPayload ?? readText));
                // The bytes must be exactly the ones written, in order. A tool that returned the
                // right count but the wrong bytes would still be useless, and only comparing the
                // content proves the read landed at the address it was given.
                Check("read_memory returned the exact bytes at that address",
                    readPayload is not null && readPayload.Contains("DE AD BE EF 41 42 43 44", StringComparison.Ordinal),
                    FirstLine(readPayload ?? readText));

                var regionText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":21,\"method\":\"tools/call\",\"params\":{\"name\":\"query_memory_region\",\"arguments\":{\"address\":" +
                    JsonSerializer.Serialize(realAddress) + "}}}").ConfigureAwait(false);
                var (regionPayload, regionError) = UnwrapToolResult(regionText);
                Check("query_memory_region describes a real address", !regionError, FirstLine(regionPayload ?? regionText));
                using var regionDocument = JsonDocument.Parse(regionPayload ?? "{}");
                Check("query_memory_region reports the address as committed and readable",
                    regionDocument.RootElement.TryGetProperty("regions", out var regions) &&
                    regions.ValueKind == JsonValueKind.Array && regions.GetArrayLength() > 0 &&
                    regions[0].TryGetProperty("committed", out var committed) && committed.ValueKind == JsonValueKind.True &&
                    regions[0].TryGetProperty("readable", out var readable) && readable.ValueKind == JsonValueKind.True,
                    FirstLine(regionPayload ?? regionText));

                // THE safety check. A wild address must come back as a phrased refusal. If the
                // guard in MemoryProbe.Query were removed, this call would raise an access
                // violation that kills the process - so reaching the next line at all is part of
                // the evidence.
                var wildText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":22,\"method\":\"tools/call\",\"params\":{\"name\":\"read_memory\",\"arguments\":{\"address\":\"0x1\"}}}").ConfigureAwait(false);
                var (wildPayload, wildError) = UnwrapToolResult(wildText);
                Check("reading an unmapped address is refused, not fatal",
                    wildError && ClassifyToolError(wildPayload) != "escaped exception",
                    FirstLine(wildPayload ?? wildText));
                Check("the refusal names the address",
                    wildPayload is not null && wildPayload.Contains("0x1", StringComparison.Ordinal),
                    FirstLine(wildPayload ?? wildText));

                // A well-formed pointer to the marker, with a zero offset, must resolve through
                // the chain walker. offset 0 means "dereference then read at the base".
                var selfPointer = System.Runtime.InteropServices.Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    System.Runtime.InteropServices.Marshal.WriteIntPtr(
                        selfPointer, pinned.AddrOfPinnedObject());
                    var chainAddress = "0x" + selfPointer.ToInt64().ToString("X");
                    var chainText = await CallAsync(
                        http, baseUrl, sessionId,
                        "{\"jsonrpc\":\"2.0\",\"id\":23,\"method\":\"tools/call\",\"params\":{\"name\":\"read_pointer_chain\",\"arguments\":{\"address\":" +
                        JsonSerializer.Serialize(chainAddress) +
                        ",\"offsets\":[0],\"valueFormat\":\"hexdump\"}}}").ConfigureAwait(false);
                    var (chainPayload, chainError) = UnwrapToolResult(chainText);
                    Check("read_pointer_chain resolves a real pointer", !chainError, FirstLine(chainPayload ?? chainText));
                    Check("read_pointer_chain landed on the marker bytes",
                        chainPayload is not null && chainPayload.Contains("DE AD BE EF", StringComparison.Ordinal),
                        FirstLine(chainPayload ?? chainText));

                    // The schema advertises offsets as ["integer","string"] because JSON has no
                    // hex literals. Prove the advertised form is genuinely accepted AND that hex
                    // is parsed as hex: the stored pointer is deliberately short of the marker by
                    // 16, so only an offset read as 0x10 (16) lands on it - reading "0x10" as
                    // decimal 10 would land 6 bytes early and miss the marker entirely.
                    System.Runtime.InteropServices.Marshal.WriteIntPtr(
                        selfPointer,
                        IntPtr.Add(pinned.AddrOfPinnedObject(), -0x10));
                    var hexText = await CallAsync(
                        http, baseUrl, sessionId,
                        "{\"jsonrpc\":\"2.0\",\"id\":24,\"method\":\"tools/call\",\"params\":{\"name\":\"read_pointer_chain\",\"arguments\":{\"address\":" +
                        JsonSerializer.Serialize(chainAddress) +
                        ",\"offsets\":[\"0x10\"],\"valueFormat\":\"hexdump\"}}}").ConfigureAwait(false);
                    var (hexPayload, hexError) = UnwrapToolResult(hexText);
                    Check("read_pointer_chain accepts the hex-string offset its schema advertises", !hexError,
                        FirstLine(hexPayload ?? hexText));

                    // Assert the dump STARTS at the marker, not merely that the marker appears
                    // somewhere in it. A hexdump of 8 bytes from a few bytes early would still
                    // contain "DE AD BE EF" later on the same line, so a bare substring test
                    // would pass even if "0x10" had been read as decimal 10. Pinning the line's
                    // leading address is what makes this check discriminate.
                    // HexDump's line format is "{address:X16}  {hex}  {ascii}", with no 0x.
                    var dumpLine = pinned.AddrOfPinnedObject().ToInt64().ToString("X16") + "  DE AD BE EF";
                    Check("a hex-string offset is parsed as hex, not decimal",
                        hexPayload is not null && hexPayload.Contains(dumpLine, StringComparison.Ordinal),
                        FirstLine(hexPayload ?? hexText));
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(selfPointer);
                }
            }
            finally
            {
                pinned.Free();
            }

            // ------------------------------------------------- real game data
            // These run ONLY when the sqpack-backed data manager was installed. Until then the
            // sheet tools could not be exercised at all: the inert DispatchProxy made every one
            // of them die with a TypeLoadException raised inside the generated override, which
            // said nothing about whether the plugin was correct. With a real Lumina module
            // underneath, a correct answer here is real game data read from this machine's
            // installed client.
            if (usedRealDataManager)
            {
                var itemText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"get_item\",\"arguments\":{\"itemId\":1}}}").ConfigureAwait(false);
                var (itemPayload, itemError) = UnwrapToolResult(itemText);
                Check("get_item(1) did not error", !itemError, FirstLine(itemPayload ?? itemText));
                Check("get_item(1) returned the real CN item name",
                    itemPayload is not null && itemPayload.Contains("金币", StringComparison.Ordinal),
                    FirstLine(itemPayload ?? itemText));

                var sheetsText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"list_game_data_sheets\",\"arguments\":{\"filter\":\"Item\",\"max\":5}}}").ConfigureAwait(false);
                var (sheetsPayload, sheetsError) = UnwrapToolResult(sheetsText);
                Check("list_game_data_sheets did not error", !sheetsError, FirstLine(sheetsPayload ?? sheetsText));
                // With the inert proxy this tool threw a raw NullReferenceException on the null
                // Excel module. The game's own sheet list is the honest count, so require a
                // number large enough that it cannot have come from an empty stub.
                var loaded = ReadInt(sheetsPayload, "loadedSheetCount");
                Check("list_game_data_sheets reports the game's real sheet count",
                    loaded > 1000, $"loadedSheetCount={loaded}" + (loaded <= 1000 ? $" ({FirstLine(sheetsPayload ?? sheetsText)})" : string.Empty));

                var searchText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"get_action\",\"arguments\":{\"actionId\":1}}}").ConfigureAwait(false);
                var (searchPayload, searchError) = UnwrapToolResult(searchText);
                Check("get_action(1) did not error", !searchError, FirstLine(searchPayload ?? searchText));

                // An unknown sheet must stay a PHRASED error, not a raw exception: the emitted
                // manager forwards every call, so this also proves the plugin's own argument
                // validation runs before the data layer.
                var unknownText = await CallAsync(
                    http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"get_game_data_sheet_info\",\"arguments\":{\"sheet\":\"DefinitelyNotASheet\"}}}").ConfigureAwait(false);
                var (unknownPayload, unknownError) = UnwrapToolResult(unknownText);
                Check("an unknown sheet is refused with a phrased error",
                    unknownError && unknownPayload is not null &&
                    !ClassifyToolError(unknownPayload).Equals("escaped exception", StringComparison.Ordinal),
                    FirstLine(unknownPayload ?? unknownText));
            }

            // Config.LogRequests was true before the plugin was constructed, so these lines are
            // evidence that the setting reached the server StartServer built - a wiring check, not
            // just a mechanism check. (The mechanism itself is covered by ProtocolSmokeTest.)
            // Matching is Contains rather than StartsWith because the log proxy records each entry
            // as "<level>: [DalamudMCP] {Message} | <the messages>".
            Check("the request log lines appear through the shipped plugin",
                log.Any(l => l.Contains("[mcp] -> tools/call", StringComparison.Ordinal)),
                log.FirstOrDefault(l => l.Contains("[mcp] ", StringComparison.Ordinal)) ?? "(no [mcp] lines)");
            Check("the request log names a tool the test called",
                log.Any(l => l.Contains("tool=get_conditions", StringComparison.Ordinal)));

            // ------------------------------------------------------ tool sweep
            // Every registered tool is CALLED here, with no arguments. This is the difference
            // between "every tool registered" and "every tool does not take the client down": a handler
            // that dereferences a pointer without checking it is a corrupted-state exception in
            // .NET, which kills the process uncatchably. Out of game that failure mode is a red
            // test; in game it is a crashed client. An agent can also send a tool call with no
            // arguments at any time, so this is not a hypothetical input.
            //
            // What counts as pass: the socket answers, and the answer is a well-formed MCP result
            // (either payload or isError). Both deliberate errors ("missing parameter") and errors
            // from inert services are fine out of game and are reported below as a breakdown.
            var answered = new List<string>();
            var noAnswer = new List<string>();
            var payloadOk = 0;
            var deliberateError = 0;
            var serviceError = 0;
            var errorKinds = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var escapedSamples = new List<string>();
            // tool -> the parameter the handler said it was missing. Collected here because the
            // sweep is the only place every handler is driven, and the schema section below needs
            // to compare the handler's real demand against what the schema advertises.
            var demandedParams = new Dictionary<string, string>(StringComparer.Ordinal);

            using (var sweepHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
            {
                var sweepIndex = 100;
                foreach (var toolName in toolNames)
                {
                    var request =
                        "{\"jsonrpc\":\"2.0\",\"id\":" + sweepIndex++ + ",\"method\":\"tools/call\",\"params\":{\"name\":" +
                        JsonSerializer.Serialize(toolName) + ",\"arguments\":{}}}";

                    string text;
                    try
                    {
                        // Exercise the real mutation refusal without issuing public HTTP in the offline sweep.
                        if (toolName == "network_opcode_refresh") Set(config, "AllowMutatingTools", false);
                        text = await CallAsync(sweepHttp, baseUrl, sessionId, request).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        noAnswer.Add($"{toolName} ({ex.GetType().Name})");
                        continue;
                    }
                    finally { if (toolName == "network_opcode_refresh") Set(config, "AllowMutatingTools", true); }

                    var (toolPayload, toolIsError) = UnwrapToolResult(text);
                    if (toolPayload is null && !toolIsError)
                    {
                        noAnswer.Add($"{toolName} (no content block)");
                        continue;
                    }

                    answered.Add(toolName);
                    if (!toolIsError)
                    {
                        payloadOk++;
                    }
                    else
                    {
                        // Classify the failure by its leading text so the report below shows WHY
                        // tools failed with inert services, rather than a bare count.
                        var kind = ClassifyToolError(toolPayload);
                        if (!errorKinds.TryGetValue(kind, out var kindList))
                            errorKinds[kind] = kindList = new List<string>();
                        kindList.Add(toolName);

                        if (kind == "escaped exception")
                        {
                            serviceError++;
                            if (escapedSamples.Count < 20)
                                escapedSamples.Add($"{toolName}: {FirstLine(toolPayload)}");
                        }
                        else deliberateError++;

                        var missing = ExtractMissingParameter(toolPayload);
                        if (missing is not null) demandedParams[toolName] = missing;
                    }
                }
            }

            Check("every registered tool answered a call with no arguments",
                noAnswer.Count == 0,
                noAnswer.Count == 0 ? $"{answered.Count} tools answered" : string.Join(", ", noAnswer));
            Check("no tool call crashed the process",
                answered.Count + noAnswer.Count == toolNames.Count,
                $"{answered.Count} answered, {noAnswer.Count} did not");

            Console.WriteLine($"  [note] sweep: {payloadOk} returned a payload, {deliberateError} returned a " +
                              $"deliberate error, {serviceError} failed on " +
                              (usedRealDataManager ? "a service that is inert by design" : "inert services"));
            foreach (var pair in errorKinds.OrderByDescending(k => k.Value.Count))
            {
                Console.WriteLine($"  [note]   {pair.Value.Count,2}x {pair.Key}: {string.Join(", ", pair.Value)}");
            }

            // The escaped-exception group is the interesting one: those handlers threw instead of
            // reporting "not available". Print what they actually threw, so the reason is on the
            // record rather than inferred from the classification.
            foreach (var sample in escapedSamples)
            {
                Console.WriteLine($"  [note]   threw  {sample}");
            }

            // With the sheet layer backed by real game data, a tool that reaches the sheet layer
            // has no excuse left for throwing: the plugin's data path either returns rows or
            // reports a phrased error. Any escaped exception from those six tools is therefore a
            // genuine defect rather than an artefact of the test, so it is asserted on - and this
            // is the check that the inert proxy made impossible to write.
            if (usedRealDataManager)
            {
                var sheetTools = new[]
                {
                    "get_item", "get_action", "get_status", "get_territory", "get_class_job",
                    "list_game_data_sheets", "get_game_data_row", "get_game_data_sheet_info",
                    "search_game_data", "get_client_state",
                };
                var sheetFailures = errorKinds
                    .Where(pair => pair.Key == "escaped exception")
                    .SelectMany(pair => pair.Value)
                    .Where(sheetTools.Contains)
                    .Distinct()
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();

                Check("no sheet-reading tool escapes an exception against real game data",
                    sheetFailures.Length == 0,
                    sheetFailures.Length == 0
                        ? "checked with a real Lumina module"
                        : string.Join(", ", sheetFailures));
            }

            // The server's catch-all logs the full exception (with stack) through the same sink
            // the test already captures. The stack is the ground truth for WHY a handler threw,
            // so print it verbatim (newlines folded) rather than guessing from the message.
            foreach (var line in log.Where(l => l.Contains(" threw: ", StringComparison.Ordinal)).Take(2))
            {
                var folded = line.Replace("\r", string.Empty).Replace("\n", " | ");
                Console.WriteLine($"  [note]   stack  {(folded.Length > 700 ? folded[..700] + "..." : folded)}");
            }

            // -------------------------------------------------------- tool schemas
            // The schema is the ONLY thing an agent sees before calling a tool: it decides which
            // arguments to fill in and which to leave out. Nothing had ever checked that the
            // shipped schemas are well-formed, or that a parameter the schema calls OPTIONAL is
            // not actually demanded by the handler. This section does both, from tools/list over
            // the real socket, and cross-checks against the parameters the sweep above observed
            // the handlers actually asking for.
            //
            // Paged, for the same reason as above: an un-paged call would only validate the first
            // hundred schemas and report the rest as fine by omission.
            var schemaText = await ListAllToolsAsync(http, baseUrl, sessionId).ConfigureAwait(false);
            var (schemaProblems, schemasChecked) = ValidateToolSchemas(schemaText);

            // Hand the REAL tool payload to the interop suite, which validates it with the
            // official @modelcontextprotocol/sdk parser (tests\McpInterop). The checks below use
            // this project's own reading of JSON Schema; the SDK is somebody else's reading of
            // the same spec, so a schema that only satisfies my parser is caught there.
            var dumpPath = Environment.GetEnvironmentVariable("DALAMUD_MCP_DUMP_TOOLS");
            if (!string.IsNullOrEmpty(dumpPath))
            {
                try
                {
                    File.WriteAllText(dumpPath, schemaText);
                    Console.WriteLine($"  [note] wrote tools/list to {dumpPath}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  [note] could not write tools/list to {dumpPath}: {ex.Message}");
                }
            }

            Check("every shipped tool advertises a well-formed input schema",
                schemaProblems.Count == 0,
                schemaProblems.Count == 0
                    ? $"{schemasChecked} schemas validated"
                    : string.Join("; ", schemaProblems.Take(4)));

            // A schema that promises an optional parameter the handler then refuses is worse than
            // no schema: the agent follows the contract, omits the argument, and gets an error it
            // was told could not happen. Only tools whose missing-parameter message names a field
            // the schema does NOT mark required can be checked this way, which is exactly the
            // contradiction being hunted - so the comparison is the check.
            var contractBreaks = new List<string>();
            foreach (var pair in demandedParams)
            {
                var requiredHere = RequiredParams(schemaText, pair.Key);
                if (requiredHere is null) { contractBreaks.Add($"{pair.Key} (not in tools/list)"); continue; }
                if (!requiredHere.Contains(pair.Value, StringComparer.Ordinal))
                    contractBreaks.Add($"{pair.Key} demands '{pair.Value}' but does not mark it required");
            }

            Check("no tool demands a parameter its schema calls optional",
                contractBreaks.Count == 0,
                contractBreaks.Count == 0
                    ? $"{demandedParams.Count} demand(s) cross-checked"
                    : string.Join("; ", contractBreaks));

            Console.WriteLine($"  [note] schemas: {schemasChecked} validated, " +
                              $"{demandedParams.Count} handler demand(s) cross-checked against them");

            // -------------------------------------------- partial-patch list regression
            // configure_event_collection MERGES a partial patch onto the live config, and
            // Newtonsoft's default ObjectCreationHandling.Auto makes that merge APPEND the incoming
            // arrays onto the instances the property initializers already created, instead of
            // REPLACING them. The damage is silent and cumulative: patching one unrelated scalar
            // turned PlayerStats from 5 entries into 10, then 15, then 20 - and persisted that to
            // disk. No schema, transport, load or metadata check can see it, which is why the check
            // lives here, where the shipped handler runs against its own live collector. Note the
            // sweep above already called this tool with {} arguments, so a regression would show up
            // in the baseline itself before a single patch is sent.
            var eventConfigReply = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":40,\"method\":\"tools/call\",\"params\":{\"name\":\"get_event_config\",\"arguments\":{}}}")
                .ConfigureAwait(false);
            var (eventConfigPayload, eventConfigError) = UnwrapToolResult(eventConfigReply);
            var baselinePlayers = eventConfigPayload is null
                ? null
                : ReadStringArray(eventConfigPayload, "config", "PlayerStats");

            Check("get_event_config reports the collector's default player stat watch list",
                !eventConfigError && baselinePlayers is { Length: 5 },
                baselinePlayers is null
                    ? FirstLine(eventConfigPayload)
                    : $"{baselinePlayers.Length} entries: {string.Join(",", baselinePlayers)}");

            // Three patches that touch ONLY a scalar. The list must survive all three untouched.
            string[]? patchedPlayers = baselinePlayers;
            string? patchFailure = null;
            for (var i = 0; i < 3 && patchFailure is null; i++)
            {
                var patched = await CallAsync(http, baseUrl, sessionId,
                    "{\"jsonrpc\":\"2.0\",\"id\":" + (41 + i) + ",\"method\":\"tools/call\",\"params\":{\"name\":" +
                    "\"configure_event_collection\",\"arguments\":{\"throttleMs\":600}}}").ConfigureAwait(false);
                var (patchedPayload, patchedError) = UnwrapToolResult(patched);
                if (patchedError || patchedPayload is null)
                {
                    patchFailure = FirstLine(patchedPayload);
                    break;
                }

                patchedPlayers = ReadStringArray(patchedPayload, "config", "PlayerStats");
            }

            Check("patching one scalar does not re-append the collector's list defaults",
                patchFailure is null && patchedPlayers is { Length: 5 },
                patchFailure
                    ?? (patchedPlayers is null ? "(no list in reply)" : $"{patchedPlayers.Length} entries after 3 patches"));

            // ...and an explicit array must still land verbatim, so the Replace fix has not
            // broken the ability to actually change the list.
            var explicitReply = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":45,\"method\":\"tools/call\",\"params\":{\"name\":\"configure_event_collection\"," +
                "\"arguments\":{\"playerStats\":[\"hp\",\"position\"]}}}").ConfigureAwait(false);
            var (explicitPayload, explicitError) = UnwrapToolResult(explicitReply);
            var explicitPlayers = explicitPayload is null
                ? null
                : ReadStringArray(explicitPayload, "config", "PlayerStats");

            Check("an explicit event config array replaces the stored list verbatim",
                !explicitError && explicitPlayers is { Length: 2 } &&
                explicitPlayers[0] == "hp" && explicitPlayers[1] == "position",
                explicitPlayers is null ? FirstLine(explicitPayload) : string.Join(",", explicitPlayers));

            // The strict validator still runs on the patched object, so a bad value is still
            // refused in words rather than silently clamped or appended.
            var rejectedReply = await CallAsync(http, baseUrl, sessionId,
                "{\"jsonrpc\":\"2.0\",\"id\":46,\"method\":\"tools/call\",\"params\":{\"name\":\"configure_event_collection\"," +
                "\"arguments\":{\"objectRange\":9999}}}").ConfigureAwait(false);
            var (rejectedPayload, rejectedError) = UnwrapToolResult(rejectedReply);
            Check("an out-of-range event config value is still refused with its reason",
                rejectedError && rejectedPayload is not null &&
                rejectedPayload.Contains("invalid config", StringComparison.Ordinal) &&
                rejectedPayload.Contains("objectRange", StringComparison.Ordinal),
                FirstLine(rejectedPayload));
        }
        catch (Exception ex)
        {
            failures++;
            checks++;
            Console.WriteLine($"  [FAIL] live protocol checks aborted: {ex.GetType().Name}: {ex.Message}");
        }

        // ------------------------------------------------------------- auth gate
        // The loopback bind is the only network-level protection this server has, so the bearer
        // token is the ONLY access control. The protocol suite proves the gate itself works
        // against a server whose TokenProvider was set by hand; what is unproven until here is
        // that the PLUGIN forwards Config.AuthToken into that provider - a config field that
        // silently does not take effect is exactly the bug class already found once in this repo
        // (LogRequests). Setting it AFTER construction additionally proves the provider is read
        // per request rather than snapshotted at startup, which is what makes the settings
        // window's token box work without a plugin reload.
        Set(config, "AuthToken", AuthToken);
        try
        {
            using var denied = await http.GetAsync(baseUrl + "/health").ConfigureAwait(false);
            Check("the plugin forwards Config.AuthToken: an unauthenticated request is refused",
                (int)denied.StatusCode == 401, $"{(int)denied.StatusCode}");

            using var allowed = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/health");
            allowed.Headers.TryAddWithoutValidation("Authorization", "Bearer " + AuthToken);
            using var allowedResponse = await http.SendAsync(allowed).ConfigureAwait(false);
            Check("the plugin forwards Config.AuthToken: the bearer token is accepted",
                allowedResponse.IsSuccessStatusCode, $"{(int)allowedResponse.StatusCode}");

            // A wrong token must fail too, or the gate would accept anything non-empty.
            using var wrong = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/health");
            wrong.Headers.TryAddWithoutValidation("Authorization", "Bearer not-the-token");
            using var wrongResponse = await http.SendAsync(wrong).ConfigureAwait(false);
            Check("a wrong bearer token is refused",
                (int)wrongResponse.StatusCode == 401, $"{(int)wrongResponse.StatusCode}");
        }
        finally
        {
            // Cleared even on failure so the assertions after this block are not affected by a
            // gate left switched on.
            Set(config, "AuthToken", string.Empty);
        }

        using var reopened = await http.GetAsync(baseUrl + "/health").ConfigureAwait(false);
        Check("clearing Config.AuthToken reopens the port", (int)reopened.StatusCode == 200,
            $"{(int)reopened.StatusCode}");

        // -------------------------------------------------- the /dalamudmcp command
        // Up to here the command was only known to be REGISTERED. Registering a handler is not
        // evidence that its body works, and this command is the only way a user starts, stops,
        // repoints or inspects the listener without hand-editing a config file. CommandInfo.Handler
        // is a public property, so the real handler can be pulled back out of the captured
        // CommandInfo and invoked exactly as Dalamud would invoke it.
        var commandHandler = RunCommand(plugin, commandInfos, "/dalamudmcp", "status");
        Check("invoking the chat command does not throw", commandHandler is null,
            commandHandler is null ? string.Empty : $"{commandHandler.GetType().Name}: {commandHandler.Message}");

        var statusLine = chatMessages.LastOrDefault(m => m.Contains("[DalamudMCP]", StringComparison.Ordinal));
        Check("the status subcommand reports the listener state",
            statusLine is not null && statusLine.Contains("running on", StringComparison.OrdinalIgnoreCase)
            && statusLine.Contains(port.ToString(), StringComparison.Ordinal),
            FirstLine(statusLine ?? "(nothing printed)"));
        Check("the status subcommand reports the tool count",
            statusLine is not null && statusLine.Contains($"{ExpectedTools} tools", StringComparison.Ordinal),
            FirstLine(statusLine ?? "(nothing printed)"));

        // 'stop' followed by 'start' must take the port down and bring it back - the two paths a
        // user reaches for when the plugin misbehaves, and the ones most likely to leak a socket.
        chatMessages.Clear();
        RunCommand(plugin, commandInfos, "/dalamudmcp", "stop");
        Check("stopping the MCP listener preserves the background combat watcher", frameworkUpdates.Any(d => d.Method.Name == "Watch" && d.Method.DeclaringType?.Name == "CombatRecorder"));
        Check("the stop subcommand stopped the listener", Equals(Prop(plugin, "IsRunning"), false),
            $"IsRunning={Prop(plugin, "IsRunning")}");
        var servingAfterStop = await ServesHttpAsync(baseUrl).ConfigureAwait(false);
        Check("the port serves nothing after the stop subcommand", !servingAfterStop);
        Check("the stop subcommand confirmed it",
            chatMessages.Any(m => m.Contains("stopped", StringComparison.OrdinalIgnoreCase)),
            FirstLine(chatMessages.LastOrDefault() ?? "(nothing printed)"));

        chatMessages.Clear();
        RunCommand(plugin, commandInfos, "/dalamudmcp", "start");
        Check("the start subcommand restarted the listener", Equals(Prop(plugin, "IsRunning"), true),
            $"IsRunning={Prop(plugin, "IsRunning")}");
        var servingAfterStart = await ServesHttpAsync(baseUrl).ConfigureAwait(false);
        Check("the port serves MCP again after the start subcommand", servingAfterStart);

        // An unknown subcommand must be a phrased refusal - and must not touch the listener.
        chatMessages.Clear();
        RunCommand(plugin, commandInfos, "/dalamudmcp", "definitely-not-a-subcommand");
        Check("an unknown subcommand is refused in words",
            chatMessages.Any(m => m.Contains("unknown subcommand", StringComparison.OrdinalIgnoreCase)),
            FirstLine(chatMessages.LastOrDefault() ?? "(nothing printed)"));
        Check("an unknown subcommand leaves the listener running", Equals(Prop(plugin, "IsRunning"), true),
            $"IsRunning={Prop(plugin, "IsRunning")}");

        // 'port <n>' must repoint the listener AT ONCE rather than only after a reload, and it
        // must persist the change. Both halves matter: a user who sets a port and sees no effect
        // would reasonably conclude the setting is ignored.
        var secondPort = ReserveFreePort();
        chatMessages.Clear();
        var savesBeforePortChange = savedConfigs.Count;
        RunCommand(plugin, commandInfos, "/dalamudmcp", $"port {secondPort}");
        Check("the port subcommand updated the configuration",
            Equals(Prop(config, "Port"), secondPort), $"Port={Prop(config, "Port")}");
        Check("the port subcommand persisted the change",
            savedConfigs.Count > savesBeforePortChange,
            $"{savedConfigs.Count - savesBeforePortChange} save(s) during the command");
        Check("the port subcommand moved the live listener",
            await ServesHttpAsync($"http://127.0.0.1:{secondPort}").ConfigureAwait(false),
            $"port {secondPort} did not answer");
        var oldPortDead = !await ServesHttpAsync(baseUrl).ConfigureAwait(false);
        Check("the port subcommand released the old port", oldPortDead, $"port {port} still answers");

        // An out-of-range port must be rejected WITHOUT changing anything, or a single typo
        // would silently move the listener to an unusable port.
        chatMessages.Clear();
        RunCommand(plugin, commandInfos, "/dalamudmcp", "port 80");
        Check("an out-of-range port is refused", Equals(Prop(config, "Port"), secondPort),
            $"Port={Prop(config, "Port")}");
        Check("the out-of-range refusal prints usage",
            chatMessages.Any(m => m.Contains("usage", StringComparison.OrdinalIgnoreCase)),
            FirstLine(chatMessages.LastOrDefault() ?? "(nothing printed)"));

        // Put the listener back where the earlier checks left it, so the Dispose assertions below
        // describe the same state.
        RunCommand(plugin, commandInfos, "/dalamudmcp", $"port {port}");

        // ---------------------------------------------------------------- save
        // Note: this is NOT the first save by now - the chat-command checks above exercised
        // 'port <n>', which persists. The assertion is about WHAT was forwarded and to whom
        // (the live config object, through the plugin interface), which is what would break if
        // the wiring were wrong; a call count would only be measuring the test's own ordering.
        var savesBeforeManualSave = savedConfigs.Count;
        Invoke(plugin, "SaveConfig");
        Check("SaveConfig forwarded the live config object to Dalamud",
            savedConfigs.Count > savesBeforeManualSave && ReferenceEquals(savedConfigs[^1], config),
            $"{savedConfigs.Count} save(s); last is live config: {savedConfigs.Count > 0 && ReferenceEquals(savedConfigs[^1], config)}");

        // ------------------------------------------------------------- dispose
        try
        {
            Invoke(plugin, "Dispose");
            Check("Dispose completed without throwing", true);
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            Check("Dispose completed without throwing", false, $"{inner.GetType().Name}: {inner.Message}");
        }

        Check("listener is stopped after Dispose", Equals(Prop(plugin, "IsRunning"), false));
        Check("combat watcher and collectors unsubscribe on plugin unload", frameworkUpdates.Count == 0);
        Check("the command handler was removed on unload", commandsRemoved.Contains("/dalamudmcp"), string.Join(", ", commandsRemoved));
        Check("UiBuilder.Draw was unsubscribed on unload", uiSubscriptions.Contains("remove_Draw"));
        Check("UiBuilder.OpenConfigUi was unsubscribed on unload", uiSubscriptions.Contains("remove_OpenConfigUi"));

        var stillServing = await ServesHttpAsync(baseUrl).ConfigureAwait(false);
        Check("the port serves nothing after Dispose", !stillServing);

        Console.WriteLine();
        Console.WriteLine($"{checks - failures}/{checks} checks passed");
        Console.WriteLine();
        Console.WriteLine(failures == 0
            ? "The shipped plugin loads, registers its tools, binds its port, serves MCP, and unloads."
            : "SOME CHECKS FAILED - see below.");

        if (failures != 0)
        {
            Console.WriteLine();
            Console.WriteLine("Captured plugin log:");
            foreach (var line in log) Console.WriteLine($"    {line}");
        }

        return failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------- proxy glue

    private static object Proxy(Type interfaceType, Func<MethodInfo, object?[]?, object?> handler)
    {
        var create = typeof(DispatchProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2);

        var proxy = create.MakeGenericMethod(interfaceType, typeof(ServiceProxy)).Invoke(null, null)!;
        ((ServiceProxy)proxy).Handler = handler;
        return proxy;
    }

    private static object? Default(Type returnType)
    {
        if (returnType == typeof(void)) return null;
        // DispatchProxy requires the returned object to be assignable to the declared
        // return type, so a value type needs a real default rather than null.
        return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
    }

    /// <summary>
    /// Runs the delegate the plugin handed to IFramework.RunOnFrameworkThread on this
    /// thread and returns an already-completed Task, so GameThread's WhenAny race against
    /// its timeout resolves immediately instead of timing out.
    /// </summary>
    private static object? RunInline(MethodInfo method, object?[]? args)
    {
        if (args is null || args.Length == 0 || args[0] is not Delegate work) return Task.CompletedTask;

        object? result;
        try
        {
            result = work.DynamicInvoke();
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // DynamicInvoke wraps whatever the delegate threw. Real Dalamud's RunOnFrameworkThread
            // faults the task with the ORIGINAL exception, and awaiting that task rethrows the
            // original - so without this unwrap every failing handler is reported as the opaque
            // "Exception has been thrown by the target of an invocation" and the real cause is
            // hidden inside, making the test lie about why a tool failed.
            throw ex.InnerException;
        }

        var returnType = method.ReturnType;
        if (!returnType.IsGenericType) return Task.CompletedTask;

        var resultType = returnType.GetGenericArguments()[0];
        return typeof(Task).GetMethod(nameof(Task.FromResult))!
            .MakeGenericMethod(resultType)
            .Invoke(null, new[] { result });
    }

    private static string DescribeArguments(object?[]? args)
    {
        if (args is null || args.Length == 0) return "(none)";
        var parts = args.Select(a => a switch
        {
            null => "null",
            object[] inner => string.Join(", ", inner.Select(x => x?.ToString() ?? "null")),
            _ => a.ToString() ?? "null",
        });
        return string.Join(" | ", parts);
    }

    // --------------------------------------------------------- reflection glue

    private static object? Prop(object target, string name) =>
        target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);

    private static void Set(object target, string name, object value) =>
        target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.SetValue(target, value);

    /// <summary>
    /// Runs a registered chat command the way Dalamud would: pulls the handler delegate out of the
    /// captured <c>CommandInfo</c> and calls it with the command name and its argument string.
    /// Returns the exception the handler threw, or null when it completed.
    /// </summary>
    private static Exception? RunCommand(object plugin, Dictionary<string, object> commandInfos, string command, string arguments)
    {
        if (!commandInfos.TryGetValue(command, out var info))
            return new InvalidOperationException($"command '{command}' was never registered");

        // CommandInfo.Handler is a public property of type HandlerDelegate (void (string, string)).
        var handler = info.GetType().GetProperty("Handler", BindingFlags.Public | BindingFlags.Instance)?.GetValue(info);
        if (handler is null) return new InvalidOperationException($"'{command}' has no handler");

        try
        {
            handler.GetType().GetMethod("Invoke")!.Invoke(handler, new object?[] { command, arguments });
            return null;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // Unwrap, or every failure reads as the opaque "Exception has been thrown by the
            // target of an invocation" and the real cause stays hidden one level down.
            return ex.InnerException;
        }
    }

    private static object? Invoke(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null, args.Select(a => a?.GetType() ?? typeof(object)).ToArray(), null) is { } m
            ? m.Invoke(target, args)
            : target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .First(x => x.Name == name && x.GetParameters().Length == args.Length)
                .Invoke(target, args);

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "DalamudMCP"))) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>
    /// Resolves a type from a Dalamud assembly by full name, falling back to a name-only
    /// scan. ReflectionTypeLoadException is expected and ignored: Dalamud.dll references
    /// assemblies that only exist inside the game, so GetTypes() always reports loaders.
    /// </summary>
    private static Type? ResolveType(Assembly assembly, string fullName, string simpleName)
    {
        var direct = assembly.GetType(fullName, throwOnError: false);
        if (direct is not null) return direct;

        try
        {
            return assembly.GetTypes().FirstOrDefault(t => t.Name == simpleName);
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)
                .FirstOrDefault(t => t!.Name == simpleName);
        }
        catch
        {
            return null;
        }
    }

    private static int ReserveFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    // ------------------------------------------------------------ HTTP helpers

    private static async Task<(string Body, string? Session)> InitializeAsync(HttpClient http, string baseUrl, string path = "/mcp")
    {
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{" +
                   "\"protocolVersion\":\"2025-06-18\"," +
                   "\"capabilities\":{}," +
                   "\"clientInfo\":{\"name\":\"PluginLoadTest\",\"version\":\"1.0.0\"}}}";

        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");

        using var response = await http.SendAsync(request).ConfigureAwait(false);
        var text = await ReadBodyAsync(response).ConfigureAwait(false);
        var session = response.Headers.TryGetValues("Mcp-Session-Id", out var values) ? values.FirstOrDefault() : null;
        return (text, session);
    }

    private static async Task<string> CallAsync(HttpClient http, string baseUrl, string? session, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        if (session is not null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);

        using var response = await http.SendAsync(request).ConfigureAwait(false);
        return await ReadBodyAsync(response).ConfigureAwait(false);
    }

    /// <summary>Reads either a plain JSON body or an SSE stream, returning the JSON payloads.</summary>
    private static async Task<string> ReadBodyAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is null || !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase)) return text;

        var payloads = text
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
            .Select(line => line[5..].Trim())
            .Where(line => line.Length > 0 && line != "[DONE]")
            .ToList();

        return payloads.Count > 0 ? payloads[^1] : text;
    }

    /// <summary>
    /// Buckets a tool error message by its cause, so the sweep report explains <em>why</em> tools fail
    /// against inert services instead of just counting them. The prefixes are the ones the handlers
    /// and the server's catch-all actually produce.
    /// </summary>
    private static string ClassifyToolError(string? message)
    {
        if (string.IsNullOrEmpty(message)) return "(empty)";
        if (message.Contains("failed:", StringComparison.Ordinal)) return "escaped exception";
        if (message.Contains("Missing required", StringComparison.Ordinal)) return "missing required argument";
        if (message.Contains("not logged in", StringComparison.Ordinal)) return "not logged in";
        if (message.Contains("not available", StringComparison.Ordinal)) return "not available";
        if (message.Contains("address", StringComparison.Ordinal) && message.Contains("not mapped", StringComparison.Ordinal))
            return "address not mapped";
        if (message.Contains("looks like an address", StringComparison.Ordinal)) return "looks like an address";
        return "other: " + FirstLine(message);
    }

    /// <summary>
    /// Pulls one integer field out of a tool's JSON payload. Used where a number (rather than a
    /// marker string) is the evidence, such as the game's own loaded-sheet count.
    /// </summary>
    private static long ReadInt(string? json, string field)
    {
        if (string.IsNullOrEmpty(json)) return -1;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(field, out var value) &&
                   value.ValueKind == JsonValueKind.Number
                ? value.GetInt64()
                : -1;
        }
        catch (JsonException)
        {
            return -1;
        }
    }

    /// <summary>
    /// Validates every tool's <c>inputSchema</c> out of a real <c>tools/list</c> response.
    ///
    /// A tool schema is the whole contract an agent gets: get it wrong and the agent either omits
    /// an argument the handler requires, or a strict client refuses to load the tool at all. The
    /// specific defect this exists to catch is a property whose <c>type</c> is not one of JSON
    /// Schema's seven legal names (found once: <c>"array of integer"</c>), which is exactly the
    /// kind of thing that looks fine in the C# call site and is invalid on the wire.
    /// </summary>
    /// <returns>Human-readable problems, plus how many schemas were inspected.</returns>
    private static (List<string> Problems, int Checked) ValidateToolSchemas(string json)
    {
        var problems = new List<string>();
        var checkedCount = 0;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return (new List<string> { $"tools/list was not JSON: {ex.Message}" }, 0);
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("tools", out var tools) ||
                tools.ValueKind != JsonValueKind.Array)
            {
                return (new List<string> { "tools/list had no result.tools array" }, 0);
            }

            foreach (var tool in tools.EnumerateArray())
            {
                var name = tool.TryGetProperty("name", out var n) ? n.GetString() ?? "?" : "?";
                checkedCount++;

                if (!tool.TryGetProperty("inputSchema", out var schema) || schema.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"{name}: no object inputSchema");
                    continue;
                }

                if (!schema.TryGetProperty("type", out var schemaType) || schemaType.GetString() != "object")
                    problems.Add($"{name}: inputSchema.type is not \"object\"");

                if (!schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
                {
                    // A tool that takes nothing legitimately has an empty properties object.
                    problems.Add($"{name}: inputSchema has no properties object");
                    continue;
                }

                var declared = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in properties.EnumerateObject())
                {
                    declared.Add(property.Name);
                    if (property.Value.ValueKind != JsonValueKind.Object)
                    {
                        problems.Add($"{name}.{property.Name}: property is not an object");
                        continue;
                    }

                    var typeProblem = TypeNameProblem(property.Value, $"{name}.{property.Name}");
                    if (typeProblem is not null)
                    {
                        problems.Add(typeProblem);
                        continue;
                    }

                    // An array is only described usefully if it says what its items are; the
                    // handler for read_pointer_chain walks a list of integers.
                    if (property.Value.TryGetProperty("type", out var type) &&
                        type.ValueKind == JsonValueKind.String &&
                        type.GetString() == "array")
                    {
                        if (!property.Value.TryGetProperty("items", out var items))
                        {
                            problems.Add($"{name}.{property.Name}: array without \"items\"");
                        }
                        else
                        {
                            var itemType = TypeNameProblem(items, $"{name}.{property.Name}.items");
                            if (itemType is not null) problems.Add(itemType);
                        }
                    }
                }

                // Every name in "required" must be a property that actually exists, or a client
                // cannot satisfy it by any input at all.
                if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in required.EnumerateArray())
                    {
                        var requiredName = entry.GetString() ?? string.Empty;
                        if (!declared.Contains(requiredName))
                            problems.Add($"{name}: requires \"{requiredName}\" but does not declare it");
                    }
                }
            }
        }

        return (problems, checkedCount);
    }

    /// <summary>JSON Schema's seven legal primitive type names.</summary>
    private static readonly HashSet<string> JsonSchemaTypes = new(StringComparer.Ordinal)
    {
        "null", "boolean", "object", "array", "number", "string", "integer",
    };

    /// <summary>
    /// Checks a <c>type</c> keyword, which JSON Schema allows to be a single name or an array of
    /// names (a union). Returns a problem description, or null when the type is legal. Used for
    /// both a property and, recursively, its <c>items</c>.
    /// </summary>
    private static string? TypeNameProblem(JsonElement owner, string where)
    {
        if (!owner.TryGetProperty("type", out var type))
            return $"{where}: no \"type\"";

        if (type.ValueKind == JsonValueKind.String)
        {
            var single = type.GetString() ?? string.Empty;
            return JsonSchemaTypes.Contains(single)
                ? null
                : $"{where}: type \"{single}\" is not a JSON Schema type";
        }

        if (type.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in type.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String)
                    return $"{where}: union member is not a string";
                var name = entry.GetString() ?? string.Empty;
                if (!JsonSchemaTypes.Contains(name))
                    return $"{where}: union member \"{name}\" is not a JSON Schema type";
            }

            return null;
        }

        return $"{where}: \"type\" is neither a string nor an array";
    }

    /// <summary>
    /// The names a tool marks required in a <c>tools/list</c> response, or null when the tool is
    /// absent. Used to compare what the schema PROMISES against what the handler DEMANDS.
    /// </summary>
    private static HashSet<string>? RequiredParams(string json, string toolName)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("result", out var result) ||
                !result.TryGetProperty("tools", out var tools) ||
                tools.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var tool in tools.EnumerateArray())
            {
                if (!tool.TryGetProperty("name", out var name) ||
                    !string.Equals(name.GetString(), toolName, StringComparison.Ordinal))
                {
                    continue;
                }

                var required = new HashSet<string>(StringComparer.Ordinal);
                if (tool.TryGetProperty("inputSchema", out var schema) &&
                    schema.TryGetProperty("required", out var array) &&
                    array.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in array.EnumerateArray())
                    {
                        if (entry.GetString() is { } value) required.Add(value);
                    }
                }

                return required;
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Extracts the parameter name out of a handler's own "this argument is missing" message.
    /// Handlers phrase this two ways ("missing required parameter: sheet" and
    /// "provide itemId or name"), so both shapes are recognised; anything else returns null and
    /// is simply not cross-checked rather than being guessed at.
    /// </summary>
    private static string? ExtractMissingParameter(string? message)
    {
        if (string.IsNullOrEmpty(message)) return null;

        const string marker = "missing required parameter: ";
        var at = message.IndexOf(marker, StringComparison.Ordinal);
        if (at >= 0)
        {
            var rest = message[(at + marker.Length)..].Trim();
            var end = rest.IndexOfAny(new[] { ' ', '.', ',', ';', '\n', '\r' });
            return end < 0 ? rest : rest[..end];
        }

        // "provide itemId or name" / "resolve an object with one of: address, entityId, ..." -
        // these name SEVERAL acceptable arguments, so no single one can be called missing and
        // they must not be cross-checked as though one could.
        return null;
    }

    /// <summary>
    /// Pulls one string field out of a tool's JSON payload. Used instead of a substring test
    /// because payloads are indented, so a literal "key":value search is defeated by whitespace.
    /// </summary>
    private static string? ReadString(string? json, string field)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(field, out var value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Pulls one boolean field out of a tool's JSON payload.</summary>
    private static bool? ReadBool(string? json, string field)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(field, out var value) &&
                   value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<bool> ServesHttpAsync(string baseUrl)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await http.GetAsync(baseUrl + "/health").ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Walks EVERY tools/list page and returns one merged JSON-RPC response whose result.tools
    /// holds the union. The server paginates at <c>pageSize = 100</c> and reports
    /// <c>nextCursor</c> (see McpServer's tools/list case), so a single un-paged call only ever
    /// shows the first 100 tools - which silently hid the last two registrations from this suite.
    /// </summary>
    private static async Task<string> ListAllToolsAsync(HttpClient http, string baseUrl, string? session)
    {
        var tools = new List<string>();
        string? cursor = null;

        // Bounded so a server that returned a non-advancing cursor could not spin forever.
        for (var page = 0; page < 50; page++)
        {
            var body = cursor is null
                ? "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{}}"
                : $"{{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{{\"cursor\":\"{cursor}\"}}}}";
            var text = await CallAsync(http, baseUrl, session, body).ConfigureAwait(false);

            using var document = JsonDocument.Parse(text);
            if (!document.RootElement.TryGetProperty("result", out var result)) return text;
            if (result.TryGetProperty("tools", out var entries) && entries.ValueKind == JsonValueKind.Array)
                foreach (var tool in entries.EnumerateArray()) tools.Add(tool.GetRawText());

            cursor = result.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
            if (string.IsNullOrEmpty(cursor)) break;
        }

        var merged = new StringBuilder("{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"tools\":[");
        merged.Append(string.Join(",", tools));
        merged.Append("]}}");
        return merged.ToString();
    }

    private static int CountToolEntries(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("result", out var result)) return -1;
            if (!result.TryGetProperty("tools", out var tools)) return -1;
            return tools.GetArrayLength();
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>Pulls content[0].text out of a tools/call reply and reports the isError flag.</summary>
    private static (string? Payload, bool IsError) UnwrapToolResult(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("result", out var result)) return (null, true);

            var isError = result.TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;
            if (!result.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array || content.GetArrayLength() == 0)
                return (null, isError);

            var first = content[0];
            var text = first.TryGetProperty("text", out var value) ? value.GetString() : null;
            return (text, isError);
        }
        catch
        {
            return (null, true);
        }
    }

    /// <summary>
    /// Reads a string array out of a tools/call payload at the given property path, e.g.
    /// <c>ReadStringArray(payload, "config", "PlayerStats")</c>. Returns null when any hop is
    /// missing or not the expected shape, so a caller can distinguish "absent" from "empty".
    /// </summary>
    private static string[]? ReadStringArray(string json, params string[] path)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var current = document.RootElement;
            foreach (var hop in path)
            {
                if (current.ValueKind != JsonValueKind.Object ||
                    !current.TryGetProperty(hop, out var next))
                    return null;
                current = next;
            }

            if (current.ValueKind != JsonValueKind.Array) return null;

            var values = new List<string>();
            foreach (var item in current.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return null;
                values.Add(item.GetString() ?? string.Empty);
            }

            return values.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "(empty)";
        var line = text.Split('\n')[0].Trim();
        return line.Length > 200 ? line[..200] + "..." : line;
    }

    /// <summary>Same as <see cref="FirstLine"/> but with a caller-chosen truncation width.</summary>
    private static string FirstLine(string? text, int width)
    {
        if (string.IsNullOrEmpty(text)) return "(empty)";
        var line = text.Split('\n')[0].Trim();
        return line.Length > width ? line[..width] + "..." : line;
    }
}

/// <summary>
/// The DispatchProxy subclass every synthesized service is generated from. Must be
/// public: the proxy type is emitted at runtime into its own assembly, which cannot
/// see internal types of this one.
/// </summary>
public class ServiceProxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?>? Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null) return null;
        if (Handler is not null) return Handler(targetMethod, args);
        return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }
}
