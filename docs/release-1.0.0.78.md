## 简体中文

修复 `1.0.0.77` 中 `RuntimeCatalog` 默认类型缓存强引用程序集类型导致的卸载泄漏问题，允许类型扫描后的可回收插件程序集正常卸载并正确反映重载替换与动态程序集新增类型（PR #4）。所有 MCP 工具名称、入参/出参契约、权限门控及既有行为保持不变。

### 主要改动

- **修复可回收程序集卸载泄漏与缓存失效条件**（`src/DalamudMCP/Runtime/RuntimeCatalog.cs`）：
  - 移除按程序集数量判断有效性的 `cachedTypes` / `cachedAssemblyCount` 强引用缓存，避免 `RuntimeTools → RuntimeCatalog → cachedTypes → RuntimeType` 阻止已卸载插件的 `AssemblyLoadContext` 回收，并避免同数量重载替换漏掉更新。
  - 改为每次查询获取 `AppDomain.CurrentDomain.GetAssemblies()`，使用 `ConditionalWeakTable<Assembly, Type[]>` 按程序集实例缓存非动态程序集类型，仅在程序集本身存活期间保留缓存。
  - 对 `assembly.IsDynamic` 的动态程序集跳过缓存直接枚举，允许发现后续创建的新类型。
  - `Dispose()` 中调用 `typesByAssembly.Clear()`。
- **补充运行时卸载与动态发现回归测试**（`tests/RuntimeTest/Program.cs`）：
  - 使用长弱引用（`trackResurrection: true`）在保持 `RuntimeCatalog` 存活的情况下验证 `Types()` 与 `object_access(action="Types")` 能发现可回收 `AssemblyLoadContext` 中的 `ManagedFixture`，且在卸载与 GC 后上下文被彻底回收。
  - 复用同一 `RuntimeCatalog` 执行第二次加载与卸载，验证重载替换后仍能发现新程序集并允许再次卸载。
  - 新增 `RunAndCollect` 动态程序集测试，验证初次扫描后动态创建的类型仍能被 `Types()` 发现。

### 验证结果

- **PR #4 CI 验证**：
  - GitHub Actions `Build`（`windows-2022`，run `53240598731`，含从源码构建 `WindowCapture.cpp` 与全套离线测试）全部通过，其中 `RuntimeTest` 27/27（SDK 未提供 `0Harmony`，跳过可选 Harmony 钩子检查）。
- **本地构建（`1.0.0.78`）**：
  - 校验 `src/DalamudMCP/obj/window-capture/{Debug,Release}/dalamud-mcp-capture.exe` SHA-256（`9ea20a2d1ccdef9faf31bbd7ef28755592d77e8a9960cba480acdf322aa1acdf`）与同目录 `window-capture.sha256` 一致后刷新本地 `obj/` 时间戳；Debug 与 Release 构建均通过（0 警告，0 错误）。
- **本地离线回归测试**：
  - `RuntimeTest`（Release）：27/27（SDK 未提供 `0Harmony`，跳过可选 Harmony 钩子检查；PR 分支 Debug 同样 27/27）。
  - `ProtocolSmokeTest`：129/129。
  - `PluginLoadTest`：322/322。
  - `LoadabilityCheck`（PR 分支）：63/63。
  - `ReleasePipelineTest`：18/18。
- **正式发布流水线**：推送 `main` 后由 `windows-2022` 上的 `release.yml`（`plan` → `build` → `publish` → `sync`）从源码全量构建、发布并校验 Release 与 `NiGuangOwO/DalamudPlugins` 远程索引哈希。

### 限制

- 本次仅修复类型发现缓存，不改变显式对象句柄（`handles`）和成员缓存（`members`）的生命周期。
- 尚未完成修复后的游戏内长时间插件重载复测。
- 本地因缺少 VS 2022 C++ 工具链，构建时复用了已校验哈希的预编译 `dalamud-mcp-capture.exe`；正式发布包由 `windows-2022` CI 从源码全量重编。

## English

Fixes the unload leak introduced in `1.0.0.77` where `RuntimeCatalog`'s default type cache held strong references to scanned `Type` instances, preventing collectible plugin `AssemblyLoadContext` instances from unloading and missing same-count assembly replacements (PR #4). All MCP tool names, schemas, return contracts, mutation gates, and existing behaviors remain unchanged.

### Key Changes

- **Fix collectible assembly retention and cache invalidation** (`src/DalamudMCP/Runtime/RuntimeCatalog.cs`):
  - Removes the assembly-count-based `cachedTypes` / `cachedAssemblyCount` strong cache so `RuntimeTools → RuntimeCatalog → cachedTypes → RuntimeType` no longer pins unloaded plugin `AssemblyLoadContext` instances and same-count reloads are no longer missed.
  - Queries `AppDomain.CurrentDomain.GetAssemblies()` on each lookup and caches non-dynamic assembly types in a `ConditionalWeakTable<Assembly, Type[]>` keyed by the `Assembly` instance so cached entries live only as long as the assembly itself.
  - Enumerates dynamic assemblies (`assembly.IsDynamic`) directly without caching so types created after an initial scan remain discoverable.
  - Clears `typesByAssembly` in `Dispose()`.
- **Expand runtime unload and dynamic discovery regression tests** (`tests/RuntimeTest/Program.cs`):
  - Uses a long weak reference (`trackResurrection: true`) while keeping `RuntimeCatalog` alive to verify both `Types()` and `object_access(action="Types")` discover `ManagedFixture` from a collectible `AssemblyLoadContext` and allow full collection after unload and GC.
  - Reuses the same `RuntimeCatalog` for a second load/unload cycle to verify reloaded replacement assemblies are discovered and remain collectible.
  - Adds a `RunAndCollect` dynamic assembly check confirming types emitted after an initial scan are discovered by `Types()`.

### Validation

- **PR #4 CI**:
  - GitHub Actions `Build` (`windows-2022`, run `53240598731`, rebuilding `WindowCapture.cpp` from source and running the full offline test matrix) passed, including `RuntimeTest` 27/27 (optional Harmony hook checks skipped because `0Harmony` is not provided by the SDK).
- **Local builds (`1.0.0.78`)**:
  - Verified `src/DalamudMCP/obj/window-capture/{Debug,Release}/dalamud-mcp-capture.exe` matched `window-capture.sha256` (`9ea20a2d1ccdef9faf31bbd7ef28755592d77e8a9960cba480acdf322aa1acdf`), refreshed local `obj/` timestamps, and built both Debug and Release with 0 warnings and 0 errors.
- **Local offline regression tests**:
  - `RuntimeTest` (Release): 27/27 (optional Harmony hook checks skipped because `0Harmony` is not provided by the SDK; Debug on the PR branch also passed 27/27).
  - `ProtocolSmokeTest`: 129/129.
  - `PluginLoadTest`: 322/322.
  - `LoadabilityCheck` (PR branch): 63/63.
  - `ReleasePipelineTest`: 18/18.
- **Release pipeline**: Pushing `main` triggers `release.yml` on `windows-2022` (`plan` → `build` → `publish` → `sync`) to build from source, publish, and verify the Release and `NiGuangOwO/DalamudPlugins` index hashes.

### Limitations

- Only the type-discovery cache is changed; the lifetimes of explicit object handles (`handles`) and member metadata cache (`members`) remain unchanged.
- Prolonged in-game plugin reload verification has not yet been performed after this fix.
- Local builds reused the hash-verified prebuilt `dalamud-mcp-capture.exe` because this machine lacks VS 2022 C++ Build Tools; the published package is rebuilt from source on `windows-2022` CI.
