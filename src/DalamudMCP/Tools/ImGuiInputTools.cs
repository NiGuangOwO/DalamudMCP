using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>Bounded, user-preemptible input into the shared ImGui context. Never warps the OS cursor.</summary>
internal static partial class ImGuiInputTools
{
    private const int MaxGridCells = 256;
    private const int TextCharsPerFrame = 16;

    // ------------------------------------------------------------------
    // Registration
    // ------------------------------------------------------------------

    public static void Register(ToolRegistry registry, GameServices svc)
    {
        services = svc;
        Hook(svc);

        registry.Add(
            "imgui_query",
            "Query Dear ImGui state or windows",
            "Read Dear ImGui pointer/focus/scheduler state (state) or list Dear ImGui windows with bounds and flags (windows).",
            Json.SchemaWithEnum("action", new[] { "state", "windows" }, "Query operation.", true,
                ("contains", "string", "Window name substring (case-insensitive).", false),
                ("onlyActive", "boolean", "Active windows only (default false).", false),
                ("onlyVisible", "boolean", "Skip hidden/SkipItems windows (default false).", false),
                ("max", "integer", "Max windows (default 200).", false)),
            args => args.Value<string>("action") switch
            {
                "state" => ImGuiState(),
                "windows" => ImGuiWindows(args),
                _ => throw new ToolException("action must be one of: state, windows"),
            });

        var frameSchema = Json.SchemaWithEnum("action", new[] { "metrics", "layout", "wait" }, "Frame operation.", true,
            ("windowId", "integer", "Exact window ID for layout (from imgui_query windows).", false),
            ("childOffset", "integer", "Direct child/popup offset (default 0).", false),
            ("childLimit", "integer", "Max children 0-32 (default 16).", false),
            ("drawCommandOffset", "integer", "Draw command offset (default 0).", false),
            ("drawCommandLimit", "integer", "Max draw commands 0-64 (default 0).", false),
            ("includeMeshBounds", "boolean", "Inspect vertex/clip bounds (default false).", false),
            ("frames", "integer", "Frames to wait 1-600 (default 30).", false));
        var frameProps = (JObject)frameSchema["properties"]!;
        void SetFrameRange(string name, long max, int? fallback = null)
        {
            frameProps[name]!["minimum"] = 0;
            frameProps[name]!["maximum"] = max;
            if (fallback is int v) frameProps[name]!["default"] = v;
        }
        SetFrameRange("windowId", uint.MaxValue);
        SetFrameRange("childOffset", int.MaxValue, 0);
        SetFrameRange("childLimit", 32, 16);
        SetFrameRange("drawCommandOffset", int.MaxValue, 0);
        SetFrameRange("drawCommandLimit", 64, 0);
        frameProps["includeMeshBounds"]!["default"] = false;
        registry.AddAsync(
            "imgui_frame",
            "Read Dear ImGui frame metrics, layout, or wait",
            "Read completed-frame metrics (metrics), window layout/draw commands (layout), or wait N ImGui frames (wait).",
            frameSchema,
            args =>
            {
                switch (args.Value<string>("action"))
                {
                    case "metrics":
                        return ReadRenderedFrame(ImGuiMetricsTools.ReadMetrics);
                    case "layout":
                        var query = ImGuiMetricsTools.ParseLayoutQuery(args);
                        return ReadRenderedFrame(context => ImGuiMetricsTools.ReadWindowLayout(context, query));
                    case "wait":
                        return RunAsync(Prepare(JobWait(args), args));
                    default:
                        throw new ToolException("action must be one of: metrics, layout, wait");
                }
            });

        var inputSchema = Json.SchemaWithEnum("action",
            new[] { "mouse_move", "mouse_click", "mouse_scroll", "key_press", "key", "text", "hover_grid", "cancel" },
            "Input operation (Dear ImGui only; never moves OS cursor).", true,
            ("x", "number", "Target X.", false),
            ("y", "number", "Target Y.", false),
            ("button", "integer", "0 left (default), 1 right, 2 middle.", false),
            ("double", "boolean", "Double-click (default false).", false),
            ("deltaY", "number", "Vertical wheel delta (default -3).", false),
            ("deltaX", "number", "Horizontal wheel delta (default 0).", false),
            ("settleFrames", "integer", "Settle frames.", false),
            ("moveCursor", "boolean", "Legacy; true is refused.", false),
            ("restoreCursor", "boolean", "Legacy; ignored.", false),
            ("key", "string", "ImGui key name (e.g. Enter, Escape, A).", false),
            ("ctrl", "boolean", "Hold Ctrl.", false),
            ("shift", "boolean", "Hold Shift.", false),
            ("alt", "boolean", "Hold Alt.", false),
            ("down", "boolean", "Key state (true=down, false=up).", false),
            ("holdMs", "integer", "Auto-release lease 50-2000ms (default 1000).", false),
            ("text", "string", "UTF-8 text to type.", false),
            ("charsPerFrame", "integer", $"Chars/frame 1-{TextCharsPerFrame}.", false),
            ("x0", "number", "Grid left X.", false),
            ("y0", "number", "Grid top Y.", false),
            ("x1", "number", "Grid right X.", false),
            ("y1", "number", "Grid bottom Y.", false),
            ("cols", "integer", "Grid columns (default 8).", false),
            ("rows", "integer", "Grid rows (default 8).", false),
            ("expectedWindow", "string", "Expected ImGui window guard.", false),
            ("expectedId", "integer", "Expected hovered/active ID guard.", false));
        var inputProps = (JObject)inputSchema["properties"]!;
        inputProps["expectedId"]!["minimum"] = 0;
        inputProps["expectedId"]!["maximum"] = uint.MaxValue;
        inputProps["holdMs"]!["minimum"] = 50;
        inputProps["holdMs"]!["maximum"] = 2000;
        inputProps["holdMs"]!["default"] = 1000;
        registry.AddAsync(
            "imgui_input",
            "Inject bounded Dear ImGui input or cancel",
            "Send virtual pointer/keyboard/text/grid input to Dear ImGui (preempted by user input) or cancel active input.",
            inputSchema,
            args => args.Value<string>("action") switch
            {
                "mouse_move" => RunAsync(Prepare(JobMouseMove(args), args)),
                "mouse_click" => RunAsync(Prepare(JobMouseClick(args), args)),
                "mouse_scroll" => RunAsync(Prepare(JobMouseScroll(args), args)),
                "key_press" => RunAsync(Prepare(JobKeyPress(args), args)),
                "key" => RunAsync(Prepare(JobKey(args), args)),
                "text" => RunAsync(Prepare(JobText(args), args)),
                "hover_grid" => RunAsync(Prepare(JobHoverGrid(args), args)),
                "cancel" => CancelAsync(),
                _ => throw new ToolException("action must be one of: mouse_move, mouse_click, mouse_scroll, key_press, key, text, hover_grid, cancel"),
            },
            mutating: true);
    }

