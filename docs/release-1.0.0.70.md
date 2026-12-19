## 简体中文

本次版本针对全仓库 7 个子系统的代码审查发现进行了集中修复与安全加固，涵盖协议与传输安全、原生内存探针与 Hook 安全、网络抓包与战斗记录、原生 UI 与 ImGui 输入、游戏数据/冷却/任务/装备查询，以及构建、CI 与发布流水线。

### 主要修复

- **HTTP / MCP 协议、安全与核心生命周期**：
  - `MiniHttp` 移除通配 CORS 响应头，增加连接数上限（64）、活跃连接追踪与停止清理、keep-alive 管线字节保留、头部/正文/空闲超时、重复头合并与冲突 `Content-Length` 拒绝，并重写分块传输解码（边界、溢出、trailer 与 CRLF 校验）。
  - `McpServer` 新增回环 `Host` 校验（`403 host_not_allowed`）、`Origin` 拒绝（`403 origin_not_allowed`）、`OPTIONS` 返回 `405`，令牌校验改用 `CryptographicOperations.FixedTimeEquals`，修复非字符串字段、批处理/单次 SSE 会话头、`GET /mcp` 缺失/未知会话区分、单读 SSE 取消、有界通知通道（256，`DropOldest`）及 20s 心跳、`tools/list` 游标校验与会话上限清理；提取 `McpInstructions.cs`。
  - `ToolRegistry` 返回 `InputSchema.DeepClone()`；`LocalMcpPeer` 在转发 Bearer 令牌前校验目标进程可执行文件匹配并设置连接池寿命；`DalamudMcpBridge` 增加 JSON 类型保护、重握手去重及多行 SSE `data:` 缓冲修复。
  - 加固 `Plugin.Dispose` 清理顺序与异常隔离，`ConfigWindow` 修复参数保存时机与重启状态提示，`GameThread` 增加超时取消与异常观测，`Localization` 保留客户端语言以支持 `auto` 回退，`IpcEndpointRegistry` 按 `(PluginName, MethodName)` 去重，`PushDataBuffer` 使用不可变快照并限制订阅数与键长，`ChatLogTools` 与 `DalamudLogHub` 修复显式 `null` 与卸载反注册容错。
- **内存探针、原生 Hook、运行时与插件管理**：
  - `MemoryProbe` 屏蔽保护位标志、严格区分可读/可写（含 `PAGE_GUARD` 与提交态校验）并改用严格 UTF-8 解码以启用 Latin-1 回退；`MemoryScan` 改为逐区域扫描并处理跨区拼接、溢出与类型转换。
  - `EventProbe`、`CallbackProbe` 与 `NativeDetour` 全面使用 `MemoryProbe` 验证指针/虚表、`VirtualProtect` + 原子交换、先快照后调用原函数、`inFlight` 退出等待，且禁止异常穿过反向 P/Invoke 边界。
  - `RuntimeObservations` 将清理操作移出锁外并隔离异常；`RuntimeCatalog`、`NativeAccess`、`RuntimeTools`、`AddonProbeTools`、`MemoryTools` 与 `StructTools` 加固数组元数据、句柄预算（`service_list` 返回 `service:<fullName>`）、开放泛型拒绝、溢出与长度校验。
  - `PluginManagementTools` 移除既有 `CS0618` `IsThirdParty` 警告（实现 0 警告构建）；`DevPluginTools`、`DevPluginBuildWaiter` 与 `DalamudInstallerBackend` 限制本地盘符 DLL 路径、增加加载超时与框架线程形状校验并容错缺失/不可读 DLL。
