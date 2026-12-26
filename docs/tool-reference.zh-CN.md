# 工具参考

[English](tool-reference.md) | 简体中文 · [返回 README](../README.zh-CN.md)

全部 104 个已注册工具总览（由 205 个整合而来，保持严格读写分离）。默认暴露模式为 `compact`：`tools/list` 初始仅返回 15 个核心工具与 3 个元工具（`search_tools`、`invoke_tool`、`manage_toolsets`）。可通过会话参数 `?mode=full` / `?mode=toolsets` / `?toolsets=<csv>` 或桥接 CLI 参数覆盖；分页时跟随 `nextCursor`。修改型工具仅在启用 `AllowMutatingTools` 后出现。

## 暴露模式元工具（`compact` / `toolsets`）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `search_tools` | 按关键词或工具集检索完整可见目录（按需返回 schema）。 | `query`、`toolset`、`limit` |
| `invoke_tool` | 在不展开 `tools/list` 的前提下调用任意可见非核心工具。 | `name`、`arguments` |
| `manage_toolsets` | 列出、启用、禁用或重置当前会话的可选工具集。 | `action`（`list`/`enable`/`disable`/`reset`）、`toolsets` |

## 开发与运行时探索

| 领域 | 工具 | 文档 |
| --- | --- | --- |
| 开发构建就绪 | `dev_plugin_query`（`list`/`state`/`wait`）、`dev_plugin_control`（`load`/`reload`/`set_settings`/`unload`/`remove`） | [addon-probes-and-dev-loader.md](addon-probes-and-dev-loader.md) · [dev-plugin-management.md](dev-plugin-management.md) |
| 插件功能发现 | `list_plugin_commands`、`open_plugin_ui` | [runtime-plugin-discovery.md](runtime-plugin-discovery.md) |
| 日志与持有量 | `get_dalamud_log`、`search_item_holdings` | [dalamud-logs.md](dalamud-logs.md) · [item-holdings.md](item-holdings.md) |
| Agent 指引 | `get_agent_guidance` | [agent-guidance.md](agent-guidance.md) |
| 运行时探索 | `service_list`、`object_access`、`ffcs_index`、`ffcs_call`、`mem_read`、`mem_write`、`mem_scan`、`observe`、`evidence`、`control`（`State`/`Threads`/`Trace`） | [runtime-explorer.md](runtime-explorer.md) |
| 截图与输入 | `capture`（支持 `area`、`save`、`ttlSeconds`、`allowCached`、`includeImage`、`imageContent`、`screenshot`、`region`、`maxDimension`）、`input` | Windows Graphics Capture + Dear ImGui 输入；原生文字优先 `read_addon_text`。 |
| 本机多开协作 | `list_local_clients`、`move_local_clients_and_wait` | [local-cooperation.md](local-cooperation.md) |

## 专用原生工具

| 领域 | 工具 | 文档 |
| --- | --- | --- |
| 地图、连线与装备属性 | `map_query`（`convert`/`flags`/`nearest_aetheryte`）、`get_character_tethers`、`get_item_stat_breakdown` | [read-only-state.md](read-only-state.md) |
| 界面模型与语义动作 | `read_addon_model`、`list_addon_actions`、`invoke_addon_action` | [addon-models.md](addon-models.md) |
| 菜单、复选框、文本、数字 | `select_addon_menu_item`、`set_addon_checkbox`、`set_addon_text_input`、`set_addon_numeric_input` | [menu-selection.md](menu-selection.md) · [checkboxes.md](checkboxes.md) · [native-text-input.md](native-text-input.md) · [native-numeric-input.md](native-numeric-input.md) |
| 右键菜单、下拉框、列表行 | `open_addon_context_menu`、`get_inventory_context`、`get_addon_dropdown`、`addon_dropdown_control`（`set_open`/`select_item`）、`get_addon_list_row`、`activate_addon_list_row` | [inventory-context-menu.md](inventory-context-menu.md) · [native-dropdown.md](native-dropdown.md) · [native-list-rows.md](native-list-rows.md) |
| 地图状态与原始派发 | `get_map_state`、`get_addon_native_dispatch` | [map-state.md](map-state.md) · [native-dispatch.md](native-dispatch.md) |
| 组合工作流 | `interact_with_npc`、`click_addon_button_and_wait`、`reset_striking_dummy_enmity` | [gameplay-workflows.md](../.agents/skills/dalamud-development/references/gameplay-workflows.md) |