    // ------------------------------------------------------------------
    // Read-only snapshots
    // ------------------------------------------------------------------

    private static unsafe string? WindowName(ImGuiWindowPtr window) =>
        window.IsNull || window.Name == null ? null : Marshal.PtrToStringUTF8((nint)window.Name);

    /// <summary>Everything Dear ImGui knows about pointer, focus and capture right now.</summary>
    private static JObject Snapshot()
    {
        var ctx = ImGui.GetCurrentContext();
        var state = new JObject
        {
            ["frameCount"] = ctx.IsNull ? 0 : ctx.FrameCount,
            ["withinFrameScope"] = !ctx.IsNull && ctx.WithinFrameScope,
        };

        var io = ImGui.GetIO();
        state["displaySize"] = new JArray(io.DisplaySize.X, io.DisplaySize.Y);
        state["mousePos"] = new JArray(io.MousePos.X, io.MousePos.Y);
        state["mouseDelta"] = new JArray(io.MouseDelta.X, io.MouseDelta.Y);
        state["mouseDown"] = new JArray(io.MouseDown.ToArray().Select(d => (object)d).ToArray());
        state["mouseWheel"] = new JArray(io.MouseWheel, io.MouseWheelH);
        state["wantCaptureMouse"] = io.WantCaptureMouse;
        state["wantCaptureKeyboard"] = io.WantCaptureKeyboard;
        state["wantTextInput"] = io.WantTextInput;
        state["wantSetMousePos"] = io.WantSetMousePos;
        state["modifiers"] = new JObject { ["ctrl"] = io.KeyCtrl, ["shift"] = io.KeyShift,
            ["alt"] = io.KeyAlt, ["super"] = io.KeySuper };
        state["appAcceptingEvents"] = io.AppAcceptingEvents;
        state["inputScheduler"] = SchedulerState();
        var physical = ObservePhysicalInput();
        state["physicalCursor"] = physical.Available ? new JArray(physical.X, physical.Y) : null;
        state["systemCursorWarpSupported"] = false;

        if (!ctx.IsNull)
        {
            state["hoveredId"] = ctx.HoveredId;
            state["hoveredIdPreviousFrame"] = ctx.HoveredIdPreviousFrame;
            state["activeId"] = ctx.ActiveId;
            state["hoveredWindow"] = WindowName(ctx.HoveredWindow);
            state["hoveredWindowUnderMovingWindow"] = WindowName(ctx.HoveredWindowUnderMovingWindow);
            state["activeIdWindow"] = WindowName(ctx.ActiveIdWindow);
            state["navWindow"] = WindowName(ctx.NavWindow);
            state["mouseCursor"] = ctx.MouseCursor.ToString();
        }

        return state;
    }

