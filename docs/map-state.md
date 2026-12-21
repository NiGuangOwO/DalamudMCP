# 地图状态与静态图标

`get_map_state` 为只读工具，从 `AgentMap` 读取当前与选中的地图/区域 ID、缩放、偏移和静态图标。

```json
{"markerOffset":0,"maxMarkers":40}
```

按 `nextMarkerOffset` 翻页，每页核对 `selectedMapId`，不要拼接切换地图前后的页。默认返回 40 条，最多 132 条，参数须为范围内的 JSON 整数。图标数超出安装 SDK 容量时返回 `scanIncomplete=true`，不越界读取。

`mapVisible` 和 `mapReady` 描述 `AreaMap` 窗口。窗口关闭后 `AgentMap` 仍可能保留上次选择。`currentMapId` 与 `selectedMapId` 不同，选中其他地图不会移动角色。

图标返回原生数组下标、图标 ID、数据类型/键和可选 `subtext`。文字最多读取 512 字节，不可读或上限内无 NUL 时返回 `null`，可能含 SeString 控制数据。数据键保留 SDK 原值。

`nativeX/nativeY` 是 `MapMarkerBase.X/Y` 原始有符号值，不是世界坐标或显示坐标，不能传给移动工具。列表仅含静态图标（不含全部任务、动态物体、旗标和临时标记），不支持点击图标或传送。
