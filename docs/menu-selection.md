# Menu selection / 菜单选择

`select_addon_menu_item` reads `SelectString` and `SelectIconString` entries from native `PopupMenu` structures. It validates owner, list component type, entry count, visibility, enabled state, and label pointers before input. Titles and other `AtkValue` fields are not selectable entries.

`select_addon_menu_item` 从原生 `PopupMenu` 读取 `SelectString` 和 `SelectIconString` 选项，输入前校验所属窗口、列表组件类型、数量、可见性、启用状态及文本指针。标题与其他 `AtkValue` 字段不作为选项。

```json
{"addon":"SelectString","label":"都市传送网","containsMatch":true,"dryRun":true}
```

`indexKind=menuOrdinal` uses a zero-based `index` (the first entry is `0` even when its text lives at `AtkValue[7]`). Omit `dryRun` to dispatch `ListItemClick` through the SDK; selecting or highlighting alone does not activate an entry. `SelectIconString` also requires exactly one verified listener embedded in the popup, waits up to 4 framework ticks for layout to settle, and rechecks the selected label and list before dispatch.

结果 `indexKind=menuOrdinal` 为从零开始的 `index`（首项为 `0`，即使文本位于 `AtkValue[7]`）。移除 `dryRun` 后通过 SDK 派发 `ListItemClick`；仅选中/高亮不会激活选项。`SelectIconString` 还要求唯一的菜单内嵌监听器，等待最多 4 次框架更新并在派发前复核列表和标签。

Ambiguous labels (including substring matches) are refused; pass the full label or an explicit menu ordinal. Recheck the resulting addon or game state after `selected` / `inputDispatched`.

包含匹配命中多项时拒绝操作，应使用完整标签或明确选项编号。`selected` / `inputDispatched` 后需回读后续界面或游戏状态确认结果。

Other layouts are refused. Use a dedicated native adapter or, for known callback contracts, `fire_addon_callback` with preflight rather than inferring arguments from text positions.

其他布局会被拒绝。应使用受支持的原生控件适配；已知回调契约可用 `fire_addon_callback` 预检，不要仅凭文本位置推测参数。

`click_addon_element`'s list-index path searches the bounded ULD node array instead of child/sibling links, rejecting negative/out-of-range indices, unreadable arrays, and ambiguous lists.

`click_addon_element` 的列表索引路径使用有界 ULD 节点数组查找，拒绝负索引、越界索引、不可读数组和不唯一的列表。