    private static object ImGuiState()
    {
        if (ImGui.GetCurrentContext().IsNull)
            return Json.ToolError("Dear ImGui has no current context; the client UI is not up yet.");

        return Snapshot();
    }

    private static unsafe object ImGuiWindows(JObject args)
    {
        var ctx = ImGui.GetCurrentContext();
        if (ctx.IsNull)
            return Json.ToolError("Dear ImGui has no current context; the client UI is not up yet.");

        var contains = args["contains"]?.Value<string>();
        var onlyActive = args["onlyActive"]?.Value<bool>() ?? false;
        var onlyVisible = args["onlyVisible"]?.Value<bool>() ?? false;
        var max = Math.Clamp(args["max"]?.Value<int>() ?? 200, 1, 2000);

        var rows = new JArray();
        var total = 0;

        foreach (var window in ctx.Windows)
        {
            if (window.IsNull) continue;
            total++;

            var name = WindowName(window) ?? string.Empty;
            if (!string.IsNullOrEmpty(contains) &&
                name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            if (onlyVisible && (window.Hidden || window.SkipItems)) continue;
            if (onlyActive && !window.Active) continue;

            rows.Add(new JObject
            {
                ["name"] = name,
                ["id"] = window.ID,
                ["pos"] = new JArray(window.Pos.X, window.Pos.Y),
                ["size"] = new JArray(window.Size.X, window.Size.Y),
                ["sizeFull"] = new JArray(window.SizeFull.X, window.SizeFull.Y),
                ["contentSize"] = new JArray(window.ContentSize.X, window.ContentSize.Y),
                ["scroll"] = new JArray(window.Scroll.X, window.Scroll.Y),
                ["scrollMax"] = new JArray(window.ScrollMax.X, window.ScrollMax.Y),
                ["active"] = window.Active,
                ["wasActive"] = window.WasActive,
                ["hidden"] = window.Hidden,
                ["skipItems"] = window.SkipItems,
                ["collapsed"] = window.Collapsed,
                ["hasCloseButton"] = window.HasCloseButton,
                ["viewportOwned"] = window.ViewportOwned,
                ["lastFrameActive"] = window.LastFrameActive,
                ["focusOrder"] = window.FocusOrder,
                ["beginCount"] = window.BeginCount,
            });

            if (rows.Count >= max) break;
        }

        return new JObject
        {
            ["total"] = total,
            ["count"] = rows.Count,
            ["windows"] = rows,
        };
    }

    // -- step builders -------------------------------------------------

    private static Action<InjectionJob> StepMove(float x, float y) => job =>
    {
        job.Pointer = new System.Numerics.Vector2(x, y);
        ImGui.GetIO().AddMousePosEvent(x, y);
        job.InjectedEvents++;
        job.Trace.Add($"mousePos {x:0.##},{y:0.##}");
    };

