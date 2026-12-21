# Native addon models and semantic actions / 原生界面模型与语义动作

[Tool reference](tool-reference.md) · [工具参考](tool-reference.zh-CN.md)

## 简体中文

`read_addon_model`（只读）接受以下精确的已加载 `addon` 名称。窗口未打开、隐藏或未就绪时返回 `available=false`。

| addon | 字段与范围 |
| --- | --- |
| `Synthesis` | 制作物品、进展、品质、耐久、步骤、状态、HQ 概率与收藏价值；只读制作窗口。 |
| `Gathering` | SDK 物品数组、采集次数、当前项目名称、成功率、额外获得率显示值与项目等级；不自动采集。 |
| `Shop` | 普通金币商店原生行号、物品 ID、单价；`offset` 0–511、`maxEntries` 1–100（默认 40），跟随 `data.nextOffset`。排除兑换商店。 |
| `RetainerList` | 探险币数量及当前列表雇员的姓名、等级、背包占用、金币和激活标志；不含未打开雇员仓库。 |
| `Repair` | SDK 全部修理按钮的节点 ID、启用/可见状态及无可修理物品提示。 |

返回 `data`（语义字段）、`fieldSources`（SDK 字段或 `AtkValue` 下标）、`unknown`（缺失/类型不匹配/不合理的字段，值为 `null`）和 `complete`（本次读取是否完整）。商店分页中 `truncated=true` 表示未读完整份清单。

`list_addon_actions` 无参返回静态适配目录，传入 `addon` 时附带当前模型：

- `RetainerList` / `select_retainer`：需要 `index`、精确 `expectedName` 及激活状态；通过显式类型原生回调打开雇员菜单。
- `Repair` / `request_repair_all`：要求 SDK 按钮可见、启用、归属当前窗口且存在指向该窗口的唯一注册 `ButtonClick`；派发一次原生事件，不自动接受确认对话框。

`invoke_addon_action` 需要 `expectedAddonId` 和 `snapshotId`。完整的雇员/修理模型会签发 15 秒有效的快照；执行前重新解析窗口并核对地址、ID、角色与业务字段。`dryRun` 默认 `true`（预检不派发、不消耗快照）。实际派发消耗快照，同一未变状态即使签发新快照也不能重复派发。战斗、切区、回放或已存在 `SelectString`/`SelectYesno` 时拒绝执行。含 `dryRun` 在内均需变更权限。

框架线程最多等待 2 秒观察新的 `expectedNextAddon`（雇员选择同时要求源列表隐藏）。`inputDispatched=true` 仅表示已派发；`outcomeVerified=true` 仅表示观察到该菜单/确认窗口转换并解除待确认阻挡。帧等待有限时，过期排队动作不会补发；未观察到转换时不要自动重试，需复核结果界面文本与状态。

`get_party` 支持 `scope=auto|local|crossRealm`：`auto` 优先活跃 SDK 跨服分组，否则回退本地 `IPartyList`；`local` 保留本地视图；`crossRealm` 读取原生跨服代理。返回 `source`、`coverage`、`complete` 和 `crossRealm`（保留组、槽位和原生编号）。无唯一匹配的本地活动对象时，远端 HP/MP、状态和坐标为 `null`；忽略非活跃代理残留数据，不推测回放队伍或展开同服联军其他分组。

## English

`read_addon_model` (read-only) takes an exact loaded `addon`: `Synthesis`, `Gathering`, `Shop`, `RetainerList`, or `Repair`. Absent, hidden, or unready windows return `available=false`.

Models expose crafting progress/quality/durability/condition, gathering items and displayed rates, basic gil shop rows/item IDs/prices, the visible retainer roster and venture currency, or SDK repair button state. Only `Shop` pages: `offset` 0–511, `maxEntries` 1–100 (default 40), following `data.nextOffset`. Exchange shops are excluded.

Responses contain `data`, `fieldSources` (SDK fields or `AtkValue` indices), `unknown` (missing, mistyped, or implausible fields kept `null`), and `complete`. Shop responses with `truncated=true` are partial pages.

`list_addon_actions` returns the static adapter catalog and, when `addon` is passed, its current model:

- `RetainerList` / `select_retainer`: requires active row `index` and exact `expectedName`; opens the retainer menu via a typed native callback.
- `Repair` / `request_repair_all`: requires a visible, enabled, window-owned SDK button with an exact registered addon `ButtonClick`; dispatches once without accepting the confirmation dialog.

`invoke_addon_action` requires `expectedAddonId` and a `snapshotId` (15 s TTL, issued by a complete retainer/repair model). Execution re-resolves the window and verifies address, ID, character, and business fields. `dryRun` defaults to `true` (does not dispatch or consume the snapshot). Dispatch consumes the snapshot and blocks repeats against unchanged state even with a new snapshot. Combat, zoning, replay, and existing `SelectString`/`SelectYesno` windows are refused. Mutation permission is required even for `dryRun`.

The framework thread waits up to 2 s for a newly visible `expectedNextAddon` (retainer selection also requires the source list hidden). `inputDispatched=true` covers dispatch; `outcomeVerified=true` covers only that menu/confirmation transition and releases the pending-action guard. Expired queued actions cannot fire late; do not auto-retry unconfirmed dispatches. Read resulting UI text and state afterward.

`get_party` accepts `scope=auto|local|crossRealm`. `auto` prefers an active SDK cross-realm roster, else local `IPartyList`; `local` preserves the local view; `crossRealm` reads the native proxy directly. Responses include `source`, `coverage`, `complete`, and native group/slot indices. Remote HP/MP/status/position are `null` without a uniquely matched live local object. Inactive proxy arrays are ignored; replay rosters are not inferred from nearby objects and other same-world alliance groups are not expanded.

## Provenance and verification

The narrow value-table and retainer callback contracts were adapted from [ECommons commit 7d509413735c63f97b0c220ddf5a971fcca7f915](https://github.com/NightmareXIV/ECommons/tree/7d509413735c63f97b0c220ddf5a971fcca7f915/ECommons/UIHelpers) (MIT). DalamudMCP has no runtime dependency on ECommons.

`tests/AddonModelTest` verifies all five model readers, type/identity errors, protected-page boundaries, cross-realm groups and remote nulls, expiring single-use snapshots, repeat prevention, and isolated native ABI forwarding. `tests/PluginLoadTest` covers catalog registration, read-only discovery, and mutation-gate refusal.
