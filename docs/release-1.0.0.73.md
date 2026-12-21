## 简体中文

精简并优化全仓文案、MCP 指令、工具描述、Skill 与文档，显著降低上下文开销并清除过时记录。不改动任何工具名称、参数 schema 或运行行为。

### 主要改动

- **MCP 指令与工具描述**：
  - `McpInstructions.cs` 由 12,173 字符精简至 2,899 字符（-76.2%）。
  - 精简 `AgentGuidance.cs` 引导文案与 195 个 MCP 工具的 `Description`（61,768 → 22,293 字符，-63.9%），去除与 schema 重复的参数说明和通用免责条款。
- **Skill 与文档**：
  - 精简内置 `dalamud-development` Skill（56,385 → 18,939 字节，-66.4%）、`AGENTS.md`（-43.4%）、`README*.md`（-36.2%）及 49 份活跃专题/核心文档（-43.5%）。
  - 移除过时的日期测试日志、更新日记式描述及错误陈述（如 `docs/addon-queries.md` 与 `docs/addon-text.md` 中旧的“不提供截图能力”说明）。
  - 更新 `build/guidance-baselines.json`（记录 65 个历史原版指纹），保持旧版客户端 Skill 自动迁移兼容。
- **插件清单与界面文案**：
  - 精简 `DalamudMCP.csproj` 中的插件简介（-11.3%）及 `Localization.cs` 设置界面提示（保留全部 56 个中英文键与占位符）。

### 验证结果

- 本地离线验证通过：
  - `bridge/DalamudMcpBridge` Release 构建（0 警告、0 错误）。
  - 20 项独立离线测试全部通过：`ProtocolSmokeTest`、`BridgeSmokeTest`（57/57）、`AgentGuidanceTest`（22/22）、`tests/AgentGuidanceTest/test_sync.py`（26/26）、`ReleasePipelineTest`（18/18）、`DevPluginTest`、`PluginInstallerTest`、`NetworkPacketTest`、`CombatRecordingTest`、`ArmouryTransferTest`、`AddonModelTest`、`ReadOnlyStateTest`、`ScreenshotTest`（32/32）、`AddonQueryTest`（25/25）、`DalamudLogTest`（20/20）、`ItemHoldingsTest`（46/46）、`RuntimeTest`（26/26）、`AddonGeometryTest`（26/26）、`BuildIdentityTest`（3/3）、`StatusSlotTest`（7/7）。
  - 56 份 Markdown 相对链接与标题锚点校验 0 错误；`Localization.cs` 中英文键/占位符校验、`DalamudMCP.csproj` XML 及 56 个修改后的 C# 文件词法检查全部通过。
- `src/DalamudMCP/DalamudMCP.csproj` Debug/Release 完整构建及依赖已编译 DLL 的离线测试（`PluginLoadTest`、`LoadabilityCheck`、`NativeUiReadTest`、`ChatInputTest`、`IpcArgumentTest`、`SignatureScanTest`）由 GitHub Actions `windows-2022` 执行并验证。

### 限制

- 本地环境未安装 Visual Studio 2022+ C++ 构建工具，无法在本地编译 `src/WindowCapture/WindowCapture.cpp`；CI 从源码完整构建并运行全部测试套件。
- 本次为纯文案与文档精简发布，未启动游戏客户端进行实机回归。

## English

Trims and tightens repository copy, MCP instructions, tool descriptions, the bundled skill, and active documentation to reduce context overhead and remove stale notes. No tool names, parameter schemas, or runtime behavior are changed.

### Key Changes

- **MCP instructions & tool descriptions**:
  - Compressed `McpInstructions.cs` from 12,173 to 2,899 chars (-76.2%).
  - Tightened `AgentGuidance.cs` and all 195 MCP tool descriptions from 61,768 to 22,293 chars (-63.9%), removing parameter duplication and repetitive boilerplate.
- **Skill & documentation**:
  - Tightened the bundled `dalamud-development` skill (56,385 → 18,939 bytes, -66.4%), `AGENTS.md` (-43.4%), `README*.md` (-36.2%), and 49 active docs (-43.5%).
  - Removed dated test diaries, changelog phrasing, and stale claims (including outdated "no screenshot capture" text in `docs/addon-queries.md` and `docs/addon-text.md`).
  - Updated `build/guidance-baselines.json` (65 pristine historical revisions) for automatic client skill migration.
- **Plugin manifest & UI copy**:
  - Tightened `DalamudMCP.csproj` `Description` (-11.3%) and `Localization.cs` settings hints (all 56 EN/ZH keys and placeholders preserved).

### Validation

- Local offline checks passed:
  - `bridge/DalamudMcpBridge` Release build (0 warnings, 0 errors).
  - 20 standalone offline suites passed: `ProtocolSmokeTest`, `BridgeSmokeTest` (57/57), `AgentGuidanceTest` (22/22), `tests/AgentGuidanceTest/test_sync.py` (26/26), `ReleasePipelineTest` (18/18), `DevPluginTest`, `PluginInstallerTest`, `NetworkPacketTest`, `CombatRecordingTest`, `ArmouryTransferTest`, `AddonModelTest`, `ReadOnlyStateTest`, `ScreenshotTest` (32/32), `AddonQueryTest` (25/25), `DalamudLogTest` (20/20), `ItemHoldingsTest` (46/46), `RuntimeTest` (26/26), `AddonGeometryTest` (26/26), `BuildIdentityTest` (3/3), `StatusSlotTest` (7/7).
  - 56-file Markdown link/anchor validation (0 broken), `Localization.cs` EN/ZH key & placeholder parity, `DalamudMCP.csproj` XML check, and lexical check across all 56 modified C# files passed.
- Full `src/DalamudMCP/DalamudMCP.csproj` Debug/Release builds and DLL-loading offline suites (`PluginLoadTest`, `LoadabilityCheck`, `NativeUiReadTest`, `ChatInputTest`, `IpcArgumentTest`, `SignatureScanTest`) run on GitHub Actions `windows-2022`.

### Limitations

- The local machine lacks Visual Studio 2022+ C++ Build Tools for `src/WindowCapture/WindowCapture.cpp`; CI builds from source and runs the full test matrix.
- No live in-game verification session was run for this copy/documentation release.