    private static Action<InjectionJob> StepButton(int button, bool down) => job =>
    {
        if (down) ValidateTarget(job, false);
        ImGui.GetIO().AddMouseButtonEvent(button, down);
        if (down) job.Buttons.Add(button); else job.Buttons.Remove(button);
        job.InjectedEvents++;
        job.Trace.Add($"mouse{button} {(down ? "down" : "up")}");
    };

    private static Action<InjectionJob> StepWheel(float dx, float dy) => job =>
    {
        ValidateTarget(job, false);
        ImGui.GetIO().AddMouseWheelEvent(dx, dy);
        job.InjectedEvents++;
        job.Trace.Add($"wheel {dx:0.##},{dy:0.##}");
    };

    private static Action<InjectionJob> StepKey(ImGuiKey key, bool down) => job =>
    {
        if (down) ValidateTarget(job, true);
        if (!down && job.Kind == "key" && !HeldKeys.ContainsKey(key)) throw new ToolException("key is not agent-owned");
        ImGui.GetIO().AddKeyEvent(key, down);
        if (down) { job.Keys.Add(key); HeldKeys[key] = Environment.TickCount64 + job.HoldMs; heldBaseline ??= job.Baseline; SyncFrameWorkCountLocked(); }
        else { job.Keys.Remove(key); HeldKeys.Remove(key); SyncFrameWorkCountLocked(); }
        UpdateModifier(key);
        job.InjectedEvents++;
        job.Trace.Add($"key {key} {(down ? "down" : "up")}");
    };

    private static Action<InjectionJob> StepCapture(string label) => job =>
    {
        job.Result[label] = Snapshot();
        job.Trace.Add($"snapshot {label}");
    };

    private static void AddSettle(InjectionJob job, float x, float y, int frames)
    {
        for (var i = 0; i < frames; i++) job.Steps.Add(StepMove(x, y));
    }

    private static int ReadSettle(JObject args, int fallback, int min, int max) =>
        Math.Clamp(args["settleFrames"]?.Value<int>() ?? fallback, min, max);

    private static float RequireFloat(JObject args, string name)
    {
        var token = args[name];
        if (token is null || token.Type == JTokenType.Null)
            throw new ToolException($"missing required parameter: {name}");
        if (token.Type is not (JTokenType.Integer or JTokenType.Float))
            throw new ToolException($"{name} must be a number");
        var value = token.Value<float>();
        if (!float.IsFinite(value)) throw new ToolException($"{name} must be finite");
        return value;
    }

    private static float OptionalFiniteFloat(JObject args, string name, float fallback)
    {
        var token = args[name];
        if (token is null || token.Type == JTokenType.Null) return fallback;
        if (token.Type is not (JTokenType.Integer or JTokenType.Float))
            throw new ToolException($"{name} must be a number");
        var value = token.Value<float>();
        if (!float.IsFinite(value)) throw new ToolException($"{name} must be finite");
        return value;
    }

    // -- concrete jobs -------------------------------------------------

    private static InjectionJob JobMouseMove(JObject args)
    {
        var x = RequireFloat(args, "x");
        var y = RequireFloat(args, "y");
        var settle = ReadSettle(args, 2, 1, 240);

        var job = NewJob("mouse_move", settle + 2);


        job.Result["target"] = new JArray(x, y);

        AddSettle(job, x, y, settle);
        job.Steps.Add(StepCapture("state"));
        return job;
    }

