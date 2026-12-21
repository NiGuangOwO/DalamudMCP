# 工具参考

[English](tool-reference.md) | 简体中文 · [返回 README](../README.zh-CN.md)

主要工具总览。准确参数约束以运行服务的 `tools/list`（跟随 `nextCursor` 分页）为准；修改型工具仅在启用 `AllowMutatingTools` 后出现。

## 开发与运行时探索

| 领域 | 工具 | 文档 |
| --- | --- | --- |
| 开发构建就绪 | `list_dev_plugins`、`get_dev_plugin_state`、`wait_for_dev_plugin`、`load_dev_plugin`、`reload_dev_plugin`、`set_dev_plugin_settings`、`unload_dev_plugin`、`remove_dev_plugin` | [addon-probes-and-dev-loader.md](addon-probes-and-dev-loader.md) · [dev-plugin-management.md](dev-plugin-management.md) |
| 插件功能发现 | `list_plugin_commands`、`open_plugin_ui` | [runtime-plugin-discovery.md](runtime-plugin-discovery.md) |
| 日志与持有量 | `get_dalamud_log`、`search_item_holdings` | [dalamud-logs.md](dalamud-logs.md) · [item-holdings.md](item-holdings.md) |
| Agent 指引 | `get_agent_guidance` | [agent-guidance.md](agent-guidance.md) |
| 运行时探索 | `service_list`、`object_access`、`ffcs_index`、`ffcs_call`、`mem_read`、`mem_write`、`mem_scan`、`observe`、`evidence`、`control`、`trace`、`data` | [runtime-explorer.md](runtime-explorer.md) |
| 截图与输入 | `capture`、`capture_game_screenshot`、`input` | Windows Graphics Capture + Dear ImGui 输入；原生文字优先 `read_addon_text`。 |
| 本机多开协作 | `list_local_clients`、`move_local_clients_and_wait` | [local-cooperation.md](local-cooperation.md) |

## 专用原生工具

| 领域 | 工具 | 文档 |
| --- | --- | --- |
| 地图、连线与装备属性 | `convert_map_coordinates`、`get_map_flags`、`find_nearest_aetheryte`、`get_character_tethers`、`get_item_stat_breakdown` | [read-only-state.md](read-only-state.md) |
| 界面模型与语义动作 | `read_addon_model`、`list_addon_actions`、`invoke_addon_action` | [addon-models.md](addon-models.md) |
| 菜单、复选框、文本、数字 | `select_addon_menu_item`、`set_addon_checkbox`、`set_addon_text_input`、`set_addon_numeric_input` | [menu-selection.md](menu-selection.md) · [checkboxes.md](checkboxes.md) · [native-text-input.md](native-text-input.md) · [native-numeric-input.md](native-numeric-input.md) |
| 右键菜单、下拉框、列表行 | `open_addon_context_menu`、`get_inventory_context`、`get_addon_dropdown`、`set_addon_dropdown_open`、`select_addon_dropdown_item`、`get_addon_list_row`、`activate_addon_list_row` | [inventory-context-menu.md](inventory-context-menu.md) · [native-dropdown.md](native-dropdown.md) · [native-list-rows.md](native-list-rows.md) |
| 地图状态与原始派发 | `get_map_state`、`get_addon_native_dispatch` | [map-state.md](map-state.md) · [native-dispatch.md](native-dispatch.md) |
| 组合工作流 | `interact_with_npc`、`click_addon_button_and_wait`、`reset_striking_dummy_enmity` | [gameplay-workflows.md](../.agents/skills/dalamud-development/references/gameplay-workflows.md) |

另见：[native-image-parts.md](native-image-parts.md)、[native-click-parameters.md](native-click-parameters.md)、[native-key-input.md](native-key-input.md)。

## 客户端与会话

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_client_state` | 登录状态、区域、地图、分线、语言、PvP/GPose 与状态标志。最先调用。 | 无 |
| `get_local_player` | 角色身份、区服、职业、等级、HP/MP、位置、状态及 `PlayerState` 信息。 | 无 |
| `get_position` | 轻量读取世界坐标、朝向、区域/地图与移动标志。 | `towardGameObjectId` |
| `get_player_attributes` | 面板属性（含装备）与六维基础属性。 | 无 |
| `get_job_levels` | 各职业等级、经验与解锁状态。 | 无 |
| `get_conditions` | 当前为 true 的 `ConditionFlag` 及常用布尔值。 | 无 |
| `get_currency` | 金币、军票、狼印、金碟币、神典石、工票等货币。 | 无 |
| `get_titles_and_achievements` | 单个称号/成就详情或汇总。 | `titleId`、`achievementId` |
| `get_unlock_state` | 查询坐骑、宠物、情感动作、任务、配方、成就等解锁状态。 | `type`（23 种）、`id` |
| `get_aetherytes` | 已解锁以太之光、传送费、区域与收藏标志。 | `max` |

## 游戏对象

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_game_objects` | 对象表列表（未登录可用；距离需本地玩家）。 | `objectKind`、`nameContains`、`maxDistance`、`detailed`、`max` |
| `find_game_object` | 按 ID 或精确名称查找（含同名候选）。 | `entityId`、`gameObjectId`、`name` |
| `get_party` | 本地小队或跨服分组（`auto` 优先跨服）。 | `scope`（`auto`、`local`、`crossRealm`） |
| `get_targets` | 当前、焦点、软、悬停、上一个与 GPose 目标。 | 无 |
| `get_fates` | 当前区域活跃 FATE。 | `fateId` |
| `get_nearby_enemies` | 半径内存活战斗 NPC，按距离排序。 | `radius`、`max` |
| `get_object_table_info` | 原始对象表地址与各数组条目数。 | 无 |

