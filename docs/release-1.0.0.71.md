## 简体中文

本次版本修复插件仓库与安装器后端（`DalamudInstallerBackend`）在国服与国际服 Dalamud 上的兼容问题，并汇总 `1.0.0.70` 之后合入 `main` 的构建与测试修复。

### 主要改动

- **兼容国服与国际服 Dalamud 仓库模型**：
  - `DalamudInstallerBackend` 新增 `RepoSchema`，自动识别并校验三种仓库模型：
    - 新版国服 Dalamud（统一 `RepoList`）：使用 `Dalamud.Configuration.Internal.PluginRepoSettings` 与 `DalamudConfiguration.RepoList`，无 `MainRepo` / `IsThirdParty` / `AddPresetThirdRepos`；`PresetRepos` 支持 `IReadOnlyList<string>`（仅作预设参考，预设条目可正常启停与移除）；安装来源 `InstalledFromUrl` 校验 `PluginMasterUrl`。
    - 国际服 Dalamud（`MainRepo` + `ThirdRepoList`）：使用 `Dalamud.Configuration.ThirdPartyRepoSettings`、`MainRepo` 与 `IsThirdParty`，无 `AddPresetThirdRepos` / `LastSuccessfulRefresh` / `PresetRepos`；从 `MainRepo` 安装时校验 `"OFFICIAL"` 来源。
    - 旧版国服 Dalamud：保留 `MainRepo`、`IsThirdParty`、`ThirdRepoList`、`AddPresetThirdRepos`、`LastSuccessfulRefresh` 与 `PresetRepos` 自动保护语义。
  - 修复 `disable_repository_plugin` 在新版国服因 `ValidateShape` 缺失 `Dalamud.Configuration.ThirdPartyRepoSettings` 而被连带阻断的问题。
  - 修复 `ValidateAndResolveShape` 对 `PluginLoadReason` 的校验：改从目标 SDK 程序集解析 `Dalamud.Plugin.PluginLoadReason`，支持跨 `AssemblyLoadContext` 校验多个 SDK。
- **双端离线测试与 CI 回归**：
  - `tests/PluginInstallerTest` 扩展为自动校验本机所有已安装 SDK（国服与国际服），并新增 Global 与 CN 统一 `RepoList` 两套离线夹具（保留 Legacy CN 夹具）。
  - 在 `.github/workflows/build.yml` 中接入 `tests/PluginInstallerTest`。
- **汇总已合入 `main` 的构建与测试修复**（自 `1.0.0.70` 起）：
  - `d45b277`：修复 Windows PowerShell 5.1 下 `build-window-capture.ps1` 的 SHA-256 计算。
  - `028c14d` / `e72d994`：修复 `PluginLoadTest`、`LoadabilityCheck` 的 Dalamud SDK 路径回退与 CI 中 `DALAMUD_HOME` 环境变量展开。
  - `2c1b4c0`：在无 `0Harmony` 的 Global Dalamud SDK 下优雅跳过 `RuntimeTest` 的 Harmony 检查。

### 验证结果

- **离线构建（均 0 警告、0 错误）**：
  - `src/DalamudMCP/DalamudMCP.csproj` Debug 与 Release。
- **离线测试**：
  - `PluginInstallerTest`：**73/73**（国服与国际服 `DALAMUD_HOME` 均通过，并跨 `AssemblyLoadContext` 校验双端 SDK）。
  - `DevPluginTest`：**120/120**（CN / Global）。
  - `LoadabilityCheck`：**63/63**（CN / Global）。
  - `PluginLoadTest`：**313/313**（CN / Global）。
  - `ProtocolSmokeTest`：**98/98**。
  - `ReleasePipelineTest`：**18/18**。
- **实机验证（国服 Dalamud 15.0.4.3）**：
  - 热重载后 `get_dev_plugin_state` 确认 `buildMatches=true`。
  - `list_plugin_repositories` 正常读取 19 个仓库，正确返回 `isPreset`、`canManage` 与 `lastSuccessfulRefresh`。
  - `disable_repository_plugin` 成功禁用线上版 `MortalMJPlugin` `1.0.0.60`（`stateVerified=true`、`enabled=false`、`isLoaded=false`、保留安装与配置），随后 `load_dev_plugin` 成功加载本地开发版（`buildVerified=true`、`enabledInProfile=true`）。

### 限制

