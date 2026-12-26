## 简体中文

优化三大常驻 `Framework.Update` 后台采集模块（`EventCollector`、`ItemHoldingsTools`、`CombatRecorder`）及其底层内存读取辅助类在游戏主线程上的性能，减少高频 Win32 系统调用、无节流全表扫描与 GC 堆分配。所有 MCP 工具签名、返回契约、安全守卫及既有行为保持不变。

### 主要改动

- **零分配守卫内存读取（`MemoryProbe.cs`）**：
  - 缓存进程伪句柄 `CurrentProcess` 并新增指针版 `ReadProcessMemory` 重载。
  - 新增内部值类型 `RegionSpan` 与零分配 `TryQuery`，`Query` 与 `TryReadBytes` 内部复用该路径，消除热路径上的 `RegionInfo` 和 `ProtectionText` 分配。
  - 新增 `TryReadValue<T>`（直接写入目标内存、严格保留跨页截断的 `"incomplete"` 错误文本）和 `TryReadExactInto(address, Span<byte>)`，并将 `TryReadStruct<T>` 委托给 `TryReadValue<T>`。
- **只读虚表缓存与合并角色状态读取（`CharacterCastRead.cs`、`CharacterStatusRead.cs`）**：
  - 按字段偏移仅读取单个函数指针槽位（8 字节），不再每次拷贝整个 `Character.CharacterVirtualTable`。
  - 仅在 `!slotRegion.Writable`（如 `.rdata` 只读段）且目标函数指针可执行时写入有界只读缓存（上限 64 项）；可写内存页始终重新读取校验。
  - 新增 `CharacterCombatRead.TryRead`，对同一角色共享一次虚表指针读取并同时获取 `CastInfo` 与 `StatusManager`。
- **战斗记录热路径优化（`CombatRecording.cs`、`CombatRecorder.cs`）**：
  - 保留 `CombatRecording.Record` 深拷贝契约，新增 `RecordOwned` 免拷贝接管内部新建事件，并用零分配递归字节估算 `EstimateUtf8JsonBytes` 替代热路径上的 `ToString(Formatting.None)` 字符串序列化。
  - 使用 `Environment.TickCount64` 替代热路径 `DateTimeOffset.UtcNow`（兼容外部直接设置 `deadline` UTC 时间戳的回退检查）。
  - 复用 `currentStatuses`、`unavailableActors`、`staleStatuses`、`staleCasts` 集合，移除每 100ms 采样中的 LINQ 与 `.ToArray()` 分配；仅在队列非空时调用 `Drain()`；`scope=local` 且无召唤物/搭档时直接采样自身而不遍历 `ObjectTable`。
- **事件采集热路径优化（`EventCollector.cs`）**：
  - 引入不可变 `CompiledConfig` 与 `volatile` 无锁快照读，消除每帧 6 次 `lock` 和十余次字符串列表 `Contains`。
  - 使用 `Environment.TickCount64`、固定槽位节流数组 `lastEventTick[]`、延迟 UTC 时间戳及 `Vector3.DistanceSquared` 判断。
  - 对周围对象与 FATE 启用节流前置与低频扫描（`Clamp(ThrottleMs, 50, 250)`），复用双缓冲集合与单遍 `ObjectTable` 扫描，消除命中变化时的二次全表遍历；`DutyState` 低频每 250ms 检查一次。
- **物品持有后台采样优化（`InventoryContainerRead.cs`、`ItemHoldingsTools.cs`）**：
  - 新增复用缓冲区的 `InventoryContainerRead.TryRead(..., ref byte[] scratch, ...)` 重载，保留原有 5 参数签名与 `Query` 实时全量语义。
  - 雇员 UI 未打开时跳过 `RetainerManager` 读取；后台路径复用缓冲区且不构造全量雇员列表，仅按需缓存当前选中雇员名称；未加载容器直接早退不分配对象。
  - 雇员/鞍囊 UI 打开（及鞍囊刚关闭边缘帧）维持 1000ms 采样，均关闭且已完成初始检查后放宽至 5000ms。

### 验证结果

- **本地构建**：
  - 递增版本号前，`src/DalamudMCP/DalamudMCP.csproj` Debug 与 Release 构建通过（0 错误）；未改动 `WindowCapture.cpp`。递增版本号后本地因缺少 VS 2022 C++ 工具链未重跑 `BuildCaptureWorker`，最终 `1.0.0.76` 打包由 `windows-2022` 上的 `release.yml` 完成。
- **离线回归测试**：
  - `CombatRecordingTest`：28/28、`Archive: 21/21`、`combat diagnostics: 31/31`、`combat outcome: 8/8` 全部通过（含新增 `RecordOwned`、`EstimateUtf8JsonBytes` 精确字节对比、可写虚表防污染与只读虚表缓存测试）。
  - `ItemHoldingsTest`：51/51 全部通过（含新增 `scratch` 复用缓冲区扩容、隔离与保护页边界测试）。
  - `NativeUiReadTest`：283/283 全部通过（含新增 `MemoryProbe.TryReadValue<T>` 跨页 `"incomplete"` 拦截测试）。
  - `ProtocolSmokeTest`：129/129 全部通过。
  - `PluginLoadTest`：322/322 全部通过（含 `timed capture expires even while the mutation gate is closed` 与 `event_config` 端到端检查）。
- **正式发布流水线**：推送 `main` 后由 `release.yml`（`plan` → `build` → `publish` → `sync`）构建、发布并校验 Release 与 `NiGuangOwO/DalamudPlugins` 远程索引哈希。

### 限制

