## 简体中文

在 `get_player_info(section="currency")` 中补充读取 `CurrencyManager` 的三个原生货币映射桶（`SpecialItemBucket`、`ItemBucket`、`ContentItemBucket`），无需打开游戏内货币窗口即可获取狩猎战利品（`itemId: 26533`）、工票、双色宝石、兵团徽章及特殊玩法货币余额。

### 主要改动

- **合并 PR #3（`2203344`）**：
  - 保留原有货币顶层字段与 `InventoryType.Currency` 槽位记录，按 `itemId` 去重并跳过 `itemId == 0`。
  - 管理器条目以 `slot: null` 与 `bucket`（`special` / `item` / `content`）标记，保留报告的零余额条目，并新增 `currencyCoverage`（`inventory` / `currencyManager`）说明可读数据源覆盖范围。
  - **审查加固（`CurrencyManagerRead.cs`）**：使用 `MemoryProbe.TryReadStruct` 逐节点校验 `CurrencyManager` 与原生 `RedBlackTree` 节点内存，采用显式栈迭代中序遍历并检测环引用、`Head` sentinel 有效性、数量上限与实际节点计数；任一 bucket 损坏或不可读时整体返回 `currencyManager: false`，避免输出半残数据或引发访问违规。
  - 恢复 `get_player_info` 工具描述中的全部 `section` 名称，确保 `search_tools` 仍可按 `aetherytes`、`titles`、`achievements`、`currency`、`nuts` 等关键词命中。
  - 同步更新 `.agents/skills/dalamud-development/references/tool-selection.md`、`docs/tool-reference.md`、`docs/tool-reference.zh-CN.md` 以及 `build/guidance-baselines.json`。
  - 在 `tests/ReadOnlyStateTest` 中新增 `Currencies()` 单元测试与 `VirtualAlloc`/`VirtualProtect` 保护页边界测试。

### 验证结果

- **GitHub Actions `windows-2022` CI**：PR #3（run `51903472264`，2m57s）全绿通过。
- **本地构建与离线测试**：
  - `DalamudMCP` Debug/Release 与 `DalamudMcpBridge` Release 构建通过（0 错误）。
  - `ReadOnlyStateTest --no-data`：73/73 通过（含新增空/三桶遍历、去重、零余额保留、损坏拦截、环检测与保护页边界检查）。
  - `ProtocolSmokeTest`：129/129 通过。
  - `PluginLoadTest`：322/322 通过。
  - `LoadabilityCheck`：63/63 通过。
  - `AgentGuidanceTest`：22/22 通过。
  - `tests/AgentGuidanceTest/test_sync.py`：26 OK。
  - `tests/ReleasePipelineTest`：18 OK。
- **游戏内实机验证（未打开货币窗口）**：
  - `dev_plugin_query(action="state")` 确认 `buildMatches: true`（Debug `MVID: 03b613c8-d2c2-469a-9acc-e9a0a15ebd06`）。
  - `get_player_info(section="currency")` 返回 `available: true`、`currencyCoverage: { inventory: true, currencyManager: true }`，共 50 条唯一有效记录（7 条 inventory、7 条 `special`、35 条 `item`、1 条 `content`），零余额条目正确保留。
  - 通过 `ffcs_call` 调用 `CurrencyManager.Instance` 与 `CurrencyManager.GetItemCount` 交叉核对 6 项代表性货币全部精准一致：`26533`（3610）、`10307`（203）、`26807`（582）、`33138`（10）、`41784`（1708）、`21073`（0）。
  - `search_tools` 查询 `aetherytes`、`titles`、`currency`、`nuts` 均成功命中 `get_player_info`。
- **正式发布流水线**：推送 `main` 后由 `release.yml`（`plan` → `build` → `publish` → `sync`）构建、发布并校验 Release 与 `NiGuangOwO/DalamudPlugins` 远程索引哈希。

### 限制