- 国际服 Dalamud 仅完成基于本地已安装 Global SDK `15.0.4.3` 的离线形状与夹具测试，未在国际服游戏客户端中实机验证。
- 本地未安装 Visual Studio 2022 C++ 工具链，构建时复用了与 `window-capture.sha256` 校验一致的缓存 `dalamud-mcp-capture.exe`；GitHub Actions `windows-2022` 会从源码完整编译该二进制并校验发布产物。

## English

This release fixes repository and plugin-installer backend (`DalamudInstallerBackend`) compatibility across both CN and Global Dalamud builds, and includes the build and test fixes merged to `main` since `1.0.0.70`.

### Key Changes

- **CN and Global Dalamud repository model compatibility**:
  - Added `RepoSchema` in `DalamudInstallerBackend` to detect and validate all three repository layouts:
    - Unified CN Dalamud (`RepoList`): uses `Dalamud.Configuration.Internal.PluginRepoSettings` and `DalamudConfiguration.RepoList` without `MainRepo`, `IsThirdParty`, or `AddPresetThirdRepos`; accepts `IReadOnlyList<string>` `PresetRepos` as informational markers (preset entries remain manageable in `RepoList`); verifies installed source against `PluginMasterUrl`.
    - Global Dalamud (`MainRepo` + `ThirdRepoList`): uses `Dalamud.Configuration.ThirdPartyRepoSettings`, `MainRepo`, and `IsThirdParty`, without `AddPresetThirdRepos`, `LastSuccessfulRefresh`, or `PresetRepos`; verifies `"OFFICIAL"` origin for `MainRepo` installs.
    - Legacy CN Dalamud: retains `MainRepo`, `IsThirdParty`, `ThirdRepoList`, `AddPresetThirdRepos`, `LastSuccessfulRefresh`, and automatic `PresetRepos` protection.
  - Fixed `disable_repository_plugin` failing on unified CN Dalamud because `ValidateShape` unconditionally required `Dalamud.Configuration.ThirdPartyRepoSettings`.
  - Resolved `Dalamud.Plugin.PluginLoadReason` from the validated SDK assembly instead of `typeof(PluginLoadReason)`, enabling cross-`AssemblyLoadContext` validation of multiple SDKs.
- **Dual-SDK offline tests and CI coverage**:
  - Extended `tests/PluginInstallerTest` to validate every locally installed SDK (both CN and Global) and added offline fixtures for Global and unified CN `RepoList` layouts alongside the legacy CN fixture.
  - Added `tests/PluginInstallerTest` to `.github/workflows/build.yml`.
- **Previously merged build and test fixes since `1.0.0.70`**:
  - `d45b277`: fixed SHA-256 computation in `build-window-capture.ps1` under Windows PowerShell 5.1.
  - `028c14d` / `e72d994`: fixed Dalamud SDK path fallback in `PluginLoadTest` / `LoadabilityCheck` and `DALAMUD_HOME` expansion in CI.
  - `2c1b4c0`: gracefully skip Harmony checks in `RuntimeTest` on Global Dalamud SDKs without `0Harmony`.

### Validation

- **Offline builds (0 warnings, 0 errors)**:
  - `src/DalamudMCP/DalamudMCP.csproj` Debug and Release.
- **Offline test suites**:
  - `PluginInstallerTest`: **73/73** (passed under both CN and Global `DALAMUD_HOME`, including cross-`AssemblyLoadContext` secondary SDK validation).
  - `DevPluginTest`: **120/120** (CN / Global).
  - `LoadabilityCheck`: **63/63** (CN / Global).
  - `PluginLoadTest`: **313/313** (CN / Global).
  - `ProtocolSmokeTest`: **98/98**.
  - `ReleasePipelineTest`: **18/18**.
- **Live validation (CN Dalamud 15.0.4.3)**:
  - Confirmed `buildMatches=true` via `get_dev_plugin_state` after hot reload.
  - Verified `list_plugin_repositories` returned 19 repositories with accurate `isPreset`, `canManage`, and `lastSuccessfulRefresh` fields.
  - Verified `disable_repository_plugin` cleanly disabled repository `MortalMJPlugin` `1.0.0.60` (`stateVerified=true`, `enabled=false`, `isLoaded=false`, preserving files and configuration), followed by `load_dev_plugin` loading the local dev DLL (`buildVerified=true`, `enabledInProfile=true`).

### Limitations

- Global Dalamud was verified offline against the locally installed Global SDK `15.0.4.3` shapes and fixtures; no live Global game client was tested.
- The local machine lacks Visual Studio 2022 C++ Build Tools and reused the cached `dalamud-mcp-capture.exe` verified against `window-capture.sha256`; GitHub Actions `windows-2022` compiles it from source and validates the release package.
