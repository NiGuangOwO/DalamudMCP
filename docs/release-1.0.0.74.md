## 简体中文

完成两阶段 MCP 工具上下文优化：新增 `compact`/`toolsets`/`full` 暴露模式（默认 `compact`），并将已注册工具由 **205 个整合为 104 个**（-101 个，-49.3%），严格保持读写分离与 15 个 `core` 核心工具名不变。

### 主要改动

- **阶段一：分层暴露与 schema 精简（PR #1，`66cc332`）**：
  - 默认启用 `compact` 模式：`tools/list` 初始仅暴露 15 个核心工具与 3 个元工具（`search_tools`、`invoke_tool`、`manage_toolsets`）。
  - 支持通过插件配置（`ToolExposureMode` / `EnabledToolsets`）、会话 URL 查询参数（`?mode=full` / `?mode=toolsets` / `?toolsets=<csv>`）或 stdio 桥接 CLI（`--mode` / `--toolsets`）覆盖。
  - 精简工具 `annotations`（仅保留 `readOnlyHint` / `destructiveHint`）及高频大工具参数描述。
- **阶段二：工具物理合并（PR #2，`2336d8a`）**：
  - 直接移除被整合的旧工具名（无隐藏别名），保持读写门控分离：
    - 运行时与捕获：移除 `data` 与旧版 `manage_plugin`；`trace` 并入 `control`（`State`/`Threads`/`Trace`）；`capture_game_screenshot` 选项并入 `capture`。
    - Dear ImGui（13 → 3）：`imgui_query`、`imgui_frame`、`imgui_input`（入队前同步校验 `layout` 查询参数）。
    - 网络抓包（12 → 3）：`network_capture_control`、`network_reference`、`network_capture_inspect`。
    - 插件与 IPC：`plugin_installer_query` / `plugin_installer_manage`（10 → 2）、`dev_plugin_query` / `dev_plugin_control`（8 → 2）、`plugin_bridge_query` / `plugin_ipc`（7 → 2；注册前初始化 `signature` enum）。
    - 战斗、数据、内存、事件：`combat_recording_configure` / `combat_recording_query` / `combat_frames`（9 → 3）、`game_data` / `lookup_game_entity`（9 → 2）、`memory_read` / `memory_inspect`（6 → 2）、`events` / `event_config`（4 → 2；部分更新配置时跳过 `action` 键）。
    - 角色、导航、地图与原生 UI：`get_player_info`、`get_quests`、`get_world_state`、`get_inventory(section=bags|equipment)`、`set_target(focus)`、`character_control`、`nav_move`、`map_query`、`addon_window`、`addon_probe_control`、`addon_probe_dump`、`duty_finder_query`、`duty_finder_control`、`addon_dropdown_control`、`addon_node_probe`。
  - 同步更新源码错误提示、`McpInstructions.cs`、内置 `dalamud-development` Skill（`build/guidance-baselines.json` 已提前记录 67 个原版指纹）、`docs/tool-reference.md`、`docs/tool-reference.zh-CN.md`、`README.md`、`README.zh-CN.md` 与离线 C# 测试套件。
- **上下文体积对比**：
  - 原始基线（205 工具 `full`）：~135.5K 字符（~33.9K tokens）。
  - 阶段一 `full`（205 工具，实测）：~106.4K 字符（~26.6K tokens，-21.5%）。
  - 阶段二 `full`（104 工具，源码元数据估算）：较阶段一再降 -34.0%（约 ~70K 字符 / ~17.5K tokens）。
  - 默认 `compact` 模式（15 核心 + 3 元工具，阶段一实测）：~10.1K 字符（~2.5K tokens，相对基线 -92.5%）。

### 验证结果

