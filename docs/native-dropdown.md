# 原生下拉框

下拉框内部的复选框与列表由组件自身接收事件；直接向 addon 发按钮事件可能无法展开列表，单独调用 `SelectItem` 也可能只改文字不触发逻辑。

使用流程：

1. `list_addon_elements` 查询 `componentType="DropDownList"`，记录 `nodeId`/`componentPath`。
2. `get_addon_dropdown` 读取当前下标、选项、`isOpen` 和 `openStateChangePending`。支持关闭状态读取，默认每页 40 项、最多 100 项、总数上限 1024。空或不可读文字保留 `null`，并设 `scanIncomplete=true`。
3. `set_addon_dropdown_open` 设置 `open=true`/`false`（可先 `dryRun=true`）。校验内层复选框、所属 ULD 与唯一注册的 `ButtonClick` 接收者，经 SDK 修改勾选状态后通知所属下拉组件一次。
4. 重新读取，等待 `isOpen=true` 且 `openStateChangePending=false`。
5. `select_addon_dropdown_item` 传入已观察的 `index` 与精确 `expectedLabel`，并用 `expectedIndex`、`expectedAddonId` 保护旧状态。先预览再执行。拒绝关闭/切换中的列表、禁用项、标签不匹配、身份变化及不唯一的事件接收者。
6. 复核目标业务状态（`exactMatch` 仅反映原生选中下标/文字）。

示例（ID 随运行时变化）：

```json
{"addon":"AreaMap","nodeId":10,"max":3}
```

```json
{"addon":"AreaMap","nodeId":10,"open":true,"expectedOpen":false,"expectedAddonId":20}
```

```json
{"addon":"AreaMap","nodeId":10,"index":1,"expectedLabel":"利姆萨·罗敏萨上层甲板","expectedIndex":2,"expectedAddonId":20,"dryRun":true}
```

执行时去掉 `dryRun` 或设为 `false`。选择路径调用 SDK `SelectItem`，确认原生状态到达目标后，再调用 `DispatchItemEvent(ListItemClick)`（要求列表仅向所属下拉组件注册一个该类型事件）。相同选择或相同展开状态不重复派发。选项标签保留 SeString 控制数据，须原样传入。

动画/状态切换 pending 时 `exactMatch=false`，需等待后重读；身份变化返回 `verified=false`，需重新发现控件。