- **网络抓包、事件与战斗记录**：
  - `CombatRecorder` 在 `Stop()` 中保留 hook 直至 `Dispose()` 并等待 `inFlight`，重置期限状态，状态移除键扩展为 `(TargetId, StatusId, SourceId)`，使用唯一临时文件异步导出；`PacketHookSource` 增加原子读取与异常隔离。
  - `CharacterCastRead`、`CharacterStatusRead` 与 `CombatFrameReader` 加固虚表与可执行地址探针及 `actor.IsValid()` 检查；`CombatArchive` 与 `CombatOutcomeGuard` 修复原子快照、删除容错与 `fight is null` 语义。
  - `EventHub` / `EventTools` / `EventBuffer` / `EventCollector` 加固停止令牌传播、单定时器等待、显式 `null` 处理及节流状态基线更新；`PacketCapture` 实现无锁 `Stop()`；`OpcodeCatalog`、`PacketSchemaUpdates`、`NetworkStartupUpdates` 与 `PacketSchemas` 修复锁外文件移动与回调、资源释放竞态及数组分支结构条件。
- **原生 UI、ImGui 输入、截图、聊天、寻路与控制**：
  - `AddonDispatchTools` 与 `NativeUiReadTest` 兼容国服 SDK（`TablesByAddon` 与 `<AtkUnitBase>k__BackingField`）；`UiTools`、`CallbackTools`、`AddonButtonWorkflow`、`NativeAddonCheckpoint`、`AddonModelTools`、`AddonSemanticActions`、`TextInputTools`、`CheckboxTools`、`ContextMenuTools`、`DropdownTools`、`ListRowTools` 与 `NumericInputTools` 全面加固 `MemoryProbe` 校验、可执行性探针、跨线程竞态消除、预期 `addonId` 绑定及 `SelectString` 校验。
  - `ImGuiInputBatch`、`ImGuiInputScheduler` 与 `ImGuiInputTools` 修复子动作状态重置、hook 回滚、取消排空、异常隔离、键位租约、有限浮点校验（`OptionalFiniteFloat`）及窗口句柄获取；`VisualInputTools` 与 `WindowCaptureProcess` 增加 FIFO 缓存驱逐、区域类型校验、受控命令派发与进程退出清理。
  - `TeleportTools`、`ActionReadyWorkflow`、`ChatTools`、`NavmeshBridge`、`ControlTools`、`MapTools` 与 `MapQueryTools` 修复空匹配拒绝、`attempted`/`latest` 原子发布、控制字符拒绝、异步 `reload` 预校验、`vnavmesh.SimpleMove.PathfindInProgress` / `PathfindCancelAll` 支持、严格整数范围与目标可选择性/应用结果校验及地图边界防护。
- **游戏数据、冷却、任务、套装、兵装库与物品统计**：
  - `DataTools` 支持 `SubrowExcelSheet` 搜索与读取（含可选 `subrowId`）、在 `max + 1` 处提前停止扫描并缓存编译属性访问器、`GetTerritory` 优先匹配 `PlaceName`、`SheetInfo` 通过 `SheetAttribute` 规范化表名；`ClientTools` 优先返回 `PlaceName`。
  - `QuestTools` 在 `Available` 中保留可重复任务，并在 `FindByName` 中缓存规范化名称且仅在主语言无结果时回退其他语言；`CooldownTools` 仅在无 `AdditionalCooldownGroup` 时省略 GCD 组，补查附加冷却组、过滤 `IsPlayerAction` 与 `GetAdjustedActionId` 并缓存职业元数据。
  - `ItemStatSlotRead`、`ItemStatData` 与 `ItemStatTools` 传递 `item.Flags`、跳过圣遗物/不可镶嵌物品异常魔晶石字节并标注 `materiaComplete = false`、补齐格挡率/格挡（17/18）属性并处理显式 `null`。
  - `ArmouryContextMenu` 与 `ArmouryTools` 新增 `IsReady()` 门控并在切换角色时同时清理 `pending` 与 `targetBefore`；`GearsetTools` 将检查/查询移入框架线程并用 `SemaphoreSlim` 串行化切换；`ItemHoldings`、`ItemHoldingsTools`、`PartyRosterTools` 与 `ReadOnlyArguments` 限制 `itemId <= 999999` 并一致处理显式 `null`；`InventoryTools` 的装备槽位改为整数输出。