- 缺失的管理器条目不代表余额为零，调用方需结合 `currencyCoverage` 判断数据源是否可读。
- 未覆盖游戏客户端版本/区域差异下的 `CurrencyManager` 布局变更。

## English

Extends `get_player_info(section="currency")` to read all three native `CurrencyManager` map buckets (`SpecialItemBucket`, `ItemBucket`, `ContentItemBucket`), returning Sacks of Nuts (`itemId: 26533`), scrips, bicolor gemstones, Centurio Seals, and content balances without opening the in-game Currency window.

### Key Changes

- **Merged PR #3 (`2203344`)**:
  - Preserves existing top-level currency fields and `InventoryType.Currency` slot records, deduplicates by `itemId`, and skips `itemId == 0`.
  - Marks manager-backed entries with `slot: null` and `bucket` (`special` / `item` / `content`), preserves reported zero balances, and adds `currencyCoverage` (`inventory` / `currencyManager`) to report readable source coverage.
  - **Review hardening (`CurrencyManagerRead.cs`)**: validates `CurrencyManager` and native `RedBlackTree` nodes with `MemoryProbe.TryReadStruct` using explicit-stack iterative in-order traversal, checking sentinel validity, cycles, bucket size limits, and exact node counts. Any corrupt or unreadable bucket fails the whole manager read cleanly (`currencyManager: false`) instead of emitting partial data or faulting.
  - Restores the full section list in the `get_player_info` tool description so `search_tools` continues matching `aetherytes`, `titles`, `achievements`, `currency`, `nuts`, and other sections.
  - Updates `.agents/skills/dalamud-development/references/tool-selection.md`, `docs/tool-reference.md`, `docs/tool-reference.zh-CN.md`, and `build/guidance-baselines.json`.
  - Adds `Currencies()` unit tests and `VirtualAlloc`/`VirtualProtect` guard-page boundary checks in `tests/ReadOnlyStateTest`.

### Validation

- **GitHub Actions `windows-2022` CI**: PR #3 (run `51903472264`, 2m57s) passed completely.
- **Local builds & offline tests**:
  - `DalamudMCP` Debug/Release and `DalamudMcpBridge` Release builds succeeded (0 errors).
  - `ReadOnlyStateTest --no-data`: 73/73 passed (including empty/multi-bucket traversal, deduplication, zero-count retention, corruption rejection, cycle detection, and protected-page boundaries).
  - `ProtocolSmokeTest`: 129/129 passed.
  - `PluginLoadTest`: 322/322 passed.
  - `LoadabilityCheck`: 63/63 passed.
  - `AgentGuidanceTest`: 22/22 passed.
  - `tests/AgentGuidanceTest/test_sync.py`: 26 OK.
  - `tests/ReleasePipelineTest`: 18 OK.
- **Live in-game verification (Currency window kept closed)**:
  - `dev_plugin_query(action="state")` confirmed `buildMatches: true` (Debug `MVID: 03b613c8-d2c2-469a-9acc-e9a0a15ebd06`).
  - `get_player_info(section="currency")` returned `available: true` and `currencyCoverage: { inventory: true, currencyManager: true }` with 50 unique valid entries (7 inventory, 7 `special`, 35 `item`, 1 `content`), including zero-balance manager entries.
  - Cross-checked 6 representative items via `ffcs_call` (`CurrencyManager.Instance` / `CurrencyManager.GetItemCount`) with exact matches: `26533` (3610), `10307` (203), `26807` (582), `33138` (10), `41784` (1708), `21073` (0).
  - `search_tools` queries for `aetherytes`, `titles`, `currency`, and `nuts` all returned `get_player_info`.
- **Release pipeline**: Pushing `main` triggers `release.yml` (`plan` → `build` → `publish` → `sync`) to build, publish, and verify the Release and `NiGuangOwO/DalamudPlugins` index hashes.

### Limitations

- An absent currency-manager entry does not confirm a zero balance; callers should inspect `currencyCoverage`.
- Does not cover hypothetical `CurrencyManager` layout changes across untested game builds or regions.