    private static InjectionJob JobMouseClick(JObject args)
    {
        var hasPos = args["x"] is not null && args["x"]!.Type != JTokenType.Null
                  && args["y"] is not null && args["y"]!.Type != JTokenType.Null;
        var x = hasPos ? RequireFloat(args, "x") : 0f;
        var y = hasPos ? RequireFloat(args, "y") : 0f;
        var button = Math.Clamp(args["button"]?.Value<int>() ?? 0, 0, 4);
        var dbl = args["double"]?.Value<bool>() ?? false;
        var settle = ReadSettle(args, 3, 1, 240);

        var steps = (hasPos ? settle : 0) + (dbl ? 4 : 2) + 2;
        var job = NewJob("mouse_click", steps);


        job.Result["button"] = button;
        job.Result["double"] = dbl;
        if (hasPos) job.Result["target"] = new JArray(x, y);

        if (hasPos) AddSettle(job, x, y, settle);

        // Sample immediately before the press: this is the window/id the press will land in.
        job.Steps.Add(StepCapture("beforePress"));
        job.Steps.Add(StepButton(button, true));
        job.Steps.Add(StepButton(button, false));
        if (dbl)
        {
            job.Steps.Add(StepButton(button, true));
            job.Steps.Add(StepButton(button, false));
        }
        // One more frame so the final release has been applied before the end state is read.
        job.Steps.Add(StepCapture("afterRelease"));
        return job;
    }

    private static InjectionJob JobMouseScroll(JObject args)
    {
        var hasPos = args["x"] is not null && args["x"]!.Type != JTokenType.Null
                  && args["y"] is not null && args["y"]!.Type != JTokenType.Null;
        var x = hasPos ? RequireFloat(args, "x") : 0f;
        var y = hasPos ? RequireFloat(args, "y") : 0f;
        var dx = OptionalFiniteFloat(args, "deltaX", 0f);
        var dy = OptionalFiniteFloat(args, "deltaY", -3f);
        var settle = ReadSettle(args, 2, 1, 240);

        var job = NewJob("mouse_scroll", (hasPos ? settle : 0) + 3);


        job.Result["delta"] = new JArray(dx, dy);

        if (hasPos) AddSettle(job, x, y, settle);
        job.Steps.Add(StepCapture("beforeWheel"));
        job.Steps.Add(StepWheel(dx, dy));
        job.Steps.Add(StepCapture("afterWheel"));
        return job;
    }

    private static ImGuiKey ParseKey(JObject args)
    {
        var name = args["key"]?.Value<string>();
        if (string.IsNullOrWhiteSpace(name))
            throw new ToolException("missing required parameter: key");
        if (!Enum.TryParse<ImGuiKey>(name, ignoreCase: true, out var key) || VirtualKey(key) < 0)
            throw new ToolException(
                $"unknown ImGui key '{name}'. Use Dear ImGui key names such as A, Enter, Escape, " +
                "Tab, Space, Delete, LeftArrow, F1, LeftCtrl.");
        return key;
    }

    private static InjectionJob JobKeyPress(JObject args)
    {
        var key = ParseKey(args);
        var ctrl = args["ctrl"]?.Value<bool>() ?? false;
        var shift = args["shift"]?.Value<bool>() ?? false;
        var alt = args["alt"]?.Value<bool>() ?? false;

        var mods = new List<ImGuiKey>();
        if (ctrl && key != ImGuiKey.LeftCtrl) mods.Add(ImGuiKey.LeftCtrl);
        if (shift && key != ImGuiKey.LeftShift) mods.Add(ImGuiKey.LeftShift);
        if (alt && key != ImGuiKey.LeftAlt) mods.Add(ImGuiKey.LeftAlt);

        var job = NewJob("key_press", mods.Count * 2 + 3);
        job.Result["key"] = key.ToString();
        job.Result["modifiers"] = new JArray(mods.Select(m => (object)m.ToString()).ToArray());

        foreach (var mod in mods) job.Steps.Add(StepKey(mod, true));
        job.Steps.Add(StepKey(key, true));
        job.Steps.Add(StepKey(key, false));
        foreach (var mod in mods) job.Steps.Add(StepKey(mod, false));
        job.Steps.Add(StepCapture("state"));
        return job;
    }

    private static InjectionJob JobKey(JObject args)
    {
        var key = ParseKey(args);
        var down = args["down"]?.Value<bool>()
            ?? throw new ToolException("missing required parameter: down");

        var job = NewJob("key", 3);
        job.Result["key"] = key.ToString();
        job.Result["down"] = down;
        job.Steps.Add(StepKey(key, down));
        job.Steps.Add(StepCapture("state"));
        return job;
    }

