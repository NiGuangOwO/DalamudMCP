# ImGui virtual input / ImGui 虚拟输入

`imgui_*` operates the shared Dear ImGui context without moving, restoring, focusing, or capturing the Windows cursor. Native Atk controls use the separate addon tools. For read-only layout and draw inspection, see [ImGui metrics](imgui-metrics.md).

`imgui_*` 操作共享 Dear ImGui 上下文，不移动、拉回或捕获系统鼠标，也不激活系统窗口。原生 Atk 界面使用 addon 工具；只读布局与绘制检查见[布局与绘制诊断](imgui-metrics.md)。

## Observe and guard / 观察与校验

1. Read `imgui_windows` for the exact window name, coordinate space (client- or desktop-relative depending on viewport config), `scroll`, and `scrollMax`.
2. Read `imgui_state` for `physicalCursor`, `mousePos`, `inputScheduler` (frame readiness, pending jobs, owned keys, last outcome), and `modifiers`.
3. Mouse click/scroll and keyboard/text tools accept `expectedWindow` and `expectedId` (hovered ID for mouse, active ID for keyboard). Text input also locks the first active text-field ID.
4. Check `completed`, `cancelled`, `reason`, and `cleanupConfirmed`, then verify plugin state. `physicalCursorStart/End` and `physicalCursorUnchanged` report observed positions; `systemCursorMoved=false` means no OS cursor warp was requested.

先用 `imgui_windows` 获取窗口名、坐标系与滚动范围，再用 `imgui_state` 查看光标、调度器与修饰键状态。点击/滚动/键盘/文本工具支持 `expectedWindow` 与 `expectedId`（鼠标校验悬停 ID，键盘校验活动 ID；文本输入还会锁定首个活动输入框 ID）。返回后检查 `completed`、`cancelled`、`reason`、`cleanupConfirmed` 并验证插件实际状态。

## Scheduling and interruption / 调度与中断

`NewFramePre` runs after the backend submits physical input and before ImGui consumes it. Pointer jobs override only position/viewport for the current frame; button/key press and release are separate frame steps. `NewFramePost` confirms consumption and cleanup. The scheduler never sets `WantSetMousePos` or forces `AppAcceptingEvents` on.

Any physical cursor movement, held physical key/button, queued key-down/text/wheel/focus event, foreground-window change, or mutation-gate closure interrupts active input and cancels queued jobs. Only agent-owned keys/buttons are released; user-held inputs are preserved. An existing different `WantSetMousePos` owner causes refusal. If event acceptance drops mid-job, cleanup clears only agent-owned state.

`imgui_key down=true` grants a 50–2000 ms lease (`holdMs`, default 1000); send the matching up promptly. Expiry, interruption, and cancellation release the lease. Unowned key-up requests are refused.

物理鼠标移动、按键/按钮、输入事件、前台窗口切换或变更权限关闭会中断任务并取消队列；仅释放 agent 持有的键和按钮，保留用户物理输入。`imgui_key down=true` 租约范围 50–2000 ms（默认 1000 ms），到期或中断自动释放。

## Cancellation and limits / 取消与边界

- `imgui_cancel_input` (mutation-gated) cancels queued/active jobs and releases owned leases. Concurrent HTTP requests can interrupt running jobs; automatic human-input preemption works regardless of concurrency.
- Max 8 queued jobs and 8 cancellation waiters. Mutating jobs: max 256 steps, 5 s deadline (text: 10 s); read-only frame waits: 30 s. Queue time counts toward the deadline.
- Hover scans cap at 256 cells (further bounded by frame budget).
- Stopped frames report `cleanupConfirmed=false` on timeout/cancellation; pending cleanup runs first when frames resume. Unload queues releases and removes callbacks.
- `moveCursor=true` is refused. Legacy `restoreCursor` is accepted and ignored.
- The SDK text queue is 16-bit: CJK works; supplementary Unicode (e.g., many emoji) is refused before dispatch. Text targets active ImGui text fields only.
- The shared context has one pointer, focus, and active widget—prefer a plugin's discovered command or IPC when available.

停帧超时/取消返回 `cleanupConfirmed=false`，恢复帧循环后先执行清理。`moveCursor=true` 被拒绝，`restoreCursor` 被忽略。SDK 文本队列为 16 位，支持 CJK，拒绝补充平面 Unicode。若插件已有通过运行时发现的命令或 IPC，优先使用。

## Verification / 验证

`tests/ImGuiInputTest` runs the scheduler, tool handlers, and installed native ImGui library in an isolated context (buttons, checkboxes, text buffers, scrolling, modifier chords, reconciliation, interruption, cancellation, queue bounds, deadlines, callback removal).
