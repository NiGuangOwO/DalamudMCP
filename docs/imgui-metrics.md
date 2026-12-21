# Dear ImGui 布局与绘制诊断 / Layout and draw diagnostics

## 简体中文

`imgui_metrics` 与 `imgui_window_layout` 只读获取 Dear ImGui Metrics/Debugger 使用的窗口与绘制数据，关闭变更权限时可用，无需打开 Metrics/Debugger 或移动鼠标。

1. 用 `imgui_windows` 获取目标窗口精确 `id`（避免 `##`/`###` 同标题混淆）。
2. 将 `id` 传作 `imgui_window_layout` 的 `windowId`：`layout` 返回窗口/内容/工作区/裁剪矩形、内边距、内容尺寸与滚动上限；`children` 列出当帧直接子窗口与弹窗。`status=inactive` 仅返回身份和状态。
3. 加 `drawCommandLimit`（上限 64）查看绘制批次；加 `includeMeshBounds: true` 对比顶点范围与裁剪矩形（`mesh.extendsOutsideClip=true` 表示存在越界顶点）。
4. 用 `imgui_metrics` 查看整帧与各视口的统计及顶点/索引数。`drawList.orderInViewport` 为窗口自身绘制列表的提交顺序；`notSubmitted` 表示未提交（子窗口/装饰/叠加层可能在其它列表）。

```json
{"windowId": 123456789, "drawCommandLimit": 16, "includeMeshBounds": true}
```

- 矩形格式 `[minX, minY, maxX, maxY]`（ImGui 屏幕坐标）。换算视口帧缓冲：先减 `viewport.drawData.displayPos`，再乘 `framebufferScale`。
- `innerClipRect` 为窗口内容裁剪，`drawList.commands.items[].clipRect` 为单批裁剪。`contentSize` 可能反映上一帧测量值，UI 变动后可重读。
- 快照在下一帧开始前抓取，停帧约 2 秒超时。分页参数：`children.nextOffset` → `childOffset`，`drawList.commands.nextOffset` → `drawCommandOffset`；每页为新快照，对比 `frame` 确认一致。网格检查上限 16,384 个索引，超限报告 `indexBudgetExceeded`（仍保留裁剪和索引范围）。
- 绘制命令不含控件树、表格列或原始文本。像素用 `capture`，焦点用 `imgui_state`，原生游戏 Atk 界面用 addon 工具。

## English

`imgui_metrics` and `imgui_window_layout` read the window and draw data used by Dear ImGui Metrics/Debugger. Both are read-only, work with mutations disabled, and need no debugger window or mouse input.

1. Get the exact `id` from `imgui_windows` (titles can collide or carry `##`/`###` suffixes).
2. Pass it as `windowId` to `imgui_window_layout`. `layout` reports window/content/work/clip rects, padding, content size, and scroll limits; `children` lists current-frame direct child windows and popups. `status=inactive` omits stale geometry.
3. Add `drawCommandLimit` (max 64) for draw batches and `includeMeshBounds: true` to compare indexed mesh bounds against `clipRect` (`mesh.extendsOutsideClip=true` flags vertices outside the clip rect).
4. Use `imgui_metrics` for frame and per-viewport totals. `drawList.orderInViewport` is the submission order of the window's own draw list; `notSubmitted` means it was absent (children, decorations, or overlays may live in other lists).

- Rects are `[minX, minY, maxX, maxY]` in ImGui screen coordinates. Convert to viewport framebuffer via `(pos - viewport.drawData.displayPos) * framebufferScale`.
- `innerClipRect` is window-level content clipping; `drawList.commands.items[].clipRect` is per-batch clipping. `contentSize` can lag by one frame after layout changes.
- Reads snapshot one completed frame before the next frame clears it (~2 s timeout if frames stop). Page with `children.nextOffset` → `childOffset` and `drawList.commands.nextOffset` → `drawCommandOffset`, comparing `frame` across pages. Mesh inspection caps at 16,384 indices (`indexBudgetExceeded` retains clip and index range).
- Draw commands do not expose a widget tree, table columns, or original text. Use `capture` for pixels, `imgui_state` for input focus, and addon tools for native Atk windows.