- **构建系统、指引同步、发布流水线、CI 与测试工具**：
  - `DalamudMCP.csproj` 使用 `$(CaptureShell)`（Windows 默认 `powershell.exe -ExecutionPolicy Bypass`）；`build-window-capture.ps1` 按版本正则过滤 MSVC 目录。
  - `sync_skill.py` 将二进制解码错误与非对象状态判为 `conflict`，写入 PID/UTC 时间戳锁文件并在 Windows 上使用 `OpenProcess`/`GetExitCodeProcess` 实现安全陈旧锁回收；`update-guidance-baselines.py` 指定 UTF-8、禁转义并按扩展名过滤。
  - `release_pipeline.py` 新增分页草稿查询（拒绝同标签多草稿）、上传前删除 `starter` 残留资产、禁止对非幂等 `POST` 盲重试、捕获 `IncompleteRead`/超时、校验桥接 ZIP 与 `payload.json` 一致性、校验既有 `release-provenance.json`、`sys.dont_write_bytecode` 隔离、`git push` UTF-8 错误输出以及 `plan` 阶段双语发布说明预校验。
  - `.github/workflows/build.yml` 与 `release.yml` 将全部 5 个 GitHub Actions 固定至完整提交 SHA，增加 SDK 下载重试与 ZIP 校验、`AgentGuidancePack` 退出码检查，并在 CI 中补充扩展离线测试套件。
  - 新增 `tests/Directory.Build.props` 并将 6 个测试 `.csproj` 与 7 个测试 `Program.cs` 改为可移植的 `DALAMUD_HOME` → `XIVLauncherCN` → `XIVLauncher` SDK 解析；修复 `LoadabilityCheck` 真正校验 `EnglishTable`/`ChineseTable` 键集合与非空值、加固 `test_sync.py` 与 `run-interop.ps1`，并补充 `test_sync.py` 与 `ReleasePipelineTest` 回归测试。

### 离线验证结果

- 构建（均 **0 警告、0 错误**）：
  - `src/DalamudMCP/DalamudMCP.csproj` Debug / Release
  - `bridge/DalamudMcpBridge/DalamudMcpBridge.csproj` Release
- C# 与 Python 离线测试：
  - `ProtocolSmokeTest` 98/98、`BridgeSmokeTest` 57/57
  - `CombatRecordingTest` 25/25 诊断 + 8/8 结果关联
  - `AddonModelTest` 49/49、`NativeUiReadTest` 280/280、`AddonGeometryTest` 26/26、`AddonQueryTest` 25/25
  - `PluginLoadTest` 313/313（205 个工具 schema 验证通过）、`LoadabilityCheck` 63/63
  - `ScreenshotTest` 32/32、`ImGuiInputTest` 64/64、`ChatInputTest` 8/8
  - `ArmouryTransferTest` 49/49、`ItemHoldingsTest` 46/46、`ReadOnlyStateTest` 52/52
  - `NetworkPacketTest` 414/414、`BuildIdentityTest` 3/3、`StatusSlotTest` 7/7
  - `DevPluginTest` 120/120、`DalamudLogTest` 20/20、`IpcArgumentTest` 19/19、`SignatureScanTest` 9/9、`RuntimeTest` 26/26
  - `AgentGuidanceTest`（C#）22/22、`tests/AgentGuidanceTest/test_sync.py` 26/26、`tests/ReleasePipelineTest` 18/18
  - `build/update-guidance-baselines.py` 记录 64 个历史 Skill 基线

### 限制

- 本次发布未启动游戏客户端，未执行游戏内真实交互与运行时端到端验证。
- 本地国服 Dalamud SDK 缺失 `Dalamud.Configuration.ThirdPartyRepoSettings`，`PluginInstallerTest` 在本地环境无法通过。
- 本地未安装 Visual Studio C++ 构建工具，`src/WindowCapture` 未变更且本地构建复用了 SHA-256 校验一致的缓存 `dalamud-mcp-capture.exe`；GitHub Actions `windows-2022` 会从源码重新编译该二进制并校验发布产物。
- 本地未找到游戏 `sqpack` 目录，`ReadOnlyStateTest` 中的真实游戏数据检查按预期跳过。