- 本次仅完成离线构建与单元测试回归，尚未在实时游戏客户端中采集对比优化前后的每帧 CPU 耗时与 GC 分配率。
- 未改动 `UiBuilder.Draw` 渲染回调、`RuntimeObservations`、`NetworkPacketTools` 与 `CombatFrameTools` 等空闲时已早退的轻量回调。

## English

Optimizes main-thread performance for the three persistent background `Framework.Update` subsystems (`EventCollector`, `ItemHoldingsTools`, `CombatRecorder`) and their underlying guarded memory readers, reducing Win32 syscall overhead, unthrottled full-table scans, and GC heap allocations. All MCP tool signatures, return contracts, safety guards, and existing behaviors remain unchanged.

### Key Changes

- **Zero-allocation guarded memory reads (`MemoryProbe.cs`)**:
  - Caches the `CurrentProcess` pseudo-handle and adds a pointer-based `ReadProcessMemory` overload.
  - Introduces internal `RegionSpan` and allocation-free `TryQuery`, reused by `Query` and `TryReadBytes` to eliminate `RegionInfo`/`ProtectionText` allocations on hot paths.
  - Adds `TryReadValue<T>` (direct write into caller storage while preserving `"incomplete"` errors for page-end truncations) and `TryReadExactInto(address, Span<byte>)`, and delegates `TryReadStruct<T>` to `TryReadValue<T>`.
- **Read-only vtable slot cache & combined character reads (`CharacterCastRead.cs`, `CharacterStatusRead.cs`)**:
  - Reads only the single 8-byte function pointer slot by field offset instead of copying the entire `Character.CharacterVirtualTable` on every call.
  - Caches entries in a bounded map (max 64) only when `!slotRegion.Writable` (e.g., `.rdata`) and the target code page is executable; writable pages are always re-read and validated.
  - Adds `CharacterCombatRead.TryRead` to share one vtable pointer read when capturing both `CastInfo` and `StatusManager`.
- **Combat recorder hot-path optimization (`CombatRecording.cs`, `CombatRecorder.cs`)**:
  - Preserves `CombatRecording.Record` deep-copy semantics, adds `RecordOwned` for freshly built internal events, and replaces `ToString(Formatting.None)` string serialization with zero-allocation `EstimateUtf8JsonBytes`.
  - Uses `Environment.TickCount64` for internal throttling and expiry checks (retaining fallback handling when `deadline` UTC ms is set directly).
  - Reuses `currentStatuses`, `unavailableActors`, `staleStatuses`, and `staleCasts` collections, removes LINQ/`.ToArray()` allocations from 100ms sampling, calls `Drain()` only when pending packets exist, and samples only the local player when `scope=local` with no owned actors.
- **Event collector hot-path optimization (`EventCollector.cs`)**:
  - Uses an immutable `CompiledConfig` with lock-free `volatile` snapshot reads, removing per-frame locks and repeated list scans.
  - Uses `Environment.TickCount64`, fixed-slot throttle arrays (`lastEventTick[]`), lazy UTC timestamps, and `Vector3.DistanceSquared` distance checks.
  - Applies throttle-first, low-frequency scanning (`Clamp(ThrottleMs, 50, 250)`) with double-buffered collections and single-pass `ObjectTable` scanning for nearby enemies/players (eliminating second full-table scans on change); checks `DutyState` every 250ms.
- **Item holdings background observation optimization (`InventoryContainerRead.cs`, `ItemHoldingsTools.cs`)**:
  - Adds a reusable-buffer `InventoryContainerRead.TryRead(..., ref byte[] scratch, ...)` overload while preserving the existing 5-parameter signature and live `Query` semantics.
  - Skips reading `RetainerManager` when retainer inventory UI is closed, avoids allocating full retainer rosters in the background (caching only the active retainer name), and returns early without allocating for unloaded containers.
  - Polls every 1000ms while retainer/saddlebag UI is open (plus one closing-edge read for saddlebags) and relaxes to 5000ms once closed and initialized.

### Validation

- **Local builds**:
  - Debug and Release builds of `src/DalamudMCP/DalamudMCP.csproj` succeeded (0 errors) prior to bumping `Version`; `WindowCapture.cpp` was untouched. After bumping `Version`, the local machine lacked VS 2022 C++ Build Tools to re-run `BuildCaptureWorker`, so final `1.0.0.76` packaging runs on `windows-2022` via `release.yml`.
- **Offline regression tests**:
  - `CombatRecordingTest`: 28/28, `Archive: 21/21`, `combat diagnostics: 31/31`, `combat outcome: 8/8` passed (including new tests for `RecordOwned`, exact `EstimateUtf8JsonBytes` matching, writable vtable non-caching, and read-only vtable caching).
  - `ItemHoldingsTest`: 51/51 passed (including scratch-buffer growth, reuse, isolation, and page-boundary tests).
  - `NativeUiReadTest`: 283/283 passed (including `MemoryProbe.TryReadValue<T>` partial page-end `"incomplete"` checks).
  - `ProtocolSmokeTest`: 129/129 passed.
  - `PluginLoadTest`: 322/322 passed (including `timed capture expires even while the mutation gate is closed` and `event_config` checks).
- **Release pipeline**: Pushing `main` triggers `release.yml` (`plan` → `build` → `publish` → `sync`) to build, publish, and verify the Release and `NiGuangOwO/DalamudPlugins` index hashes.

### Limitations

- Verified offline via builds and unit/load tests only; live in-game per-frame CPU time and GC allocation rate comparisons have not yet been measured.
- Leaves lightweight early-exit callbacks (`UiBuilder.Draw`, `RuntimeObservations`, `NetworkPacketTools`, `CombatFrameTools`) unchanged.
