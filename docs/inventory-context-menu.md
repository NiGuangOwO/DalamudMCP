# 背包物品菜单的发现和打开

`open_addon_context_menu` 仅支持 schema 允许列表中的普通随身背包格子窗口及实时可见、启用的 `DragDrop` 控件。它按当前 SDK 事件结构发送一次已注册右键 `DragDropClick`（不发送 `DragDropBegin`/`Insert`、左键或菜单项选择）；快捷栏、任务物品、雇员及其他窗口不在范围内。

## 用法

1. 用 `list_addon_elements` 获取确切 `nodeId`/`componentPath`。
2. 先用 `dryRun=true` 预检，可传 `expectedAddonId` 校验当前窗口 ID。
3. 正式调用发送一次右键。已有 `ContextMenu` 时拒绝重复打开；不要用通用 `event="registered"` 模拟右键（会触发多种事件）。
4. 检查实际出现的 `ContextMenu`，并调用只读 `get_inventory_context`。

## 校验与上下文读取

- **事件校验**：控件类型与所有权、有效可见性、内层 `Icon` 节点与 `DragDrop` 的 ULD 及父节点关系、内层图标组件所有权、唯一的所属 addon `DragDropClick` 监听器、可执行 `ReceiveEvent`。事件链最多遍历 64 项，拒绝不可读/重复/循环节点。参数 `0` 原样保留，外层节点与内层 `Icon` 节点分别按 SDK 布局填入。
- **`get_inventory_context`**：仅在库存上下文代理与当前可见菜单 ID 匹配时返回背包类型、槽位、原生物品 ID、数量、原生标记与所属窗口。不可读、空、符号/dummy 物品或槽位不一致时返回不可用。
- **物品核对**：原生 ID/标记不同于 Dalamud 编码后的 HQ 物品 ID，需用 `get_inventory` 匹配 `container`/`slot` 核对名称、`baseItemId` 与数量。
- **排序与菜单项**：界面排序会使显示格子与 `DragDrop` 引用索引偏离物理槽位，不能从节点编号推测物品。菜单可能含插件扩展项，需先读取实际标签与列表次序。`ContextMenu` 不是 `SelectString`，不能把 `AtkValue` 字段索引当作菜单序号。

## 验证

`NativeUiReadTest` 离线覆盖独立可执行 `ReceiveEvent` 回调、SDK 事件负载、内外层节点区分、预检、参数 `0`、所有权/允许列表/可见性、事件链与执行地址边界，以及上下文目标匹配。
