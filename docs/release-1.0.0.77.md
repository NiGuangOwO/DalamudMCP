## 简体中文

完成第二波主线程性能优化：为剩余常驻每帧回调补充无锁空闲早退、池化高频战斗效果包拷贝缓冲、轻量化日志缓存条目，并将纯静态/反射/特征码扫描类重型只读工具迁至后台线程执行。所有 MCP 工具名称、入参/出参契约、权限门控及既有行为保持不变。

### 主要改动

- **常驻每帧回调无锁空闲早退**：
  - `RuntimeObservations.cs`：新增 `activeCount` 原子计数，空闲时 `Tick()` 直接无锁返回，消除每帧加锁与 `observations.Values.ToArray()` 分配。
  - `ImGuiInputScheduler.cs` / `ImGuiInputTools.cs`：新增 `hookInitialized`、`firstFrameSeen`、`pendingFrameWork`、`pendingPostCount` 原子状态并在所有队列/租约修改点同步更新，使 `OnDraw`、`OnFrame`、`OnFramePost` 在空闲稳态下零锁早退且不调用 `AfterInput.ToArray()`。
- **高频 Hook 池化与日志轻量结构缓冲**：
  - `CombatPacketReader.cs` / `CombatRecorder.cs`：保留 `Copy` 原有公开签名与精确数组返回值；新增基于 `ArrayPool<byte>.Shared` 的 `PooledPacket` 与 `TryCopyPooled`，在 `Receive` 入队/丢弃、`Drain` 的 `finally` 与 `Stop` 清理路径中成对归还缓冲，消除多目标技能效果包的频繁数组分配。
  - `DalamudLogHub.cs`：内部队列由 `Queue<JObject>` 改为不可变值类型 `Queue<LogEntry>`，`OnLogLine` 不再逐条构造 `JObject`；仅在 `Query` 命中筛选条件时构造输出 JSON（保持 `64000` 字符分页预算与既有结构，且保持 `get_dalamud_log` 为同步注册）。
- **重型只读工具后台化与反射缓存**：
  - `MemoryTools.cs`：`memory_inspect`（含 `scan_signature`、`region`、`module_info`）迁移至 `AddAsync` + `Task.Run`，消除大段特征码扫描阻塞游戏主线程；保留 `ScanRangeBounded` 私有方法签名。
  - `GameServices.cs` / `DataTools.cs`：`TypedSheet`、`TypedSubrowSheet` 使用 `ConcurrentDictionary<Type, Func<GameServices, object?>>` 缓存泛型委托，并将 `game_data` 与 `lookup_game_entity` 迁移至 `AddAsync` + `Task.Run`。
  - `RuntimeCatalog.cs` / `RuntimeTools.cs`：为 `handles`/`members`/`trace` 补充线程安全锁，按程序集数量缓存默认类型列表；将 `ffcs_index` 与 `object_access(action="Types")` 迁至后台线程执行，其余 `object_access` 操作保持在框架线程执行。

### 验证结果

- **本地构建**：
  - 校验 `obj/window-capture/{Debug,Release}/dalamud-mcp-capture.exe` SHA-256（`9ea20a2d1ccdef9faf31bbd7ef28755592d77e8a9960cba480acdf322aa1acdf`）与同目录 `window-capture.sha256` 一致后，刷新本地 `obj/` 中间文件时间戳以跳过未改动的 C++ 重编；`DalamudMCP` Debug 与 Release 构建均通过（0 错误）。
  - 递增版本号至 `1.0.0.77` 后再次通过 Release 构建校验。
- **离线回归测试（全部 9 项通过）**：
  - `CombatRecordingTest`：34/34、`Archive: 21/21`、`combat diagnostics: 31/31`、`combat outcome: 8/8`（含新增 `TryCopyPooled` 0 目标、32 目标、非法头、越界目标数与跨页测试）。
  - `ImGuiInputTest`：64/64（覆盖无锁早退下的挂钩、点击、按键租约过期释放与抢占取消）。
  - `DalamudLogTest`：20/20。
  - `SignatureScanTest`：9/9。
  - `RuntimeTest`：27/27（含新增 `RuntimeObservations` 空闲 `Tick()` 与并发 `RuntimeCatalog.Describe`/`Id` 测试）。
  - `ItemHoldingsTest`：51/51。
  - `NativeUiReadTest`：283/283。
  - `ProtocolSmokeTest`：129/129。
  - `PluginLoadTest`：322/322。
- **正式发布流水线**：推送 `main` 后由 `windows-2022` 上的 `release.yml`（`plan` → `build` → `publish` → `sync`）从源码全量构建（含 `WindowCapture.cpp`）、发布并校验 Release 与 `NiGuangOwO/DalamudPlugins` 远程索引哈希。

### 限制

