# Native UI input and migration / 原生 UI 操作及迁移

`press_game_key` and `hold_game_key` are removed, and `input` rejects `target="game"`. `input` playback and `imgui_*` target Dear ImGui plugin windows; gameplay uses `move_to_position` and dedicated movement/action tools.

`press_game_key` 和 `hold_game_key` 已移除，`input` 拒绝 `target="game"`。`input` 播放和 `imgui_*` 面向 Dear ImGui 插件窗口；游戏内移动与技能使用 `move_to_position` 等专用工具。

1. Discover the addon with `list_loaded_addons`, then inspect it with `read_addon_text` or `list_addon_elements`.
2. Use a typed adapter such as `open_addon` or [`select_addon_menu_item`](menu-selection.md). For a known callback contract, call `fire_addon_callback` with the exact addon name, observed `addonId`, typed arguments, and `dryRun=true` first (validates target and payload shape only).
3. If no path exists, observe the native event or callback arguments and add a bounded adapter. Do not substitute virtual keys, screen coordinates, or external input simulation. Re-read addon or game state after dispatch.

1. 用 `list_loaded_addons` 定位窗口，再用 `read_addon_text` 或 `list_addon_elements` 查看文字与控件。
2. 优先使用专用适配，如 `open_addon` 或 [`select_addon_menu_item`](menu-selection.md)。回调契约已确认时，向 `fire_addon_callback` 传入精确窗口名、观测到的 `addonId`、带类型参数，并先设 `dryRun=true`（仅校验目标与参数格式）。
3. 若无可用路径，观察原生事件或回调参数并补充有界适配，不要改用虚拟按键、坐标点击或外部模拟输入。派发后回读窗口或游戏状态。
