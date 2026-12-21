# 统一道具持有查询

`search_item_holdings` 为只读查询工具，需提供 `itemId`（基础道具 ID，HQ/NQ 共用）或 `name`（客户端语言道具名）之一。

```json
{"itemId":47197}
```

```json
{"name":"戒指","contains":true,"scopes":["armoury","equipment"],"isHq":true,"maxResults":50}
```

默认精确匹配名称（`contains=true` 启用子串匹配）；省略 `isHq` 时同时包含 HQ/NQ。`scopes` 默认覆盖全部六个范围：

| scope | 范围 |
| --- | --- |
| `inventory` | 四个背包及玩家水晶栏 |
| `equipment` | 当前穿戴装备 |
| `armoury` | 现行兵装库各栏（含主副手、首饰与灵魂水晶，不含已废除腰带栏） |
| `saddlebag` | 两页陆行鸟鞍囊 |
| `premiumSaddlebag` | 两页扩充鞍囊（权限或加载状态不足时标为未知） |
| `retainer` | 已访问雇员的七页仓库、水晶和穿戴装备 |

## 结果与分页

- `totalQuantity`、`nqQuantity`、`hqQuantity` 汇总全部匹配格子，`matchedSlots` 为匹配格数；总量不受分页影响。
- `locations` 返回位置、容器、零起点格子、所属雇员及观察时间。`maxResults` 范围 1–200（默认 100），用 `nextOffset` 分页。每次调用重新观察状态，分页期间物品移动会影响后续结果。
- `coverage` 中每项 `source` 为 `live`、`cached` 或 `unavailable`。仅当所选范围全部实时可读、雇员名单已加载且列出雇员均实时可读，且名称解析成功时，`complete=true`。`complete=false` 时总量仅覆盖已观察范围。

## 被动观察与缓存

- 不主动开窗或请求仓库数据。插件在框架线程每秒快照已加载的鞍囊与雇员容器；仅在对应雇员道具管理窗口可见且就绪时才将仓库标为 `live` 并刷新快照，逐帧检测窗口开关与雇员切换以防串号。未访问雇员在 `retainers` 中标为未知；名单未加载时 `retainerRosterAvailable=false`。
- `includeCached=true`（默认）返回已关闭仓库的最近内存快照（附 `observedAt` 与位置 `ageMs`）；`false` 仅读实时容器。登出、换角色或重载插件后清空缓存。
- 范围不含雇员市场在售、幻化台、收藏柜、房屋储物及其他角色。`get_inventory`、`get_equipment` 接口不变。

## 验证

`dotnet run --project tests/ItemHoldingsTest -c Release` 覆盖跨容器/HQ 汇总、分页总量、未加载与空仓区分、雇员缓存隔离、登出/换角色清理、名称解析、参数边界与雇员切换归属保护；`tests/PluginLoadTest` 检查插件注册。
