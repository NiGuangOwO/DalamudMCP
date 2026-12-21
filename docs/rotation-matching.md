# Conditional clicks on rotating nodes

`click_addon_when_node_matches` supports `matchAxis: "rotation"` with inclusive `minRotation` / `maxRotation` in local radians, bounded to `[-pi, pi]` without wraparound. Omit `targetNodeId` and width bounds in this mode. Other match modes keep their rotation/reflection checks.

Observation and single dispatch run on the framework thread under the standard guards: visibility, enabled control, optional integer phase guard, lifetime identity, mutation gate, and the 600-frame / 20-second bound.

## 中文

旋转匹配使用节点局部角度（弧度，范围 `[-pi, pi]`，不跨圈），不依赖桌面坐标，不修改节点状态。该模式不传 `targetNodeId` 或宽度上下界。