    private static InjectionJob JobText(JObject args)
    {
        var text = args["text"]?.Value<string>();
        if (string.IsNullOrEmpty(text))
            throw new ToolException("missing required parameter: text");

        var perFrame = Math.Clamp(
            args["charsPerFrame"]?.Value<int>() ?? TextCharsPerFrame, 1, TextCharsPerFrame);

        var chunks = new List<List<Rune>>();
        var current = new List<Rune>();
        foreach (var rune in text.EnumerateRunes())
        {
            // The installed SDK exposes InputQueueCharacters as ImVector<ushort> (ImWchar16).
            if (rune.Value > ushort.MaxValue)
                throw new ToolException("This ImGui build uses 16-bit characters; supplementary Unicode is unsupported.");
            current.Add(rune);
            if (current.Count < perFrame) continue;
            chunks.Add(current);
            current = new List<Rune>();
        }
        if (current.Count > 0) chunks.Add(current);

        if (chunks.Count > 256) throw new ToolException("text exceeds the 4096-character input budget");
        var job = NewJob("text", chunks.Count + 2);
        job.Result["text"] = text;
        job.Result["runeCount"] = text.EnumerateRunes().Count();
        job.Result["frames"] = chunks.Count;

        job.Steps.Add(StepCapture("beforeText"));
        foreach (var chunk in chunks)
        {
            var local = chunk;
            job.Steps.Add(j =>
            {
                ValidateTarget(j, true);
                var io = ImGui.GetIO();
                foreach (var rune in local)
                {
                    io.AddInputCharacter(rune);
                    j.InjectedEvents++;
                }
                j.Trace.Add($"chars {local.Count}");
            });
        }
        job.Steps.Add(StepCapture("afterText"));
        return job;
    }

    private static InjectionJob JobHoverGrid(JObject args)
    {
        var x0 = RequireFloat(args, "x0");
        var y0 = RequireFloat(args, "y0");
        var x1 = RequireFloat(args, "x1");
        var y1 = RequireFloat(args, "y1");
        var cols = Math.Clamp(args["cols"]?.Value<int>() ?? 8, 1, 256);
        var rows = Math.Clamp(args["rows"]?.Value<int>() ?? 8, 1, 256);
        var settle = ReadSettle(args, 1, 1, 10);

        if (cols * rows > MaxGridCells)
            throw new ToolException(
                $"grid too large: {cols}x{rows} exceeds the {MaxGridCells}-cell limit per call.");

        var job = NewJob("hover_grid", (settle + 1) * cols * rows + 2);
        job.Result["rect"] = new JArray(x0, y0, x1, y1);
        job.Result["cols"] = cols;
        job.Result["rows"] = rows;

        var cells = new JArray();
        job.Result["cells"] = cells;

        for (var r = 0; r < rows; r++)
        {
            var cy = rows == 1 ? y0 : y0 + (y1 - y0) * r / (rows - 1);
            for (var c = 0; c < cols; c++)
            {
                var cx = cols == 1 ? x0 : x0 + (x1 - x0) * c / (cols - 1);
                var px = cx;
                var py = cy;

                for (var s = 0; s < settle; s++) job.Steps.Add(StepMove(px, py));

                job.Steps.Add(j =>
                {
                    var snap = Snapshot();
                    cells.Add(new JObject
                    {
                        ["x"] = px,
                        ["y"] = py,
                        ["hoveredWindow"] = snap["hoveredWindow"],
                        ["hoveredId"] = snap["hoveredId"],
                        ["hoveredIdPreviousFrame"] = snap["hoveredIdPreviousFrame"],
                        ["activeId"] = snap["activeId"],
                        ["wantCaptureMouse"] = snap["wantCaptureMouse"],
                    });
                });
            }
        }

        job.Steps.Add(StepCapture("endState"));
        return job;
    }

    private static InjectionJob JobWait(JObject args)
    {
        var frames = Math.Clamp(args["frames"]?.Value<int>() ?? 30, 1, 600);
        var job = NewJob("wait", frames + 1);
        job.Passive = true;
        job.Result["frames"] = frames;

        for (var i = 0; i < frames; i++) job.Steps.Add(j => j.Trace.Add("tick"));
        job.Steps.Add(StepCapture("state"));
        return job;
    }

}
