# 通过运行时发现插件功能

操作目标插件时，通过 MCP 读取已安装版本、命令帮助与实际界面，不要读取目标插件本地源码来发现入口。

## 命令与界面入口

`list_plugin_commands` 读取 `ICommandManager.Commands` 中的命令、帮助、`showInHelp` 与处理器程序集名（不执行命令）：

- `query` 匹配命令、帮助与程序集，最多 128 字符。
- `limit` 1–100（默认 30），按 `nextCursor` 分页。
- 扫描上限 4096 项（超限返回 `scanIncomplete`）；单条帮助上限 4096 字符（`helpTruncated`）。
- 共用命令框架可能掩盖实际所有者程序集。

```json
{"query":"Questionable","limit":30}
```

`open_plugin_ui` 调用 `IExposedPlugin.OpenMainUi` / `OpenConfigUi`（受变更权限控制）。要求唯一精确匹配的已加载插件；未加载、重名或不支持的回调会被拒绝，不降级为聊天命令。`requested=true` 后通过 addon/ImGui 状态确认窗口。

```json
{"pluginName":"Questionable","ui":"main"}
```

## 部族任务读取

`get_tribal_quest_state` 在游戏线程读取 `QuestManager`：

- `allowanceRemaining`：来自 SDK 的额度查询；函数未解析时返回 `null` 和 `allowanceError`。
- `tribes`：通过 `BeastTribe`、`BeastReputationRank` 表解析名称、等级、友好度、上限等级和 `Level` 记录；未知等级的 `isMaxRank` 为 `null`。
- `dailyQuests`：返回日常账本中的任务名、原始标记、受理/当日完成状态与序列。完整 `Quest` 表行号可能不同于插件展示的短任务号。

可用性以当前 NPC 菜单为准；交付验证检查当日完成标记、系统消息和友好度变化。
