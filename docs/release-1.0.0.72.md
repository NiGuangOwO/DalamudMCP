## 简体中文

本次版本修复 `DalamudMCP` 在热重载或停止监听时可能因活跃 HTTP/SSE 连接竞态释放 `SemaphoreSlim` 导致整个 FFXIV 进程崩溃的问题，并一并消除相关的 `CancellationTokenSource` 并发释放隐患。

### 根因

来自国服客户端崩溃包 `crash-20261219201813.tspack` 的堆栈显示：

```text
System.ObjectDisposedException: Cannot access a disposed object.
Object name: 'System.Threading.SemaphoreSlim'.
   at System.Threading.SemaphoreSlim.Release()
   at DalamudMCP.Mcp.MiniHttpServer.ServeClientAsync(TcpClient client, CancellationToken ct) in src\DalamudMCP\Mcp\MiniHttp.cs:line 422
```

在热重载或停服时，`Plugin.Dispose()` → `McpServer.Dispose()` → `MiniHttpServer.Dispose()` 在取消 `runCts` 并关闭活跃 socket 后立即调用了 `connectionSlots.Dispose()`，而线程池上仍在退出的 `ServeClientAsync` 在 `finally` 中调用 `connectionSlots.Release()`，触发 AppDomain 未处理异常并导致游戏崩溃。

### 主要改动

- **`MiniHttpServer` 并发关闭与释放修复**（`src/DalamudMCP/Mcp/MiniHttp.cs`）：
  - 移除 `SemaphoreSlim connectionSlots`，改用无锁原子计数 `activeConnectionCount`（`TryAcquireConnectionSlot` / `Interlocked.Decrement`）。
  - 在 `clientsLock` 内原子完成停服检查、活跃连接登记与在途任务追踪，消除 `AcceptLoopAsync` 与 `Stop()`/`Dispose()` 之间的漏关竞态。
  - 提供 `DrainTask`，在 `Start()` / `Stop()` / `Dispose()` 中延迟到所有在途连接与 accept 循环退出后再释放 `runCts`；`Dispose()` 增加重入保护与极短有界等待（150ms）。
- **`McpServer` 与 SSE `CancellationTokenSource` 归属权修复**（`src/DalamudMCP/Mcp/McpServer.cs`）：
  - `Session.activeSse` 改为仅由所属 SSE 协程在 `EndSse` 中释放，`BeginSse` 与 `CancelSse` 仅发 `Cancel()`，并在 `StreamableGetAsync` 中确保 `BeginEventStreamAsync` 异常时也能正确清理且仅在已开启流时写终止块。
  - `McpServer.Dispose()` 等待 `http.DrainTask` 完成后再释放 `cts`。
- **回归测试**（`tests/ProtocolSmokeTest/Program.cs`）：
  - 新增 5 轮并发活跃 SSE 长连接 + keep-alive 连接下的 `Dispose()` 压力测试，监听 `TaskScheduler.UnobservedTaskException` 并断言无未观测异常且会话全部清理。

### 离线验证结果

- 构建（均 **0 警告、0 错误**）：
  - `src/DalamudMCP/DalamudMCP.csproj` Debug 与 Release
- 测试：
  - `ProtocolSmokeTest`：**104/104**（含新增 5 轮活跃连接 `Dispose` 压力回归）
  - `PluginLoadTest`：**325/325**（国服 / 国际服 SDK）
  - `ReleasePipelineTest`：**18/18**

### 限制

- 本次修复为热重载崩溃根因修复，已通过离线活跃 SSE + keep-alive `Dispose` 压力测试验证；尚未在重新启动后的游戏客户端中执行多次连续热重载实机复测。
- 本地未安装 Visual Studio 2022 C++ 工具链，构建时复用了与 `window-capture.sha256` 校验一致的缓存 `dalamud-mcp-capture.exe`；GitHub Actions `windows-2022` 会从源码重新编译并校验发布产物。

## English

This release fixes a game crash triggered when `DalamudMCP` is hot-reloaded or stopped while HTTP/SSE client connections are still draining, and eliminates related concurrent `CancellationTokenSource` disposal races.

### Root Cause

The crash package `crash-20261219201813.tspack` from the CN client reported:

```text
System.ObjectDisposedException: Cannot access a disposed object.
Object name: 'System.Threading.SemaphoreSlim'.
   at System.Threading.SemaphoreSlim.Release()
   at DalamudMCP.Mcp.MiniHttpServer.ServeClientAsync(TcpClient client, CancellationToken ct) in src\DalamudMCP\Mcp\MiniHttp.cs:line 422
```

During hot reload or listener shutdown, `Plugin.Dispose()` → `McpServer.Dispose()` → `MiniHttpServer.Dispose()` called `connectionSlots.Dispose()` immediately after cancelling `runCts` and closing sockets. Any `ServeClientAsync` still unwinding on the thread pool threw `ObjectDisposedException` when calling `connectionSlots.Release()` in `finally`, causing an unhandled AppDomain exception that crashed the game process.

### Key Changes

- **`MiniHttpServer` shutdown and disposal hardening** (`src/DalamudMCP/Mcp/MiniHttp.cs`):
  - Replaced `SemaphoreSlim connectionSlots` with a lock-free atomic counter `activeConnectionCount` (`TryAcquireConnectionSlot` / `Interlocked.Decrement`).
  - Guarded shutdown state checks, client registration, and active task tracking under `clientsLock` to eliminate accept-vs-stop races.
  - Added `DrainTask` and deferred `runCts.Dispose()` until the accept loop and all active client tasks complete; made `Dispose()` idempotent with a short bounded drain wait (150ms).
- **`McpServer` and SSE `CancellationTokenSource` ownership** (`src/DalamudMCP/Mcp/McpServer.cs`):
  - Changed `Session.activeSse` so only the owning SSE coroutine disposes its CTS in `EndSse`; `BeginSse` and `CancelSse` only call `Cancel()`. Ensured `StreamableGetAsync` always cleans up `sse` and only writes the terminating chunk if the stream started.
  - Deferred `McpServer.cts.Dispose()` until `http.DrainTask` completes.
- **Regression test** (`tests/ProtocolSmokeTest/Program.cs`):
  - Added a 5-round `Dispose()` stress test with concurrent active SSE streams and keep-alive connections, asserting zero `TaskScheduler.UnobservedTaskException` events and cleared sessions.

### Offline Validation

- Builds (**0 warnings, 0 errors**):
  - `src/DalamudMCP/DalamudMCP.csproj` Debug and Release
- Tests:
  - `ProtocolSmokeTest`: **104/104** (including the 5-round active-connection `Dispose` regression)
  - `PluginLoadTest`: **325/325** (CN and Global SDKs)
  - `ReleasePipelineTest`: **18/18**

### Limitations

- The hot-reload crash fix is verified offline via concurrent active SSE/keep-alive `Dispose` stress tests; repeated live hot reloads in a restarted game client have not yet been executed.
- The local machine lacks Visual Studio 2022 C++ Build Tools and reused the cached `dalamud-mcp-capture.exe` verified against `window-capture.sha256`; GitHub Actions `windows-2022` rebuilds it from source and validates the release package.
