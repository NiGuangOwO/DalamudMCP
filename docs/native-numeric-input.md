# 原生数字输入框

`set_addon_numeric_input` 调用安装 SDK 的 `AtkComponentNumericInput.SetValue` 设置原生 `NumericInput`。从 `list_addon_elements` 复制 `nodeId`/`componentPath`，先用 `dryRun=true` 读取当前值和动态 `min`/`max`。目标值须为 JSON 原生整数，且位于 `Int32` 与控件当前范围内（不做类型强制转换或夹取）。

支持 `expectedValue` 与 `expectedAddonId` 校验旧状态；重复设置当前值跳过 `SetValue`。返回 `before`、`value`、`min`、`max`、`dispatched`、`changed`、`verified` 和 `exactMatch`（预检时表示当前值是否等于目标）。

该工具受可变更操作开关约束（含预检）。在框架线程校验窗口身份、可见/就绪状态、组件路径、`NumericInput` 类型与结构、`OwnerNode`/`OwnerAddon`、有效可见/启用标记及可执行 `SetValue` 地址。写入后重新解析窗口与节点；身份变化返回 `verified=false`。

不发送 Enter、不按“确定”、不选择菜单项，也不构造 addon callback。
