# Addon 文本读取 / Addon text reads

`read_addon_text` 是读取原生界面文字的首选只读工具，用于读取窗口、菜单、对话框或列表当前显示的文本。它不对纹理做 OCR；结构化数据无法确定的视觉信息应报告为未知。

`read_addon_text` is the preferred read-only tool for native UI text in windows, menus, dialogs, and lists. It does not OCR textures; report visual information that structured data cannot establish as unknown.

## 调用 / Call

```json
{"addon":"ScenarioTree","visibleOnly":true,"contains":"任务","maxNodeTexts":50,"maxValueTexts":50}
```

- `addon` 或 `addonId`：选择已加载窗口（先通过 `list_loaded_addons` 获取准确名称）。
- `visibleOnly`：默认 `true`，按 addon、祖先和组件范围过滤；隐藏 addon 的 `AtkValue` 文本也会跳过，并返回 `valueTextsSkipped="addonHidden"`。检查隐藏布局时显式传 `false`。
- `includeNodeText`：默认 `true`，读取 Text 节点、Button 文本和 List 标签，输出至 `nodeTexts`（`text`、`nodeId`、`componentPath`、`visible`，有组件类型时含 `componentType`）。
- `includeAtkValues`：默认 `true`，仅读取字符串类型 `AtkValue`，输出至 `valueTexts`（`text`、`index`、`type`）；标量值使用 `get_addon_strings`。
- `contains`：字面、不区分大小写的子串筛选，最多 256 字符（不支持正则）。
- 边界参数：`maxNodeTexts` / `maxValueTexts` 为 1–500（默认 100），`maxTextLength` 为 32–4096（默认 512），`maxDepth` 为 1–40（默认 12）。

`nodeTexts` and `valueTexts` are returned separately and bounded independently. Node entries retain `nodeId`/`componentPath` for follow-up inspection or input; value entries retain their original `AtkValue` index. `contains` is a literal case-insensitive substring filter.

## 覆盖与去重 / Coverage and de-duplication

- `scannedNodes` 为访问过的唯一原生节点数，受 4096 节点总预算、动态根列表和组件范围限制。
- `nodeTextsTruncated=true`：节点结果达上限或扫描不完整；`valueTextsTruncated=true`：字符串值达上限；`textTruncated=true`：至少一项文本按 `maxTextLength` 截断（对应条目也标记 `textTruncated=true`）。
- `scanIncomplete=true` 表示节点范围未完整遍历；即使 `returned` 小于上限，也不能断言文字不存在。
- Button/List 与其子文本节点文字相同时保留组件来源，抑制重复子文本（`suppressedDuplicateNodeTexts`）；与保留节点文本完全相同的 `AtkValue` 字符串也从 `valueTexts` 抑制（`suppressedDuplicateValueTexts`，原始值见 `get_addon_strings`）。不同组件中的相同文字不合并。

## 相关工具 / Related tools

- `list_loaded_addons`：发现准确 addon 名称与 `valueCount`。
- `get_addon_strings`：读取原始 `AtkValue` 全表、标量或 `stringsOnly=true`。
- `list_addon_elements`：读取控件类型、可见/启用/可点击状态和几何位置。
- `get_addon_node_snapshot`：读取节点坐标、变换、图像 atlas/UV 和图像元数据。
- `sample_addon_nodes`：采样节点几何及图像元数据。