另见：[native-image-parts.md](native-image-parts.md)、[native-click-parameters.md](native-click-parameters.md)、[native-key-input.md](native-key-input.md)。

## 客户端与会话

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_client_state` | 登录状态、区域、地图、分线、语言、PvP/GPose 与状态标志。最先调用。 | 无 |
| `get_local_player` | 角色身份、区服、职业、等级、HP/MP、位置、状态及 `PlayerState` 信息。 | 无 |
| `get_position` | 轻量读取世界坐标、朝向、区域/地图与移动标志。 | `towardGameObjectId` |
| `get_conditions` | 当前为 true 的 `ConditionFlag` 及常用布尔值。 | 无 |
| `get_unlock_state` | 查询坐骑、宠物、情感动作、任务、配方、成就等解锁状态。 | `type`（23 种）、`id` |
| `get_player_info` | 读取一项角色信息：属性、职业等级、货币、称号/成就、以太之光、量表、冷却、伙伴或副本状态。货币包括狩猎坚果、工票和特殊玩法货币。`currencyCoverage` 标记可读取的数据源，货币管理器记录的 `slot` 为 null。未返回某项记录不代表余额为零。见[冷却与配装状态](ability-gearset-state.md)。 | `section`（`attributes`/`job_levels`/`currency`/`titles_achievements`/`aetherytes`/`job_gauge`/`cooldowns`/`buddy_list`/`duty_state`）、`titleId`、`achievementId`、`max` |

## 游戏对象

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_game_objects` | 对象表列表（未登录可用；距离需本地玩家）。 | `objectKind`、`nameContains`、`maxDistance`、`detailed`、`max` |
| `find_game_object` | 按 ID 或精确名称查找（含同名候选）。 | `entityId`、`gameObjectId`、`name` |
| `get_party` | 本地小队或跨服分组（`auto` 优先跨服）。 | `scope`（`auto`、`local`、`crossRealm`） |
| `get_world_state` | 读取目标、活跃 FATE、附近存活战斗 NPC 或原始对象表地址/条目数。 | `section`（`targets`/`fates`/`nearby_enemies`/`object_table_info`）、`fateId`、`radius`、`max` |