## English

This release addresses verified findings from a full 7-subsystem repository code review, hardening protocol and transport security, native memory probing and hooks, network capture and combat recording, native UI and ImGui input, game data/cooldown/quest/equipment tools, and the build, CI, and release pipeline.

### Key Fixes

- **HTTP / MCP Protocol, Security & Core Lifecycle**:
  - `MiniHttp`: removed wildcard CORS headers; added a 64-connection cap, active socket tracking closed on stop, pipelined keep-alive byte preservation, header/body/idle timeouts, duplicate-header merging with conflicting `Content-Length` rejection, and a rewritten chunked decoder with bounds, overflow, trailer, and CRLF checks.
  - `McpServer`: added loopback `Host` validation (`403 host_not_allowed`), `Origin` rejection (`403 origin_not_allowed`), `405` for `OPTIONS`, constant-time bearer checks via `CryptographicOperations.FixedTimeEquals`, strict string guards, session headers on batch and one-shot SSE replies, distinct `GET /mcp` missing/unknown session statuses, single active SSE reader cancellation, bounded notification channel (256, `DropOldest`) with 20s keepalive, `tools/list` cursor validation, and session cap pruning. Extracted `McpInstructions.cs`.
  - `ToolRegistry` returns `InputSchema.DeepClone()`; `LocalMcpPeer` verifies the peer executable before forwarding bearer tokens and sets pooled connection lifetime; `DalamudMcpBridge` adds JSON type guards, duplicate re-handshake prevention, and multi-line SSE `data:` buffering.
  - Hardened `Plugin.Dispose` ordering and exception containment, `ConfigWindow` save timing and restart status reporting, `GameThread` cancellation and fault observation, `Localization` `auto` fallback to stored client language, `IpcEndpointRegistry` `(PluginName, MethodName)` deduplication, `PushDataBuffer` immutable snapshots with subscription/key limits, `ChatLogTools` explicit `null` handling, and `DalamudLogHub` disposal guards.
- **Memory Probes, Native Hooks, Runtime & Plugin Management**:
  - `MemoryProbe`: masked protection flags, strict readable/writable checks (guard and commit state), and strict UTF-8 decoding so Latin-1 fallback actually triggers; `MemoryScan` scans region by region with seam stitching, overflow-safe bounds, and typed numeric comparisons.
  - `EventProbe`, `CallbackProbe`, and `NativeDetour`: validate pointers/vtables via `MemoryProbe`, use `VirtualProtect` + atomic swaps, snapshot arguments before invoking originals, wait for in-flight calls on disable, and contain all exceptions before crossing reverse-P/Invoke boundaries.
  - `RuntimeObservations` runs cleanups outside the lock with per-item containment; `RuntimeCatalog`, `NativeAccess`, `RuntimeTools`, `AddonProbeTools`, `MemoryTools`, and `StructTools` harden synthetic member tokens, handle exhaustion (`service_list` emits `service:<fullName>`), open-generic rejection, overflow, and buffer length checks.
  - `PluginManagementTools` removed both `CS0618` `IsThirdParty` warnings (clean 0-warning builds); `DevPluginTools`, `DevPluginBuildWaiter`, and `DalamudInstallerBackend` enforce local-drive DLL paths, bounded load timeouts, framework-thread shape validation, and graceful handling of missing/unreadable DLLs.
