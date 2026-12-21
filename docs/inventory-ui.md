# 背包窗口的打开、关闭和状态

`open_addon("inventory")` 与 `close_addon("inventory")` 调用当前 SDK 的 `UIModule.OpenInventory(0)` 与 `UIModule.CloseInventory()`（`0` 为普通物品背包类型）。其他窗口继续使用各自 agent 的 Show/Hide 路径。

背包 agent 常驻，关闭所有背包窗口后仍可能报告活动，因此 `get_addon_state` 对 `inventory` 使用 `UIModule.IsInventoryOpen()`；读取失败时归入 `unknown`。

## 返回与执行约束

- 返回字段：`requested`、`dispatched`、`beforeOpen`、`open`、`observed`、`observation="immediate"`；`opened`/`closed` 反映立即读回的目标状态。
- 幂等：已在目标状态时不重复调用原生函数（`dispatched=false`）。若立即读回未达目标，需重新查询确认，不自动重试。
- 原生访问在框架线程执行。调用前完整读取 SDK 模块接口和虚表，验证状态/操作函数位于可执行内存；仅访问固定 SDK 方法。

## 验证

`NativeUiReadTest` 使用安装 SDK 虚表布局及进程内可执行回调，离线覆盖参数 `0`、状态读回、幂等性、状态未变化分支，以及不可读模块/虚表、不可执行操作指针和未解析状态指针的拒绝路径。