- **GitHub Actions `windows-2022` CI**：
  - PR #1（run `51569932080`）与 PR #2（run `51575504486`，2m42s）均全绿通过。
  - 插件 Debug/Release 构建与 `DalamudMcpBridge` Release 构建通过。
  - PR #2 离线套件通过：`ProtocolSmokeTest`（129/129）、`BridgeSmokeTest`（62/62）、`ImGuiInputTest`（64/64）、`PluginLoadTest`（322/322，校验全部 104 个 schema 与空参 sweep）、`NetworkPacketTest`（414）、`NativeUiReadTest`（280/280）、`DevPluginTest`（120/120）、`PluginInstallerTest`（72）、`LoadabilityCheck`（63/63）、`AgentGuidanceTest`（22/22）、`tests/AgentGuidanceTest/test_sync.py`（26 OK）、`ReleasePipelineTest`（18 OK），以及战斗记录、兵装库、AddonModel、ReadOnlyState、Screenshot、AddonGeometry、AddonQuery、BuildIdentity、StatusSlot、DalamudLog、ChatInput、IpcArgument、SignatureScan、ItemHoldings、Runtime 等全部离线测试。
- **本地 Linux 预检**：
  - `DalamudMcpBridge` Release 构建（0 警告、0 错误）、`AgentGuidanceTest`（22/22）、`test_sync.py`（26 OK）、`ReleasePipelineTest`（18 OK）、`BridgeSmokeTest`（62/62），以及 `ProtocolSmokeTest`（在已知仅 Linux 触发的 `LocalCooperationChecks.cs:37` 前全部通过）。
- **正式发布流水线**：推送 `main` 后由 `release.yml`（`plan` → `build` → `publish` → `sync`）从源码构建、上传并校验正式 Release 与 `NiGuangOwO/DalamudPlugins` 索引哈希。

### 限制

- 本次发版环境无 FFXIV 客户端，未执行游戏内实机端到端验证。
- Linux 环境无法编译 `Dalamud.NET.Sdk/15.0.0` 插件主体与 `src/WindowCapture/WindowCapture.cpp`；完整构建与 DLL 测试由 Windows CI 执行。
- 历史 `docs/release-*.md`、各专题细则文档及 11 个手动实机测试脚本（`tests/*/*live-test.py`）未在本次版本中批量改写。
- 这是**破坏性工具命名变更**：调用已合并/移除旧工具名的客户端或脚本需切换至新工具及 `action`/`section`/`kind`/`probe` 参数。

## English

Delivers two phases of MCP context optimization: adds `compact`/`toolsets`/`full` exposure modes (default `compact`) and consolidates registered tools from **205 down to 104** (-101 tools, -49.3%) while preserving strict read/write separation and all 15 `core` tool names.

### Key Changes