- **Network Capture, Events & Combat Recording**:
  - `CombatRecorder` retains its hook across `Stop()` until `Dispose()` with an in-flight wait, resets deadlines, keys status removals by `(TargetId, StatusId, SourceId)`, and exports asynchronously via unique temp files; `PacketHookSource` adds volatile reads and exception containment.
  - `CharacterCastRead`, `CharacterStatusRead`, and `CombatFrameReader` guard vtable and executable-target reads plus `actor.IsValid()`; `CombatArchive` and `CombatOutcomeGuard` fix atomic snapshots, delete error isolation, and `fight is null` final semantics.
  - `EventHub` / `EventTools` / `EventBuffer` / `EventCollector` propagate stop tokens, use a single delay timer, handle explicit JSON `null`, and update throttle baselines only on emit; `PacketCapture` provides lock-free `Stop()`; `OpcodeCatalog`, `PacketSchemaUpdates`, `NetworkStartupUpdates`, and `PacketSchemas` move file moves and callbacks outside locks, prevent disposal races, and preserve array-branch structure conditions.
- **Native UI, ImGui Input, Capture, Chat, Navigation & Control**:
  - `AddonDispatchTools` and `NativeUiReadTest` support the CN SDK layout (`TablesByAddon` and `<AtkUnitBase>k__BackingField`); `UiTools`, `CallbackTools`, `AddonButtonWorkflow`, `NativeAddonCheckpoint`, `AddonModelTools`, `AddonSemanticActions`, `TextInputTools`, `CheckboxTools`, `ContextMenuTools`, `DropdownTools`, `ListRowTools`, and `NumericInputTools` harden `MemoryProbe` and executability checks, remove cross-thread `JObject` mutation races, enforce expected `addonId` matching, and guard `SelectString` selection.
  - `ImGuiInputBatch`, `ImGuiInputScheduler`, and `ImGuiInputTools` reset per-action state, roll back failed hooks, drain cancellations, isolate callback errors, add `OptionalFiniteFloat`, and use `UiBuilder.WindowHandlePtr`; `VisualInputTools` and `WindowCaptureProcess` add FIFO eviction, region validation, framework-gated command dispatch, and bounded process shutdown.
  - `TeleportTools`, `ActionReadyWorkflow`, `ChatTools`, `NavmeshBridge`, `ControlTools`, `MapTools`, and `MapQueryTools` reject unmatched explicit targets/aetherytes, publish `attempted`/`latest` atomically, reject control characters, pre-validate async plugin `reload` commands, integrate `vnavmesh.SimpleMove.PathfindInProgress` / `PathfindCancelAll`, tighten integer range/targetability/applied-target verification, and guard map marker bounds and `SizeFactor`.
- **Game Data, Cooldowns, Quests, Gearsets, Armoury & Item Stats/Holdings**:
  - `DataTools` handles `SubrowExcelSheet` search and reads (optional `subrowId`), stops scanning at `max + 1`, caches compiled property getters, searches `PlaceName` first in `GetTerritory`, and canonicalizes sheet names via `SheetAttribute`; `ClientTools` prefers `PlaceName`.
  - `QuestTools` preserves repeatable quests in `Available`, caches normalized quest names per language, and falls back to other languages only when the primary language returns no matches; `CooldownTools` omits the GCD group only when `AdditionalCooldownGroup == 0`, checks `GetAdditionalRecastGroup`, filters `IsPlayerAction` and `GetAdjustedActionId`, and caches per-`(jobId, inPvP)` metadata.
  - `ItemStatSlotRead`, `ItemStatData`, and `ItemStatTools` carry `item.Flags`, skip non-materia bytes on relic/unmeldable items (`materiaComplete = false`), include `BlockRate` (17) and `Block` (18) base stats, and treat explicit JSON `null` as omitted.
  - `ArmouryContextMenu` and `ArmouryTools` add `IsReady()` gating and clear both `pending` and `targetBefore` on character change; `GearsetTools` moves checks and sheet lookups onto the framework thread and serializes `Equip` with `SemaphoreSlim`; `ItemHoldings`, `ItemHoldingsTools`, `PartyRosterTools`, and `ReadOnlyArguments` cap `itemId` at `999999` and treat explicit JSON `null` as omitted; `InventoryTools` emits integer `slot` values for equipment.
