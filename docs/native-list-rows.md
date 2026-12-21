# 原生列表和树形列表行

`get_addon_list_row` 和 `activate_addon_list_row` 支持直接归属 `List` 或 `TreeList` 的 `ListItemRenderer`。先用 `list_addon_elements` 获取行文字与完整 `componentPath`。

节点 ID 不能当作真实行索引。例如 `nodeId=6, componentPath=[9,61004]` 中，`9` 是树形列表、`61004` 是行渲染节点、`6` 是内部文字节点。查询渲染节点：

```json
{"addon":"TelepotTown","nodeId":61004,"componentPath":[9],"expectedAddonId":129}
```

返回真实 `rowIndex`、选中行、列表长度、可见性、更新状态及直接文字节点。限制：每渲染节点 ULD 最多 256 个、文字最多 16 个、每条最多 512 字节；未知文字、重复 ID 或超限时设 `scanIncomplete=true`。

激活须传入真实下标和唯一可见文字：

```json
{"addon":"TelepotTown","nodeId":61004,"componentPath":[9],"expectedAddonId":129,"expectedIndex":6,"expectedText":"冒险者行会前（锻铁匠行会/铸甲匠行会/黑涡团）","dryRun":true}
```

去掉 `dryRun` 或设为 `false` 执行。工具校验可见/启用、布局稳定、SDK 返回的渲染器匹配、选项未禁用且列表仅向当前 addon 注册一个 `ListItemClick` 接收者。未选中时先调用 SDK `SelectItem`，复核行索引、文字、渲染器和布局后，再调用 `DispatchItemEvent(ListItemClick)` 一次。选择后若身份、文字或布局变化，返回 `selectionDispatched=true,inputDispatched=false`，不激活旧内容。

激活**非幂等**：已选中的行仍会被再次激活。不要因即时观察未变化而自动重发，应延后复核 UI 或客户端状态。