- **Phase 1: Exposure modes & schema slimming (PR #1, `66cc332`)**:
  - Default `compact` mode initially exposes 15 core tools plus 3 meta-tools (`search_tools`, `invoke_tool`, `manage_toolsets`) in `tools/list`.
  - Configurable via plugin config (`ToolExposureMode` / `EnabledToolsets`), session URL query (`?mode=full` / `?mode=toolsets` / `?toolsets=<csv>`), or stdio bridge CLI flags (`--mode` / `--toolsets`).
  - Slimmed tool `annotations` (keeping `readOnlyHint` / `destructiveHint`) and trimmed verbose parameter descriptions on the largest tools.
- **Phase 2: Physical tool consolidation (PR #2, `2336d8a`)**:
  - Superseded tool names are removed directly (no hidden aliases), keeping read-only and mutating gates separate:
    - Runtime & capture: removed `data` and legacy `manage_plugin`; folded `trace` into `control` (`State`/`Threads`/`Trace`); folded `capture_game_screenshot` options into `capture`.
    - Dear ImGui (13 → 3): `imgui_query`, `imgui_frame` (parses `layout` query synchronously before queueing frame read), `imgui_input`.
    - Network capture (12 → 3): `network_capture_control`, `network_reference`, `network_capture_inspect`.
    - Plugins & IPC: `plugin_installer_query` / `plugin_installer_manage` (10 → 2), `dev_plugin_query` / `dev_plugin_control` (8 → 2), `plugin_bridge_query` / `plugin_ipc` (7 → 2; initializes `signature` enum before registration).
    - Combat, data, memory, events: `combat_recording_configure` / `combat_recording_query` / `combat_frames` (9 → 3), `game_data` / `lookup_game_entity` (9 → 2), `memory_read` / `memory_inspect` (6 → 2), `events` / `event_config` (4 → 2; skips `action` discriminator during config patch).
    - Player, navigation, maps, native UI: `get_player_info`, `get_quests`, `get_world_state`, `get_inventory(section=bags|equipment)`, `set_target(focus)`, `character_control`, `nav_move`, `map_query`, `addon_window`, `addon_probe_control`, `addon_probe_dump`, `duty_finder_query`, `duty_finder_control`, `addon_dropdown_control`, `addon_node_probe`.
  - Synchronized source error hints, `McpInstructions.cs`, the bundled `dalamud-development` skill (`build/guidance-baselines.json` recorded 67 pristine revisions beforehand), `docs/tool-reference.md`, `docs/tool-reference.zh-CN.md`, `README.md`, `README.zh-CN.md`, and offline C# test suites.
- **Context footprint comparison**:
  - Original baseline (205 tools, `full`): ~135.5K chars (~33.9K tokens).
  - Phase 1 `full` (205 tools, measured): ~106.4K chars (~26.6K tokens, -21.5%).
  - Phase 2 `full` (104 tools, source metadata estimate): further -34.0% vs Phase 1 (~70K chars / ~17.5K tokens).
  - Default `compact` mode (15 core + 3 meta-tools, measured in Phase 1): ~10.1K chars (~2.5K tokens, -92.5% vs baseline).

### Validation

- **GitHub Actions `windows-2022` CI**:
  - Both PR #1 (run `51569932080`) and PR #2 (run `51575504486`, 2m42s) passed completely.
  - Plugin Debug/Release builds and `DalamudMcpBridge` Release build succeeded.
  - PR #2 offline suites passed: `ProtocolSmokeTest` (129/129), `BridgeSmokeTest` (62/62), `ImGuiInputTest` (64/64), `PluginLoadTest` (322/322, validating all 104 schemas and empty-argument sweep), `NetworkPacketTest` (414), `NativeUiReadTest` (280/280), `DevPluginTest` (120/120), `PluginInstallerTest` (72), `LoadabilityCheck` (63/63), `AgentGuidanceTest` (22/22), `tests/AgentGuidanceTest/test_sync.py` (26 OK), `ReleasePipelineTest` (18 OK), plus combat recording, armoury transfer, addon model, read-only state, screenshot, addon geometry, addon query, build identity, status slot, Dalamud log, chat input, IPC argument, signature scan, item holdings, and runtime suites.
- **Local Linux checks**:
  - `DalamudMcpBridge` Release build (0 warnings, 0 errors), `AgentGuidanceTest` (22/22), `test_sync.py` (26 OK), `ReleasePipelineTest` (18 OK), `BridgeSmokeTest` (62/62), and `ProtocolSmokeTest` (all checks passed prior to the known Linux-only `LocalCooperationChecks.cs:37` `Process.StartTime` mismatch).
- **Release pipeline**: Pushing `main` triggers `release.yml` (`plan` → `build` → `publish` → `sync`) to build, publish, and verify the Release and `NiGuangOwO/DalamudPlugins` index hashes.

### Limitations

- No live FFXIV client is available in this environment for in-game end-to-end verification.
- Linux cannot build `Dalamud.NET.Sdk/15.0.0` or `src/WindowCapture/WindowCapture.cpp`; Windows CI executes the full build and DLL test matrix.
- Historical `docs/release-*.md`, topic deep-dive docs, and 11 manual `tests/*/*live-test.py` scripts were not bulk-rewritten in this release.
- **Breaking tool-name change**: clients/scripts calling consolidated or removed legacy tool names must switch to the new tool names and `action`/`section`/`kind`/`probe` parameters.