## 物品栏、伙伴、配装与技能

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_inventory` | 四个主背包（合计上限 200 条）。 | 无 |
| `get_armoury_inventory` | 实时兵装库容量/物品与背包装备目标分类。 | 无 |
| `move_inventory_item_to_armoury` | 经原生右键菜单将一件背包装备放入兵装库（默认 `dryRun=true`）。见[兵装库转移](armoury-transfers.md)。 | `container`、`slot`、`expectedItemId`、`dryRun` |
| `search_item_holdings` | 跨背包、装备、兵装库、鞍囊与已访问雇员搜索物品。 | `itemId` 或 `name`、`contains`、`isHq`、`scopes`、`includeCached`、`offset`、`maxResults` |
| `get_equipment` | 当前装备、耐久度与精炼度。 | 无 |
| `get_buddy_list` | 陆行鸟、宠物与信任伙伴。 | 无 |
| `get_duty_state` | 副本状态及关联内容查找器条件。 | 无 |
| `get_gearsets` | 已保存配装（扫描全部 100 槽位）与当前 `equipmentMatches`。 | 无 |
| `get_cooldowns` | 职业、基础职业及职能技能冷却与充能（排除仅 GCD）。见[冷却与配装状态](ability-gearset-state.md)。 | 无 |

## 游戏数据（Excel）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `search_game_data` | 搜索数据表文本列。 | `sheet`、`query`、`exact`、`max` |
| `get_game_data_row` | 按 ID 读取行（最多 120 列；引用为 `{"rowId": n}`）。 | `sheet`、`rowId`、`subrowId` |
| `list_game_data_sheets` | 列出数据表名称。 | `filter`、`max` |
| `get_game_data_sheet_info` | 表行数、列数与可搜索文本列。 | `sheet` |
| `get_item` | 物品常用字段。 | `itemId`、`name`、`contains` |
| `get_action` | 技能字段（`ActionTransient` 描述可能缺失）。 | `actionId`、`name` |
| `get_status` | 状态字段、最大层数与驱散/锁定标志。 | `statusId`、`name` |
| `get_territory` | 区域名、地图、PvP 与坐骑/隐身许可。 | `territoryId`、`name` |
| `get_class_job` | 职业定义（省略 ID 列出全部）。 | `classJobId` |

## 原始内存与直接结构体

`read_memory`/`read_object_memory` 支持格式：`hexdump`、`bytes`、`u8`–`u64`、`i8`–`i64`、`f32`、`f64`、`bool`、`string`、`utf16`、`pointer`。地址使用 `"0x..."` 十六进制字符串。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `read_memory` | 读取绝对地址（hexdump 上限 4096 字节或标量）。 | `address`、`format`、`length` |
| `query_memory_region` | 查询 OS 内存页属性（最多 64 个区域）。 | `address`、`length` |
| `read_pointer_chain` | 解引用指针链（最多 16 级）并返回每步地址。 | `address`、`offsets`、`valueFormat` |
| `get_module_info` | 模块基址、大小及 `.text`/`.data`/`.rdata` 节信息。 | 无 |
| `scan_signature` | 在指定节扫描 `??` 通配符字节模式。 | `signature`、`section`、`maxResults` |
| `read_object_memory` | 读取对象基址加偏移处的内存。 | `entityId`、`objectIndex`、`localPlayer`、`address`、`offset`、`length`、`format` |
| `get_job_gauge` | 读取 `JobGaugeManager` 量表字段与原始字节。 | 无 |
| `get_active_statuses` | 读取 60 槽 `StatusManager`（保留原生槽位索引和头部字段）。 | `address`、`entityId`、`objectIndex`、`localPlayer`、`max` |

## 原生 UI 与探针

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `open_addon` / `close_addon` | 打开/关闭允许列表窗口（背包走 `UIModule` 并读回状态）。见[背包窗口](inventory-ui.md)。 | `addon` |
| `get_addon_state` | 允许列表窗口活动状态（背包读取真实窗口状态）。 | 无 |
| `list_loaded_addons` | 列出已加载原生窗口名与 ID。 | `nameContains`、`visibleOnly`、`max` |
| `list_addon_elements` | 筛选任意已加载窗口节点（推荐 `detail=compact`、`visibleOnly`）。见[addon 查询](addon-queries.md)。 | `addon`/`addonId`、`label`、`containsMatch`、`componentType`、`visibleOnly`、`enabledOnly`、`clickableOnly`、`detail`、`allNodes`、`maxDepth`、`maxNodes` |
| `read_addon_text` | 原生界面文字首选只读工具（可见标签 + 字符串 `AtkValue`）。见[原生文字](addon-text.md)。 | `addon`/`addonId`、`contains`、`visibleOnly`、`includeNodeText`、`includeAtkValues`、`maxNodeTexts`、`maxValueTexts`、`maxTextLength`、`maxDepth` |
| `get_addon_strings` | 读取原始 `AtkValue` 表。 | `addon`/`addonId`、`maxValues`、`stringsOnly` |
| `get_addon_node_snapshot` / `sample_addon_nodes` | 节点几何、变换、可见性、动画、`AtkValue` 与 Image 图集信息。 | `addon`、`nodeIds`、`componentPath`、`frames`、`intervalFrames` |
| `click_addon_element` | 经虚函数表派发一次 UI 事件（或按 `index` 点列表）。 | `addon`/`addonId`、`nodeId`/`index`、`componentPath`、`event`、`param` |
| `click_addon_when_node_matches` | 逐帧监控，匹配宽度、x/y 锚点或局部旋转角时点击一次。 | `addon`、`observeNodeId`、`clickNodeId`、`componentPath`、范围/轴、守卫 |
| `fire_addon_callback` | 用已确认载荷调用 `AtkUnitBase.FireCallback`（支持 `dryRun`）。 | `addon`、`addonId`、`values`、`types`、`strings`、`close`、`dryRun` |
| `probe_receive_event_enable` / `enable_listener` / `disable` / `dump` | Hook 并导出窗口或节点监听器的 `ReceiveEvent` 调用。 | `addon`/`addonId`、`nodeId` |
| `probe_callback_enable` / `disable` / `dump` | Hook 并导出全局 `FireCallback` 调用。 | 无 |

## Dear ImGui

仅面向 Dear ImGui 插件界面（虚拟指针，不移动系统鼠标，真人输入优先）。见 [imgui-input.md](imgui-input.md) 与 [imgui-metrics.md](imgui-metrics.md)。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `imgui_state` | 指针、焦点、悬停/激活/导航 ID、`inputScheduler`、`physicalCursor`。 | 无 |
| `imgui_windows` | 列出 ImGui 窗口的 ID、位置、尺寸与标志。 | `contains`、`onlyActive`、`onlyVisible`、`max` |
| `imgui_metrics` / `imgui_window_layout` | 已完成帧计数器、布局/裁剪矩形、子窗口与绘制命令。 | `windowId`、`childOffset`、`childLimit`、`drawCommandOffset`、`drawCommandLimit`、`includeMeshBounds` |
| `imgui_mouse_move` / `click` / `scroll` | 虚拟指针移动、点击与滚轮事件。 | `x`、`y`、`button`、`double`、`deltaX`、`deltaY`、`settleFrames`、`expectedWindow`、`expectedId` |
| `imgui_key_press` / `imgui_key` / `imgui_text` | 组合按键、带租约按键按住（`holdMs`）与 UTF-8 文本输入。 | `key`、`ctrl`、`shift`、`alt`、`down`、`holdMs`、`text`、`charsPerFrame` |
| `imgui_hover_grid` | 按 `cols x rows` 网格采样悬停窗口与控件 ID。 | `x0`、`y0`、`x1`、`y1`、`cols`、`rows`、`settleFrames` |
| `imgui_cancel_input` / `imgui_wait` | 取消待执行输入 / 等待指定帧数。 | `frames` |

## 角色控制、移动与聊天

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `execute_action` | 施放 Action 技能（支持可选就绪等待与条件守卫）。 | `actionId`/`actionName`、`targetObjectId`、`dryRun`、守卫、`readyWaitMs` |
| `equip_gearset` | 装备/重应用配装并核对装备 ID/HQ。 | `gearsetId`、`name` |
| `use_duty_action` / `use_general_action` | 触发职责动作（1/2）或通用指令。 | `slot` / `actionId` |
| `set_target` / `set_focus_target` | 按 ID 或名称设置（或清除焦点）目标。 | `targetObjectId`、`targetName` |
| `interact_with_target` / `face_target` | 与当前目标交互 / 面向目标。 | 无 |
| `dismount` / `cancel_cast` / `accept_raise` / `toggle_sprint` / `jump` / `toggle_autorun` | 常用角色操作。 | 无 |
| `move_to_entity` / `move_to_nearby_targetable_object` / `move_to_position` | 发起 Navex/vnavmesh 寻路（不等待到达）。 | 目标/坐标、`allowFlight`、`maxDistance`、`includePlayers` |
| `move_and_wait` | 有界 Navex/vnavmesh 寻路并核验到达距离。 | `expectedTerritoryId`、`position` 或 `gameObjectId`+`expectedBaseId`、`mode`、`arrivalRadius`、`dismountOnArrival`、`timeoutMs`、`dryRun` |
| `stop_movement` | 取消当前 Navex/vnavmesh 移动。 | 无 |
| `teleport_to_aetheryte` | 传送至已解锁以太之光（正常消耗金币）。 | `aetheryteId`、`name`、`territoryId`、`subIndex` |
| `send_chat` / `slash_command` | 普通发言（拒绝 `/` 开头）与斜杠命令。见[命令与发言分离](chat-command-separation.md)。 | `message`、`channel`、`target` / `command` |
| `manage_plugin` | 旧版聊天命令生命周期入口（`load` 会核验开发构建）。 | `action`、`pluginName`、`filePath` |
| `set_game_window_state` | 最小化/恢复游戏窗口（未登录可用）。 | `state` |

## IPC、事件、日志与任务

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `query_push_data` | 读取其他插件推送的数据（最新优先）。 | `key`、`count` |
| `register_ipc_endpoint` / `list_ipc_endpoints` / `call_plugin_ipc` | 注册、列出与调用声明的 IPC 端点（调用受变更门控，严格校验参数类型）。见 [ipc-string-queries.md](ipc-string-queries.md)。 | `pluginName`、`methodName`、`signature`、`description`、`value` |
| `plugin_data_subscribe` / `poll` / `unsubscribe` | 按 key 队列缓存并增量排空推送数据。 | `key`、`capacity`、`maxItems` |
| `query_events` / `events_wait` / `configure_event_collection` / `get_event_config` | 事件环形缓冲区（2000 条，默认节流 500 ms）。 | `types`、`count`、`afterId`、`since`、`before`、`timeoutMs` |
| `get_chat_log` | 缓冲聊天记录（1000 条；`lastId` → `afterId`）。 | `count`、`chatType`、`sender`、`contains`、`afterId`、`since`、`before` |
| `get_quest_status` / `get_available_quests` / `get_tribal_quest_state` | 任务进度（搜全部客户端语言）、可接任务、部族限额与友好度。 | `questId`、`query`、`nameContains`、`maxResults` |

## 战斗记录与网络抓包

- **战斗诊断与记录**（[combat-diagnostics.md](combat-diagnostics.md)、[combat-recording.md](combat-recording.md)）：`get_combat_snapshot`、`sample_combat_frames`、`analyze_combat_recording`、`combat_recording_configure`、`combat_recording_status`、`combat_recording_list`、`combat_recording_read`、`combat_recording_wait`、`combat_recording_export`。
- **网络抓包与包体结构**（[network-packets.md](network-packets.md)、[packet-schemas.md](packet-schemas.md)）：`network_capture_status`、`network_capture_start`、`network_capture_stop`、`network_capture_list`、`network_capture_read`、`network_capture_decode`、`network_capture_parse`、`network_capture_compare`、`network_opcode_lookup`、`network_opcode_refresh`、`network_packet_schema`、`network_packet_schema_check_updates`。

## 已安装插件与仓库

详见[安装器说明](plugin-installer.md)。仓库/安装/卸载/禁用返回 `operationId`，需用 `get_plugin_operation` 轮询至终态。

| 工具 | 描述 | 参数 |
| --- | --- | --- |
| `plugin_list` / `plugin_describe` | 已安装插件列表与完整 manifest。 | `query`、`cursor`、`limit` / `pluginName`、`isDev` |
| `list_plugin_repositories` / `list_available_plugins` | 配置/运行时仓库与可安装目录。 | `query`、`repositoryUrl`、`cursor`、`limit` |
| `add_plugin_repository` / `remove_plugin_repository` / `set_plugin_repository_enabled` / `refresh_plugin_repositories` | 管理第三方仓库与刷新。 | `url`、`enabled` |
| `install_plugin` / `uninstall_plugin` / `disable_repository_plugin` | 安装、卸载或禁用/卸载仓库插件（保留文件与配置）。 | `internalName`、`repositoryUrl`、`expectedVersion`、`testing` |
| `get_plugin_operation` | 查询运行中或终态操作。 | `operationId` |