## 物品栏、配装与技能

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_inventory` | 四个主背包（`bags`，默认）或当前装备（`equipment`）。 | `section`（`bags`/`equipment`） |
| `get_armoury_inventory` | 实时兵装库容量/物品与背包装备目标分类。 | 无 |
| `move_inventory_item_to_armoury` | 经原生右键菜单将一件背包装备放入兵装库（默认 `dryRun=true`）。见[兵装库转移](armoury-transfers.md)。 | `container`、`slot`、`expectedItemId`、`dryRun` |
| `search_item_holdings` | 跨背包、装备、兵装库、鞍囊与已访问雇员搜索物品。 | `itemId` 或 `name`、`contains`、`isHq`、`scopes`、`includeCached`、`offset`、`maxResults` |
| `get_gearsets` | 已保存配装（扫描全部 100 槽位）与当前 `equipmentMatches`。 | 无 |

## 游戏数据（Excel）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `game_data` | 列出数据表、查看表结构、搜索文本列或按 ID 读取行（最多 120 列；引用为 `{"rowId": n}`）。 | `action`（`list_sheets`/`sheet_info`/`search`/`row`）、`sheet`、`query`、`exact`、`filter`、`max`、`rowId`、`subrowId` |
| `lookup_game_entity` | 按 `id` 或 `name` 查询物品、技能、状态、区域或职业（`class_job` 省略 `id` 列出全部）。 | `kind`（`item`/`action`/`status`/`territory`/`class_job`）、`id`、`name`、`contains` |

## 原始内存与直接结构体

`memory_read` 支持格式：`hexdump`、`bytes`、`u8`–`u64`、`i8`–`i64`、`f32`、`f64`、`bool`、`string`、`utf16`、`pointer`。地址使用 `"0x..."` 十六进制字符串。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `memory_read` | 读取绝对地址（hexdump 上限 4096 字节或标量）、解引用指针链（最多 16 级）或读取对象基址加偏移。 | `action`（`address`/`pointer_chain`/`object`）、`address`、`format`、`valueFormat`、`length`、`offsets`、`entityId`、`objectIndex`、`localPlayer`、`offset` |
| `memory_inspect` | 查询 OS 内存页属性（最多 64 个区域）、模块基址/节信息，或扫描 `??` 通配符字节模式。 | `action`（`region`/`module_info`/`scan_signature`）、`address`、`length`、`section`、`signature`、`maxResults` |
| `get_active_statuses` | 读取 60 槽 `StatusManager`（保留原生槽位索引和头部字段）。 | `address`、`entityId`、`objectIndex`、`localPlayer`、`max` |

## 原生 UI 与探针

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `addon_window` | 打开或关闭允许列表窗口（背包走 `UIModule` 并读回状态）。见[背包窗口](inventory-ui.md)。 | `action`（`open`/`close`）、`addon` |
| `get_addon_state` | 允许列表窗口活动状态（背包读取真实窗口状态）。 | 无 |
| `list_loaded_addons` | 列出已加载原生窗口名与 ID。 | `nameContains`、`visibleOnly`、`max` |
| `list_addon_elements` | 筛选任意已加载窗口节点（推荐 `detail=compact`、`visibleOnly`）。见[addon 查询](addon-queries.md)。 | `addon`/`addonId`、`label`、`containsMatch`、`componentType`、`visibleOnly`、`enabledOnly`、`clickableOnly`、`detail`、`allNodes`、`maxDepth`、`maxNodes` |
| `read_addon_text` | 原生界面文字首选只读工具（可见标签 + 字符串 `AtkValue`）。见[原生文字](addon-text.md)。 | `addon`/`addonId`、`contains`、`visibleOnly`、`includeNodeText`、`includeAtkValues`、`maxNodeTexts`、`maxValueTexts`、`maxTextLength`、`maxDepth` |
| `get_addon_strings` | 读取原始 `AtkValue` 表。 | `addon`/`addonId`、`maxValues`、`stringsOnly` |
| `addon_node_probe` | 节点几何、变换、可见性、动画、`AtkValue` 与 Image 图集信息（单帧快照或多帧采样）。 | `action`（`snapshot`/`sample`）、`addon`、`nodeIds`、`componentId`/`componentPath`、`frames`、`intervalFrames` |
| `click_addon_element` | 经虚函数表派发一次 UI 事件（或按 `index` 点列表）。 | `addon`/`addonId`、`nodeId`/`index`、`componentPath`、`event`、`param` |
| `click_addon_when_node_matches` | 逐帧监控，匹配宽度、x/y 锚点或局部旋转角时点击一次。 | `addon`、`observeNodeId`、`clickNodeId`、`componentPath`、范围/轴、守卫 |
| `fire_addon_callback` | 用已确认载荷调用 `AtkUnitBase.FireCallback`（支持 `dryRun`）。 | `addon`、`addonId`、`values`、`types`、`strings`、`close`、`dryRun` |
| `duty_finder_query` | 读取内容查找器队列状态或 `AddonContentsFinder.DutyList` 条目。 | `action`（`state`/`list`）、`addon`、`addonId`、`maxItems`、`includeNames` |
| `duty_finder_control` | 打开/高亮副本、勾选匹配副本（默认 `dryRun=true`）或切换副本分组。 | `action`（`open`/`check`/`select_group`）、`cfc`、`unrestricted`、`hideIfShown`、`addon`、`addonId`、`expectedName`、`dryRun` |
| `addon_probe_control` | Hook/取消 Hook 窗口 `ReceiveEvent`、节点首监听器或全局 `FireCallback`。 | `probe`（`receive_event`/`receive_event_listener`/`callback`）、`action`（`enable`/`disable`）、`addon`/`addonId`、`nodeId` |
| `addon_probe_dump` | 导出已捕获的 `ReceiveEvent` 或 `FireCallback` 调用。 | `probe`（`receive_event`/`callback`） |

## Dear ImGui

仅面向 Dear ImGui 插件界面（虚拟指针，不移动系统鼠标，真人输入优先）。见 [imgui-input.md](imgui-input.md) 与 [imgui-metrics.md](imgui-metrics.md)。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `imgui_query` | 读取指针/焦点/调度器状态（`state`）或列出 ImGui 窗口（`windows`）。 | `action`（`state`/`windows`）、`contains`、`onlyActive`、`onlyVisible`、`max` |
| `imgui_frame` | 已完成帧计数器（`metrics`）、窗口布局/绘制命令（`layout`）或等待帧数（`wait`）。 | `action`（`metrics`/`layout`/`wait`）、`windowId`、`childOffset`、`childLimit`、`drawCommandOffset`、`drawCommandLimit`、`includeMeshBounds`、`frames` |
| `imgui_input` | 虚拟指针移动/点击/滚轮、组合键、带租约按键按住（`holdMs`）、UTF-8 文本、悬停网格采样或取消待执行输入。 | `action`（`mouse_move`/`mouse_click`/`mouse_scroll`/`key_press`/`key`/`text`/`hover_grid`/`cancel`）、`x`、`y`、`button`、`double`、`deltaX`、`deltaY`、`key`、`ctrl`、`shift`、`alt`、`down`、`holdMs`、`text`、`charsPerFrame`、`x0`/`y0`/`x1`/`y1`、`cols`、`rows`、`settleFrames`、`expectedWindow`、`expectedId` |

## 角色控制、移动与聊天

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `execute_action` | 施放 Action 技能（支持可选就绪等待与条件守卫）。 | `actionId`/`actionName`、`targetObjectId`、`dryRun`、守卫、`readyWaitMs` |
| `equip_gearset` | 装备/重应用配装并核对装备 ID/HQ。 | `gearsetId`、`name` |
| `set_target` | 按 ID 或名称设置目标（`focus=true` 时设置/清除焦点目标）。 | `targetObjectId`、`targetName`、`focus` |
| `character_control` | 触发职责/通用动作、与目标交互、下坐骑、中断读条、接受复活、疾跑/自动奔跑、跳跃或面向目标。 | `action`（`duty_action`/`general_action`/`interact_target`/`dismount`/`cancel_cast`/`accept_raise`/`toggle_sprint`/`jump`/`toggle_autorun`/`face_target`）、`slot`、`actionId` |
| `nav_move` | 发起 Navex/vnavmesh 寻路（至坐标、对象 ID 或最近命名对象）或取消移动。 | `action`（`position`/`entity`/`nearby`/`stop`）、`x`/`y`/`z`、`gameObjectId`、`name`、`maxDistance`、`includePlayers`、`allowFlight` |
| `move_and_wait` | 有界 Navex/vnavmesh 寻路并核验到达距离。 | `expectedTerritoryId`、`position` 或 `gameObjectId`+`expectedBaseId`、`mode`、`arrivalRadius`、`dismountOnArrival`、`timeoutMs`、`dryRun` |
| `teleport_to_aetheryte` | 传送至已解锁以太之光（正常消耗金币）。 | `aetheryteId`、`name`、`territoryId`、`subIndex` |
| `send_chat` / `slash_command` | 普通发言（拒绝 `/` 开头）与斜杠命令。见[命令与发言分离](chat-command-separation.md)。 | `message`、`channel`、`target` / `command` |
| `set_game_window_state` | 最小化/恢复游戏窗口（未登录可用）。 | `state` |

## IPC、事件、日志与任务

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `plugin_bridge_query` | 列出 IPC 端点、读取推送数据（最新优先）或订阅/排空/取消订阅推送队列。 | `action`（`list_endpoints`/`query_push`/`subscribe`/`poll`/`unsubscribe`）、`pluginName`、`key`、`count`、`capacity`、`maxItems` |
| `plugin_ipc` | 注册或调用声明的 IPC 端点（`call` 严格校验 JSON 参数类型）。见 [ipc-string-queries.md](ipc-string-queries.md)。 | `action`（`register`/`call`）、`pluginName`、`methodName`、`signature`、`description`、`value` |
| `events` | 倒序查询近期事件（`query`）或等待晚于 `afterId` 的匹配事件（`wait`）。 | `action`（`query`/`wait`）、`types`、`count`、`since`、`before`、`afterId`、`timeoutMs` |
| `event_config` | 读取（`get`）或更新（`configure`）事件采集类别、范围与节流配置。 | `action`（`get`/`configure`）、`playerStats`、`targetStats`、`objectRange`、`objectTypes`、`nearbyPlayerRange`、`combatEvents`、`systemEvents`、`throttleMs` |
| `get_chat_log` | 缓冲聊天记录（1000 条；`lastId` → `afterId`）。 | `count`、`chatType`、`sender`、`contains`、`afterId`、`since`、`before` |
| `get_quests` | 任务进度（搜全部客户端语言）、可接任务或部族限额与友好度。 | `action`（`status`/`available`/`tribal`）、`questId`、`query`、`nameContains`、`maxResults` |

## 战斗记录与网络抓包

- **战斗诊断与记录**（[combat-diagnostics.md](combat-diagnostics.md)、[combat-recording.md](combat-recording.md)）：
  - `combat_frames`（`snapshot`/`sample`）
  - `combat_recording_configure`（修改型）
  - `combat_recording_query`（`status`/`list`/`wait`/`read`/`analyze`/`export`）
- **网络抓包与包体结构**（[network-packets.md](network-packets.md)、[packet-schemas.md](packet-schemas.md)）：
  - `network_capture_control`（修改型：`start`/`stop`/`refresh_opcodes`）
  - `network_capture_inspect`（`status`/`list`/`read`/`parse`/`decode`/`compare`）
  - `network_reference`（`opcode_lookup`/`packet_schema`/`check_updates`）

## 已安装插件与仓库

详见[安装器说明](plugin-installer.md)。修改型安装器操作返回 `operationId`，需用 `plugin_installer_query(action=operation)` 轮询至终态。

| 工具 | 描述 | 参数 |
| --- | --- | --- |
| `plugin_list` / `plugin_describe` | 已安装插件列表与完整 manifest。 | `query`、`cursor`、`limit` / `pluginName`、`isDev` |
| `plugin_installer_query` | 列出配置/运行时仓库、浏览可安装目录或查询操作状态。 | `action`（`repositories`/`available`/`operation`）、`query`、`repositoryUrl`、`cursor`、`limit`、`operationId` |
| `plugin_installer_manage` | 管理第三方仓库或安装/卸载/禁用仓库插件（拒绝操作 MCP 自身）。 | `action`（`add_repository`/`remove_repository`/`set_repository_enabled`/`refresh_repositories`/`install`/`uninstall`/`disable`）、`url`、`enabled`、`internalName`、`repositoryUrl`、`expectedVersion`、`testing` |