- **Build System, Guidance Sync, Release Pipeline, CI & Tests**:
  - `DalamudMCP.csproj` uses `$(CaptureShell)` (defaulting to `powershell.exe -ExecutionPolicy Bypass` on Windows); `build-window-capture.ps1` filters MSVC directories by version regex.
  - `sync_skill.py` treats decode errors and non-object state as `conflict`, records PID/UTC metadata in lock files, and recovers stale locks on Windows via `OpenProcess`/`GetExitCodeProcess`; `update-guidance-baselines.py` uses UTF-8, disables path quoting, and filters by text extensions.
  - `release_pipeline.py` adds paginated draft-aware lookup (rejecting duplicate drafts), deletes `starter` assets before re-upload, avoids blind `POST` retries, catches `IncompleteRead`/timeouts, validates bridge ZIP and `payload.json` consistency, checks existing `release-provenance.json`, sets `sys.dont_write_bytecode`, decodes `git push` stderr as UTF-8, and validates bilingual release notes in `plan`.
  - `.github/workflows/build.yml` and `release.yml` pin all 5 GitHub Actions to full commit SHAs, add SDK download retry and ZIP validation, check `$LASTEXITCODE` after `AgentGuidancePack`, and expand CI with additional offline suites.
  - Added `tests/Directory.Build.props` and made 6 test `.csproj` files plus 7 test `Program.cs` files resolve SDK paths portably (`DALAMUD_HOME` -> `XIVLauncherCN` -> `XIVLauncher`); updated `LoadabilityCheck` to compare real `EnglishTable`/`ChineseTable` key sets and non-empty values; hardened `test_sync.py` and `run-interop.ps1`; added regression tests in `test_sync.py` and `ReleasePipelineTest`.

### Offline Validation

- Builds (**0 warnings, 0 errors**):
  - `src/DalamudMCP/DalamudMCP.csproj` Debug and Release
  - `bridge/DalamudMcpBridge/DalamudMcpBridge.csproj` Release
- Offline C# and Python test suites:
  - `ProtocolSmokeTest` 98/98, `BridgeSmokeTest` 57/57
  - `CombatRecordingTest` 25/25 diagnostics + 8/8 outcome correlation
  - `AddonModelTest` 49/49, `NativeUiReadTest` 280/280, `AddonGeometryTest` 26/26, `AddonQueryTest` 25/25
  - `PluginLoadTest` 313/313 (205 tool schemas validated), `LoadabilityCheck` 63/63
  - `ScreenshotTest` 32/32, `ImGuiInputTest` 64/64, `ChatInputTest` 8/8
  - `ArmouryTransferTest` 49/49, `ItemHoldingsTest` 46/46, `ReadOnlyStateTest` 52/52
  - `NetworkPacketTest` 414/414, `BuildIdentityTest` 3/3, `StatusSlotTest` 7/7
  - `DevPluginTest` 120/120, `DalamudLogTest` 20/20, `IpcArgumentTest` 19/19, `SignatureScanTest` 9/9, `RuntimeTest` 26/26
  - `AgentGuidanceTest` (C#) 22/22, `tests/AgentGuidanceTest/test_sync.py` 26/26, `tests/ReleasePipelineTest` 18/18
  - `build/update-guidance-baselines.py` recorded 64 pristine skill revisions

### Limitations

- No live game client was launched for this release; in-game runtime interactions were not tested end-to-end.
- The local CN Dalamud SDK does not include `Dalamud.Configuration.ThirdPartyRepoSettings`, so `PluginInstallerTest` cannot pass locally.
- Visual Studio C++ Build Tools are not installed on the local build machine; `src/WindowCapture` was unchanged and local builds reused the cached `dalamud-mcp-capture.exe` verified against `window-capture.sha256`. GitHub Actions `windows-2022` rebuilds the capture worker from source and verifies the release package.
- No game `sqpack` directory was available locally, so real-data checks in `ReadOnlyStateTest` were skipped as expected.
