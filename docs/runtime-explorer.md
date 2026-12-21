# Independent runtime tools / 独立运行时工具

These tools are implemented directly inside DalamudMCP with no dependency on DalamudCN's MCP service. Specialized tools remain available.

下列能力由 DalamudMCP 自身实现，不依赖 DalamudCN 自带 MCP；已有专用工具继续保留。

| Tools | Implementation and bounds / 实现与边界 |
| --- | --- |
| `service_list` | Already-constructed Dalamud services; does not instantiate missing ones. Follow `nextOffset` and release retained references. / 仅列出已构造服务；分页读取并释放引用。 |
| `object_access` | Loaded managed types, metadata-only `Describe`, field/property reads, collection projection/filtering, scalar/reference calls, writes, and `Task` status. Limits: 128 retained objects, 100 rows/page, 10000 scanned entries. Mutation-gated (getters may have side effects). / 托管类型与对象读写、集合筛选、调用及任务状态；受写入开关控制。 |
| `ffcs_index` / `ffcs_call` | Installed FFCS metadata, layouts, symbol patterns/resolution, and scalar/pointer wrappers. Refuses unresolved/ambiguous addresses and virtual/by-ref/struct-by-value calls. Borrowed `byte*` text: 4096 UTF-8 bytes, call lifetime only. / 发现并调用已安装 SDK 生成的原生包装，拒绝未验证签名。 |
| `mem_read` / `mem_write` | Raw/typed native reads with inline field paths/arrays (no implicit pointer dereference). Reads ≤64 KiB / 128 fields; writes ≤4096 bytes with committed/writable validation and readback; no page-protection changes. / 原始与结构化读写，不改页面保护，写入后回读。 |
| `mem_scan` | Explicit range ≤16 MiB, 1s budget, ≤16384 candidates, 8 sessions; pattern/value scans and 6 refinement modes. Check `complete` and skipped bytes. / 有界扫描与收敛，不扫描全进程。 |
| `observe` / `evidence` | Memory watches, resolved FFCS native hooks, managed prefixes (optional host-provided Harmony), and host events. Limits: ≤16 observers, 300s, ≤4096 records/observer, 1024 evidence rows. Native hooks accept scalar/pointer ABI (excluding `bool`) and capture arguments only. Auto-removed on gate closure, expiry, budget, or unload. / 内存、原生、托管及事件观察；仅采集参数，受时间、数量及卸载清理约束。 |
| `capture` | Client-area PNG capture via separate Windows Graphics Capture worker, plus same-image crops. Cache: 4 images, 64 MiB, 60s. Input requires a verified viewport (expires in 15s). / 独立进程客户区采集与裁剪；坐标输入需有效视口。 |
| `capture_game_screenshot` | Restored game window PNG capture (with optional border, matching-option cache fallback, deadlines, save path). Includes in-window overlays (`includeDalamudUi=false` refused); no desktop fallback. Windows may show a capture border. / 采集已还原游戏窗口，含覆盖层，不回退桌面。 |
| `input` | Structured Dear ImGui actions via the virtual pointer scheduler (drag, chords, text), preempted by manual input. Use verified callbacks/APIs for native game UI. / 仅用于插件 ImGui 界面。 |
| `data` | Convenience router to existing sheet/search/row tools. / 复用已有游戏数据工具。 |
| `control` / `trace` | State/thread IDs and latest 100 runtime-operation summaries (no process suspension; omits args/pixels). / 状态、线程 ID 与最近 100 条操作摘要。 |

## Workflow / 使用流程

1. Prefer specialized typed tools for ordinary game state and native UI text.
2. Discover a service/type, then `Describe` its members. IDs and object handles are scoped to the current plugin instance; rediscover after reload.
3. Confirm target and method contract before calling, writing, or observing.
4. Verify outcomes from resulting game/plugin state.
5. Remove observers, drop scans, and release object handles when done (`evidence` `Clear` is mutation-gated).

1. 普通状态与原生界面文字优先用专用工具。
2. 发现服务/类型后先 `Describe` 成员；重载后重新获取 ID 和对象句柄。
3. 调用、写入、观察前确认目标与方法契约。
4. 通过实际游戏/插件状态核验结果。
5. 完成后移除观察点、扫描会话并释放对象（`evidence` `Clear` 受写入开关控制）。

## Caveats / 注意事项

- Managed inlining can hide calls; native hooks affect timing and do not validate target lifetime/semantics.
- When the frame loop pauses, observer cleanup waits until ticks resume; capture times out without falling back to desktop pixels.
- 托管内联可能漏报；原生钩子影响时序。框架停止时观察清理延后至恢复；截图超时且不回退桌面。