- 本次仅完成离线构建与单元测试回归，尚未在实时游戏客户端中采集对比优化前后的帧耗时、GC 分配率与重型只读工具并发表现。
- 本地因缺少 VS 2022 C++ 工具链，构建时复用了已校验哈希的预编译 `dalamud-mcp-capture.exe`；正式发布包由 `windows-2022` CI 从源码全量重编。

## English

Completes the second wave of main-thread performance optimizations: lock-free idle fast-paths for remaining per-frame callbacks, pooled buffers for high-frequency combat action-effect packets, lightweight struct buffering for Dalamud logs, and offloading heavy read-only static/reflection/signature-scan tools from the game framework thread. All MCP tool names, schemas, return contracts, mutation gates, and existing behaviors remain unchanged.

### Key Changes

- **Lock-free idle fast-paths for per-frame callbacks**:
  - `RuntimeObservations.cs`: tracks an atomic `activeCount` so idle `Tick()` returns lock-free without allocating `observations.Values.ToArray()`.
  - `ImGuiInputScheduler.cs` / `ImGuiInputTools.cs`: tracks `hookInitialized`, `firstFrameSeen`, `pendingFrameWork`, and `pendingPostCount` across all queue/lease mutation sites so `OnDraw`, `OnFrame`, and `OnFramePost` return lock-free when idle without allocating `AfterInput.ToArray()`.
- **Pooled combat packet copies & lightweight log buffering**:
  - `CombatPacketReader.cs` / `CombatRecorder.cs`: preserves the existing `Copy` signature and exact-length arrays; adds `ArrayPool<byte>.Shared`-backed `PooledPacket` and `TryCopyPooled`, returning buffers deterministically on drop, in `Drain`'s `finally`, and in `Stop`.
  - `DalamudLogHub.cs`: replaces `Queue<JObject>` with immutable `Queue<LogEntry>` so `OnLogLine` avoids per-line `JObject` allocations; materializes JSON only for matching entries during `Query` (preserving the 64,000-char page budget, output shape, and synchronous `get_dalamud_log` registration).
- **Offloading heavy read-only tools & caching reflection metadata**:
  - `MemoryTools.cs`: moves `memory_inspect` (`region`, `module_info`, `scan_signature`) to `AddAsync` + `Task.Run` while keeping `ScanRangeBounded` intact.
  - `GameServices.cs` / `DataTools.cs`: caches `TypedSheet`/`TypedSubrowSheet` generic delegates via `ConcurrentDictionary<Type, Func<GameServices, object?>>` and moves `game_data` and `lookup_game_entity` to `AddAsync` + `Task.Run`.
  - `RuntimeCatalog.cs` / `RuntimeTools.cs`: guards `handles`/`members`/`trace` for thread safety, caches default `AppDomain` types by assembly count, moves `ffcs_index` and `object_access(action="Types")` to background threads, and keeps all other `object_access` actions on the framework thread.

### Validation

- **Local builds**:
  - Verified `obj/window-capture/{Debug,Release}/dalamud-mcp-capture.exe` matched `window-capture.sha256` (`9ea20a2d1ccdef9faf31bbd7ef28755592d77e8a9960cba480acdf322aa1acdf`), refreshed local `obj/` timestamps to skip rebuilding untouched C++ sources, and built Debug and Release with 0 errors.
  - Re-verified Release build after bumping `Version` to `1.0.0.77`.
- **Offline regression tests (all 9 passed)**:
  - `CombatRecordingTest`: 34/34, `Archive: 21/21`, `combat diagnostics: 31/31`, `combat outcome: 8/8` (including new `TryCopyPooled` tests for zero/32 targets, invalid headers, oversized target counts, and page-end truncations).
  - `ImGuiInputTest`: 64/64 (covering lock-free fast-paths, hooks, clicks, key-lease expiry, and preemption).
  - `DalamudLogTest`: 20/20.
  - `SignatureScanTest`: 9/9.
  - `RuntimeTest`: 27/27 (including idle `RuntimeObservations.Tick()` and concurrent `RuntimeCatalog.Describe`/`Id` checks).
  - `ItemHoldingsTest`: 51/51.
  - `NativeUiReadTest`: 283/283.
  - `ProtocolSmokeTest`: 129/129.
  - `PluginLoadTest`: 322/322.
- **Release pipeline**: Pushing `main` triggers `release.yml` on `windows-2022` (`plan` → `build` → `publish` → `sync`) to build from source (including `WindowCapture.cpp`), publish, and verify the Release and `NiGuangOwO/DalamudPlugins` index hashes.

### Limitations

- Verified offline via builds and unit/load tests only; live in-game frame times, GC allocation rates, and concurrent heavy read-only tool behavior have not yet been measured.
- Local builds reused the hash-verified prebuilt `dalamud-mcp-capture.exe` because this machine lacks VS 2022 C++ Build Tools; the published package is rebuilt from source on `windows-2022` CI.
