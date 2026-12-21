# Addon 查询与精简结果

读取当前界面文本优先使用 [`read_addon_text`](addon-text.md)；本页说明控件节点、可见性、筛选与定位。

`list_addon_elements` 接受 `list_loaded_addons` 返回的任意已加载窗口名（不受 `open_addon` 允许列表限制）。默认返回完整字段；常规查找建议使用 `detail="compact"` 与服务端筛选。

```json
{"addon":"DRAutoRetainerWork","label":"改价（全部雇员）","componentType":"Button","visibleOnly":true,"enabledOnly":true,"detail":"compact"}
```

- `label`：去首尾空白、不区分大小写的字面精确匹配（最多 256 字符）；`containsMatch=true` 切换为子串匹配（需非空标签）。不支持正则。
- `componentType`：按 SDK 组件类型筛选（如 `Button`、`CheckBox`），合法值见工具 schema 枚举。
- `visibleOnly`、`enabledOnly`、`clickableOnly`：可组合，默认 `false`。`visibleOnly` 检查窗口、父链和所属组件的有效可见性；`enabledOnly` 检查节点自身启用标记。
- `detail`：`compact` 仅返回 `nodeId`、`componentPath`、组件类型、标签及可见/启用/可点击状态；`full` 保留类型、深度、坐标和尺寸。
- `maxNodes`：匹配上限，1–500（默认 100）；无关节点不计入结果预算。`allNodes` 默认 `false`，仅考虑有标签或可点击节点。

每个节点带 `componentPath`（最外层到最内层的所属组件 ID，顶层为 `[]`）。将该路径与 `nodeId` 传入 `click_addon_element`、`sample_addon_nodes`、`click_addon_when_node_matches` 或快照工具（后者使用 `nodeIds` 数组）。不要与 `componentId` 同时传入。路径按独立 ULD 数组逐层精确查找并校验原生组件所有权；重复 ID、不可读数据或循环路径会拒绝解析，不回退到其他同号节点。

```json
{"addon":"窗口名","nodeIds":[2],"componentPath":[12,5]}
```

路径最多 40 层。它不是生命周期令牌，窗口替换、重开或重启后需重新查询。

`returned` 为返回节点数，`scannedNodes` 为访问过的唯一原生节点地址数。遍历上限：4096 个唯一节点、4096 项根 ULD 数组、512 项单个组件 ULD 数组，组件深度由 `maxDepth` 限制。`scanIncomplete=true` 表示深度、读取或遍历边界导致扫描不完整；此时或超出 `maxNodes` 时 `truncated=true`。截断结果不能证明目标不存在或唯一。

## 有效可见性

节点的 `visible` 综合窗口、原生父链和组件所属范围；`detail=full` 与节点快照同时保留原始标记 `selfVisible`。父链不可读、循环或超过 64 层时返回 `visible=null`、`scanIncomplete=true`，并在 `visibleOnly=true` 下排除。祖先可见性缓存仅限单次查询或单帧快照。

当 `visibleOnly=true` 时，确认有效隐藏的组件不会继续遍历其独立子树；未知可见性仍标记 `scanIncomplete=true`。不检测裁剪、透明度或窗口遮挡。

上述有效可见性同样用于原生节点点击、列表控件发现和条件点击的保护检查。

## 验证

```powershell
dotnet run --project tests/AddonQueryTest -c Release
dotnet run --project tests/NativeUiReadTest -c Release
dotnet run --project tests/ProtocolSmokeTest -c Release
dotnet run --project tests/PluginLoadTest -c Release
./tests/AddonQueryTest/LiveComparison.ps1
./tests/AddonQueryTest/LiveComparison.ps1 -Addon DDungeon -Label '第1层' -VisibleOnly
```

`LiveComparison.ps1` 只调用只读工具，在同一已打开窗口上对比 `full`、`compact` 和标签过滤结果，并用返回路径执行快照读取。默认检查 `_ActionBar` 的标签 `7`，可通过 `-Addon`、`-Label` 和 `-VisibleOnly` 覆盖。扫描不完整、目标缺失或结果不一致时脚本失败。运行前核对 `/health.buildMvid` 与已测试 DLL 一致。
