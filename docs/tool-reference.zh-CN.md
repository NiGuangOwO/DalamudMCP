# 工具参考

[English](tool-reference.md) | 简体中文 · [返回 README](../README.zh-CN.md)

本页按功能整理主要工具及参数摘要。实际可用目录与参数约束以运行服务的 `tools/list` 为准，跟随 `nextCursor` 读取全部分页；变更工具仅在启用 `AllowMutatingTools` 后开放。

## 开发与运行时探索

| 能力 | 工具 | 说明 |
| --- | --- | --- |
| 开发构建就绪 | `get_dev_plugin_state`、`wait_for_dev_plugin`、`load_dev_plugin` | 只读检查与等待实际运行 MVID；注册或加载属于变更操作。见[开发加载器](addon-probes-and-dev-loader.md)。 |
| 插件功能发现 | `list_plugin_commands`、`open_plugin_ui` | 读取当前命令帮助，打开插件公开的界面入口并核对结果。见[运行时发现](runtime-plugin-discovery.md)。 |
| 物品持有量与日志 | `search_item_holdings`、`get_dalamud_log` | 跨已观测容器查询物品，按来源与级别读取日志。见[持有量](item-holdings.md)、[运行日志](dalamud-logs.md)。 |
| Agent 指引 | `get_agent_guidance` | 读取当前构建内置的 Skill 与同步材料。见[技能同步](agent-guidance.md)。 |
| 服务与结构体发现 | `service_list`、`object_access`、`ffcs_index`、`ffcs_call` | 发现已构造服务、托管成员和 SDK 原生包装；`object_access` 整体受变更门控。 |
| 内存与观察 | `mem_read`、`mem_write`、`mem_scan`、`observe`、`evidence` | 有界读写、扫描与有限时长观察；完成后清理观察点及引用。 |
| 截图与输入 | `capture`、`capture_game_screenshot`、`input` | 进程外游戏窗口截图、缓存裁剪与 Dear ImGui 结构化输入；原生文字优先使用 `read_addon_text`。 |
| 数据与运行状态 | `data`、`control`、`trace` | 数据表入口、线程与状态查询，以及最近操作摘要。 |

通用运行时工具的参数、权限、容量与验证范围见[独立运行时工具](runtime-explorer.md)。

## 专用工具

`convert_map_coordinates`、`get_map_flags`、`find_nearest_aetheryte` 提供只读坐标转换、旗标及区域内水晶距离查询。`get_character_tethers` 读取当前连线并保留完整 64 位对象 ID。`get_item_stat_breakdown` 区分未镶嵌模板与实际槽位，细分基础、HQ、魔晶石、上限和溢出。未知高度不能作为移动目的地，平面距离不是路径，物品属性不是角色面板。参数与边界见[地图、连线与装备只读查询](read-only-state.md)。

`read_addon_model` 读取制作、采集、普通金币商店、雇员列表与修理界面的结构化状态。`list_addon_actions` 发现首批两个明确适配的动作；`invoke_addon_action` 需要 15 秒内的单次使用快照和确切窗口 ID，默认只预检。字段、校验、来源与限制见[界面模型与语义动作](addon-models.md)。

`SelectString` 菜单选择使用从零开始的原生选项编号，不使用 `AtkValue` 字段索引。
预览结果和验证范围见[菜单选择说明](menu-selection.md)。

原生复选框状态应通过 `set_addon_checkbox` 设置；预检、幂等行为和验证范围见[复选框操作说明](checkboxes.md)。
原生文本框使用 `set_addon_text_input`，支持中文、预检、旧文本及窗口 ID 校验，并返回实际保留的文本；搜索按钮需另行操作。`imgui_text` 面向 Dear ImGui。详见[原生文本输入及实测记录](native-text-input.md)。
随身物品格的右键菜单使用 `open_addon_context_menu`，并通过只读 `get_inventory_context` 核对真实物品；不能从显示格子编号推测底层物品槽位。详见[背包物品菜单说明](inventory-context-menu.md)。
数字控件使用 `set_addon_numeric_input`，读取动态上下限、校验旧值并返回实际数值，不自动确认数量弹窗。详见[原生数字输入说明](native-numeric-input.md)。
操作原生游戏 UI 必须使用已确认的游戏回调、注册的原生事件或受支持的 UI 接口。详见[原生 UI 操作及迁移](native-key-input.md)。
地图使用只读 `get_map_state` 区分当前/选中地图并分页读取静态图标；原生图标坐标不能直接用于移动。详见[地图状态说明](map-state.md)。
原生下拉框通过 `get_addon_dropdown`、`set_addon_dropdown_open` 和 `select_addon_dropdown_item` 读取、展开和明确选择；需等待展开完成并核对实际业务结果。详见[原生下拉框说明](native-dropdown.md)。
List/TreeList 行通过 `get_addon_list_row` 和 `activate_addon_list_row` 读取真实下标并校验文字后激活；需等待业务结果，避免重复操作。详见[原生列表行说明](native-list-rows.md)。
Image 节点快照提供受保护的图集分片、UV 和资源类型信息，用于区分只含图案的界面。详见[原生图片分片说明](native-image-parts.md)。
原生点击自动推导参数时保留确切注册的 0，并拒绝冲突参数。详见[点击参数说明](native-click-parameters.md)。

### 客户端与会话

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_client_state` | 返回登录状态、区域/领地 ID 与名称、地图、分线、语言、PvP/GPose 标志、空闲与阻塞状态、本地玩家加载状态、框架更新时间、进程 ID 和指针宽度。建议在其他游戏状态查询前调用。 | 无 |
| `get_local_player` | 返回本地角色的身份、世界、职业、等级、HP/MP、位置和状态，以及 `PlayerState` 中的 content ID、种族、部族、性别、有效等级、等级同步和大国防联军信息。登出时返回 `loggedIn=false`；角色加载中返回 `loggedIn=true` 且 `playerLoaded=false`。 | 无 |
| `get_position` | 轻量读取世界坐标、朝向、区域、地图及战斗/骑乘/切区标志；可查询与目标对象的距离。 | `towardGameObjectId`（可选） |
| `get_player_attributes` | 返回 `IPlayerState.GetAttribute` 提供的面板属性，以及单独列出的基础力量、灵巧、耐力、智力、精神和信仰；仅返回非零属性。 | 无 |
| `get_job_levels` | 每个职业的等级、经验与解锁标志，并标记当前职业。省略未解锁且无等级记录的职业。 | 无 |
| `get_conditions` | 当前值为 true 的各项 `ConditionFlag`，以及 `inCombat`、`mounted`、`crafting`、`gathering`、`betweenAreas`、`watchingCutscene`、`occupiedInEvent` 与 `boundByDuty` 的布尔字段。 | 无 |
| `get_currency` | 金币、部队金币、军票、同盟军票、狼印战章、金碟币、雇员金币、周限神典石，以及命名货币容器道具（神典石、工票、聚类材料）。 | 无 |
| `get_titles_and_achievements` | 按 `titleId` 或 `achievementId` 查询称号或成就详情；未指定时返回数据表数量、列表加载状态及提示。 | `titleId`、`achievementId` |
| `get_unlock_state` | 查询指定类别和 ID 对应内容的解锁状态。 | `type`（必需，23 个值：`mount`、`minion`、`emote`、`orchestrion`、`tripleTriadCard`、`recipe`、`instanceContent`、`action`、`generalAction`、`craftAction`、`trait`、`buddyAction`、`buddyEquip`、`glasses`、`ornament`、`title`、`howTo`、`quest`、`leve`、`achievement`、`aetherCurrent`、`classJob`、`unlockLink`）、`id`（必需） |
| `get_aetherytes` | 可传送的以太之光及其金币费用、领地与收藏状态。 | `max`（默认 200） |

### 游戏对象

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_game_objects` | 查询当前对象表中的对象，未登录时也可用。距离字段和 `maxDistance` 需要本地玩家。 | `objectKind`、`nameContains`、`maxDistance`、`detailed`（默认 true）、`max`（默认 200） |
| `find_game_object` | 按 ID 或精确名称查询已加载的对象，未登录时也可用。同时返回同名候选项。 | `entityId`、`gameObjectId`、`name` |
| `get_party` | 本地小队或当前跨服分组，返回来源、完整性与组/槽位编号；缺少本地对象的远端成员战斗字段保持未知。不推测同服联军的其他分组或回放队伍。 | `scope`：`auto`（默认）、`local`、`crossRealm` |
| `get_targets` | 当前、焦点、软、鼠标悬停、鼠标悬停名牌、上一个与 GPose 目标。 | 无 |
| `get_fates` | 活跃 FATE 及其等级范围、进度、剩余时间与位置。 | `fateId` |
| `get_nearby_enemies` | 半径内的战斗 NPC，按距离排序，只返回存活的。 | `radius`（默认 30）、`max`（默认 50） |
| `get_object_table_info` | 原始对象表地址与每个数组的条目数。 | 无 |

### 物品栏与伙伴

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_inventory` | 角色随身携带的四个主背包，每个槽位含物品 ID、名称、数量与槽位索引。所有容器合计上限 200 条。 | 无 |
| `get_armoury_inventory` | 读取实时兵装库容量、物品及背包装备的目标分类；不可用容器保持未知。见[兵装库转移](armoury-transfers.md)。 | 无 |
| `move_inventory_item_to_armoury` | 通过已验证的原生库存右键菜单转移一件装备，检查物品身份并读回实际空位和稳定库存；需要变更权限。 | `container`、`slot`、包含 HQ 编码的 `expectedItemId`；`dryRun` 默认 true |
| `search_item_holdings` | 查询背包、水晶、装备、兵装库、普通/付费陆行鸟鞍囊及已访问雇员的物品持有量；区分 HQ/NQ、位置与实时/缓存/不可用覆盖，未访问仓库保持未知。见[物品持有量](item-holdings.md)。 | `itemId` 或 `name` 二选一；`contains`、`isHq`、`scopes`、`includeCached`、`offset`、`maxResults` |
| `get_equipment` | 当前穿戴的装备，按槽位：物品 ID、名称、数量、耐久度（%）与精炼度/收藏品度。 | 无 |
| `get_buddy_list` | 伙伴列表：陆行鸟与宠物/信任伙伴，含实体 ID、数据 ID、HP/MP，以及存在时解析出的游戏对象。 | 无 |
| `get_duty_state` | 当前是否处于副本中，绑定了内容查找器条件时附带其（名称、id）。 | 无 |

角色未登录或尚未加载时，相关工具返回不可用状态及原因，例如 `{"available": false, "reason": "not logged in"}`。

### 配装与技能

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_gearsets` | 已保存配装的编号、槽位、名称、职业、品级、投影模板关联、当前选中状态与缺失装备标志。 | 无 |
| `get_cooldowns` | 当前职业、继承基础职业及职能技能的冷却和充能；区分可用、下一层恢复与全部回满时间，排除仅受 GCD 影响的技能。见[冷却与配装状态](ability-gearset-state.md)。 | 无 |

### 游戏数据（Excel）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `search_game_data` | 搜索指定数据表的文本列。可通过 `get_game_data_sheet_info` 查询可搜索字段。 | `sheet`（必需）、`query`（必需）、`exact`（默认 false）、`max`（默认 25，上限 200） |
| `get_game_data_row` | 按行 ID 读取数据，每行最多返回 120 个可读字段。省略空值、`ExcelPage` 和 `RowOffset`；行引用以 `{"rowId": n}` 表示。 | `sheet`（必需）、`rowId`（必需） |
| `list_game_data_sheets` | 列出数据表名称，支持名称筛选和结果数量限制。 | `filter`、`max`（默认 200，上限 2000） |
| `get_game_data_sheet_info` | 表名、完整行类型、客户端是否已加载该表、行数、带索引/类型/偏移的列数、可搜索的文本列，以及属性数。 | `sheet`（必需） |
| `get_item` | 物品名称、单数形、描述、物品等级、装备等级、稀有度、物品动作、UI/搜索分类、职业分类、堆叠上限、HQ 标志、不可交易标志、中/低档商店价、收藏品标志。 | `itemId`、`name`（精确匹配，除非 `contains`）、`contains`（默认 false） |
| `get_action` | 技能名称、描述、职业缩写、职业技能等级、咏唱/复唱时间（单位 100ms）、射程、效果范围、主/副消耗类型与数值、类别、目标区域、PvP 与玩家技能标志。描述在独立的 `ActionTransient` 表上，可能缺失。 | `actionId`、`name`（精确） |
| `get_status` | 状态名称、描述、图标、最大层数、部队增益标志、类别、驱散/注视/永久标志、小队列表优先级与移动/技能锁。 | `statusId`、`name` |
| `get_territory` | 区域名、地名、zone 与 region 名称、地图、内容查找器条件、以太之光、资料片、PvP 区域标志与坐骑/隐身许可。 | `territoryId`、`name`（不区分大小写的子串） |
| `get_class_job` | 返回职业定义，包括名称、缩写、英文名、类别、初始等级、排队标志、灵魂水晶和解锁任务。省略 ID 时列出全部职业。 | `classJobId` |

### 原始内存

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `read_memory` | 按绝对地址读取，十六进制+ASCII 转储或标量。先对 OS 区域映射校验。十六进制转储上限 4096 字节。 | `address`（必需，十六进制字符串）、`format`（默认 `hexdump`）、`length`（hexdump 默认 256 / string 1024 / 其余为格式大小） |
| `query_memory_region` | 地址的 OS 报告状态：已提交、可读、可写、可执行、保护属性、所属区域。带 `length` 时最多遍历 64 个区域，跨页边界的缓冲区也能完整描述。 | `address`（必需）、`length` |
| `read_pointer_chain` | 从静态基址依次解引用并应用偏移，可选解码最终值；返回中间地址以定位失败步骤。 | `address`（必需）、`offsets`（必需，最多 16 级）、`valueFormat` |
| `get_module_info` | 游戏模块名称、基址与大小、Dalamud 搜索基址、扫描器是否在副本上运行、`.text` / `.data` / `.rdata` 节基址与大小，以及节偏移（据此判断本构建报告的是绝对还是相对地址）。 | 无 |
| `scan_signature` | 按指定节扫描含 `??` 通配符的字节模式，返回地址及偏移信息；结果数量受上限约束。 | `signature`（必需）、`section`（默认 `text`，另有 `data`、`rdata`、`module`）、`maxResults`（默认 1；0 表示上限 4096；可通过 `truncated` 判断截断） |
| `read_object_memory` | 读取游戏对象地址与指定偏移处的数据。支持按 `entityId`、`objectIndex`、`localPlayer` 解析对象，或直接指定绝对地址；允许负偏移。 | `entityId`、`objectIndex`、`localPlayer`、`address`、`offset`、`length`（默认 64）、`format` |

### 直接结构体（FFXIVClientStructs）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_job_gauge` | 直接读取 `JobGaugeManager` 的职业量表，返回 `classJobId`、专属量表字段、命名位段和原始字节。无专属量表的职业返回 `hasDedicatedGauge=false`。 | 无 |
| `get_active_statuses` | 读取 BattleChara 的 60 槽 `StatusManager`，保留原生槽位索引并过滤空条目。返回原生头部数据及有效状态的 ID、参数、剩余时间、来源和数据表信息。目标解析方式与 `read_object_memory` 相同。 | `address`、`entityId`、`objectIndex`、`localPlayer`、`max`（默认 60） |

FFXIVClientStructs 静态地址解析器尚未初始化时，相关工具返回不可用状态及原因。

`read_memory` 与 `read_object_memory` 支持以下 `format`：`hexdump`、`bytes`、`u8`、`u16`、`u32`、`u64`、
`i8`、`i16`、`i32`、`i64`、`f32`、`f64`、`bool`、`string`、`utf16`、`pointer`。

地址使用十六进制字符串表示，例如 `"0x7FF6A1B2C3D4"`，以避免 JSON 数字在超过 2^53 后丢失整数精度。
解析器也支持尾随 `h`、下划线和十进制表示；建议使用带引号的 `0x` 格式。

### UI（含可变更操作）

静态分析所需的原始派发地址可通过 `get_addon_native_dispatch` 查询，详见[原生派发说明](native-dispatch.md)。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `open_addon` | 请求打开允许列表中的窗口；背包使用专门的 UI 模块接口并读回实际状态，其他 agent 仍只确认调用。见[背包窗口说明](inventory-ui.md)。 | `addon`（必填，允许列表枚举） |
| `close_addon` | 关闭允许列表中的窗口；背包使用专用关闭接口并确认立即状态，重复关闭不再调用原生操作。 | `addon`（必填，枚举） |
| `get_addon_state` | 返回 `active`、`inactive`、`unknown`；背包使用实际窗口开关状态，其他条目仍为 agent 活动状态。只读。 | 无 |
| `set_addon_text_input` | 通过 SDK 替换原生 TextInput 内容，遵守控件限制并返回实际文本；不会提交表单。 | `addon`、`nodeId`、`text`（必需）；`componentPath`、`dryRun`、`expectedText`、`expectedAddonId` |
| `list_addon_elements` | 在任意已加载 addon 中先筛选再限制结果数量。普通定位使用 `detail=compact`；完整模式保留几何信息。返回可精确定位的 `componentPath`。见 [addon 查询](addon-queries.md)。 | `addon` 或 `addonId`、`label`、`containsMatch`、`componentType`、`visibleOnly`、`enabledOnly`、`clickableOnly`、`detail`、`allNodes`、`maxDepth`（12）、`maxNodes`（100） |
| `click_addon_element` | 通过 `ReceiveEvent` 派发 Atk UI 事件。支持 `click`、`doubleClick`、`buttonClick`、`buttonPress`、`buttonRelease` 和 `registered`；实际效果取决于目标节点及其监听器。 | `addon` 或 `addonId`、`nodeId` 或 `index`、`event`、`param`（高级覆盖） |
| `read_addon_text` | 读取原生界面文字的首选只读工具。合并可见 Text/Button/List 标签与字符串型 `AtkValue`，保留 `nodeId`/`componentPath`，支持字面筛选并明确报告截断。使用此工具读取原生界面文字。见 [addon 文本读取](addon-text.md)。 | `addon` 或 `addonId`、`contains`、`visibleOnly`（默认 true）、`includeNodeText`、`includeAtkValues`、`maxNodeTexts`（100）、`maxValueTexts`（100）、`maxTextLength`（512）、`maxDepth`（12） |
| `select_addon_menu_item` | 在 `SelectString` 和 `SelectIconString` 中按标签或从零开始的菜单序号派发原生列表事件。其他布局需要自己的适配。详见[菜单选择](menu-selection.md)。 | 精确 `addon` 或 `addonId`、`label` 或 `index`、`containsMatch`、`dryRun` |
| `fire_addon_callback` | 向精确匹配、可见且已就绪的 addon 派发已确认的 `AtkValue` 回调。`dryRun` 只校验目标与参数格式，不证明参数语义。 | 精确 `addon`、`addonId`（同时提供时须一致）、`values`、`types`、`strings`、`close`、`dryRun` |
| `probe_receive_event_enable` | 安装已加载 addon 的 `ReceiveEvent` 虚函数表探针，记录转发前的界面事件。配合 `probe_receive_event_dump` 比较用户输入与合成事件。 | `addon` 或 `addonId` |
| `probe_receive_event_enable_listener` | 对指定节点的首个已注册监听器安装事件探针，用于分析组件级输入。 | `addon` 或 `addonId`、`nodeId`（必填） |
| `probe_receive_event_disable` | 移除事件探针并恢复虚函数表入口。 | 无 |
| `probe_receive_event_dump` | 返回捕获到的每个 `ReceiveEvent` 调用：事件类型、param，以及按 FCS 偏移解码的原始事件/事件数据缓冲区。只读。 | 无 |
| `probe_callback_enable` | 对 `AtkUnitBase.FireCallback` 安装全局探针，记录 addon 回调及解码后的 `AtkValue[]` 参数，用于分析操作对应的回调载荷。可变更。 | 无 |
| `probe_callback_disable` | 卸载 FireCallback 探针。可变更。 | 无 |
| `probe_callback_dump` | 返回捕获到的每个回调：addon 名称、参数个数、每个按类型解码的 `AtkValue`（Int/UInt/Bool/Float/String/...）、close/更新可见性标志以及返回值。只读。 | 无 |

本组包含只读查询和可变更操作。窗口打开、关闭、事件派发、菜单选择及探针启停受可变更权限控制；
状态、节点、文本和探针记录查询为只读操作。

`get_addon_state` 除背包外返回 `AgentInterface.IsAgentActive`，其值不一定与窗口可见性一致；背包使用实际 UI 状态。
事件派发结果取决于控件注册的监听器，部分控件需要跨帧按下与释放。
原生节点和回调操作的验证范围见[开发工具说明](addon-probes-and-dev-loader.md)及[审计记录](tool-audit-2026-10-17.md)。

### Dear ImGui 输入注入（含可变更操作）

该组工具通过 Dear ImGui 输入队列提交鼠标、按键和字符事件，适用于进程内的 Dalamud 和插件窗口。
参数基于坐标、控件 ID 和 Dear ImGui 键名，无需引用目标插件程序集。
可先通过 `imgui_windows` 获取窗口位置，再通过 `imgui_hover_grid` 查询控件命中信息。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `imgui_state` | 返回 Dear ImGui 帧计数、显示尺寸、鼠标位置、按键状态、输入捕获标志及 hovered/active/nav 窗口和控件 ID，可用于核对输入前后的状态。只读。 | 无 |
| `imgui_windows` | 进程中每个 Dear ImGui 窗口的名称、ID、位置、尺寸与 active / hidden / collapsed / focused 标志，坐标系与鼠标类工具接受的一致。用 `contains` 按名称片段过滤。只读。 | `contains`、`onlyActive`、`onlyVisible`、`max`（默认 200） |
| `imgui_mouse_move` | 设置注入指针位置，等待指定帧数后返回悬停状态。 | `x`、`y`（必填）、`settleFrames`（默认 2）、`moveCursor`、`restoreCursor` |
| `imgui_mouse_click` | 在指定坐标注入按下与释放，分别在不同帧执行，避免事件被 ImGui trickle 队列合并。 | `x`、`y`、`button`（0 左/1 右/2 中）、`double`、`settleFrames`（默认 3）、`moveCursor`、`restoreCursor` |
| `imgui_mouse_scroll` | 注入滚轮事件，可先移动到目标控件。增量以 ImGui 刻度计。 | `x`、`y`、`deltaY`（默认 -3）、`deltaX`、`settleFrames` |
| `imgui_key_press` | 一次完整按键，可在整个组合键期间按住 Ctrl / Shift / Alt，键名用 Dear ImGui 的命名（`Enter`、`Escape`、`A`、`F1`、`LeftArrow`、`LeftCtrl` …）。 | `key`（必填）、`ctrl`、`shift`、`alt` |
| `imgui_key` | 在有界期限内持有按下状态，或释放 agent 自己持有的键；用户操作及到期会释放所有权。 | `key`、`down`（必填）、`holdMs`（50–2000，默认 1000）、`expectedWindow`、`expectedId` |
| `imgui_text` | 通过字符输入通道向获得键盘焦点的 ImGui 输入框提交文本，支持中日韩字符。调用前需确认目标输入框已获得焦点。 | `text`（必填）、`charsPerFrame`（1-16，默认 16） |
| `imgui_hover_grid` | 按 `cols x rows` 网格扫描指定矩形，在各采样位置返回窗口命中状态和悬停控件 ID。`rows=1` 表示水平扫描。 | `x0`、`y0`、`x1`、`y1`（必填）、`cols`（默认 8）、`rows`（默认 8）、`settleFrames` |
| `imgui_cancel_input` | 取消排队/活动输入并释放自有按键；检查 `cleanupConfirmed`。 | 无 |
| `imgui_wait` | 等待指定绘制帧数，供弹窗或布局状态更新。只读。 | `frames`（1-600，默认 30） |

`imgui_state`、`imgui_windows` 和 `imgui_wait` 为只读工具；其他八个工具受可变更权限控制。

输入通过 SDK 帧回调和虚拟指针执行，不移动或拉回系统鼠标。真人输入会中止任务。
使用 `expectedWindow` / `expectedId` 校验目标，核对完成/取消结果，并验证插件实际状态。
单独按下的键有 `holdMs` 超时；`moveCursor=true` 被拒绝，`restoreCursor` 不再产生操作。
详见 [ImGui 输入、取消与边界](imgui-input.md)。

### 角色控制（可变更）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `execute_action` | 通过 `ActionManager.UseAction` 施放技能，支持技能 ID 或 Action 表中的精确名称。未指定目标时使用当前硬目标，仅在没有目标时回退到自身 ID（`0xE0000000`）；`dryRun` 仅查询可用性。可通过职业和区域条件限制执行。 | `actionId`、`actionName`、`targetObjectId`（默认自身）、`dryRun`、`requiredClassJobId`、`requiredTerritoryId` |
| `equip_gearset` | 按严格整数编号或唯一名称切换或重新应用配装，支持不连续编号；核对配装、职业及实际装备 ID/HQ，返回 `equipmentMatches`。见[确认范围](ability-gearset-state.md)。 | `gearsetId`、`name` |
| `use_duty_action` | 触发两个职责动作之一（副本额外授予的按钮），以槽位 1 或 2 寻址。副本未授予时拒绝。 | `slot`（必需：1 或 2） |
| `use_general_action` | 按 ID 触发通用指令（疾跑、跳跃、自动移动、下坐骑、接受复活等）。 | `actionId`（必需） |
| `set_target` | 按对象 ID 设置硬目标，或按名称（先精确匹配，再包含匹配）。 | `targetObjectId`、`targetName` |
| `set_focus_target` | 按对象 ID 或名称设置焦点目标；未指定选择器时清除。 | `targetObjectId`、`targetName` |
| `interact_with_target` | 通过 `TargetSystem` 与当前硬目标交互（对话、开箱、操作物件）。 | 无 |
| `dismount` | 下坐骑（通用指令）；未骑乘时返回提示而非触发。 | 无 |
| `cancel_cast` | 通过快捷栏模块取消当前咏唱。 | 无 |
| `accept_raise` | 接受复活。 | 无 |
| `toggle_sprint` | 切换疾跑。 | 无 |
| `jump` | 跳跃。 | 无 |
| `toggle_autorun` | 切换自动奔跑。 | 无 |
| `face_target` | 面向当前目标。 | 无 |

上述角色控制工具均为可变更工具，在 `AllowMutatingTools` 启用前隐藏。未登录时，相关工具返回
`{"available": false, "reason": "not logged in"}`。

### 移动（可变更）

自动移动通过 [Navex](https://github.com/AtmoOmen/Navex) 或 [vnavmesh](https://github.com/awgil/ffxiv_navmesh) 的 IPC 接口调用导航网格（两者同时加载且就绪时优先使用 Navex）。
相关插件均未安装或未加载时返回错误。调用前可通过 `get_game_objects` 确定目标 ID 或名称。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `move_to_entity` | 将目标对象位置投影至导航网格并开始自动移动。 | `gameObjectId`（必需，十进制或 `0x` 十六进制）、`allowFlight` |
| `move_to_nearby_targetable_object` | 找到名称包含给定文本的最近可选中对象并开始向其自动移动。除非设置 `includePlayers`，玩家角色会被跳过。 | `name`（必需）、`maxDistance`（默认 30）、`includePlayers`、`allowFlight` |
| `move_to_position` | 将世界坐标投影至导航网格再开始自动移动；返回实际目标位置、是否发生投影偏移、寻路提供方（`navex` 或 `vnavmesh`）及寻路是否启动。 | `x`、`y`、`z`（必需，yalms）、`allowFlight` |
| `move_and_wait` | 使用有期限的 Navex 或 vnavmesh 路径，野外较远时优先上坐骑飞行，按实际距离确认到达，只清理本次路径。精确 NPC 目标默认要求落地并下坐骑。 | `expectedTerritoryId`、`position` 或 `gameObjectId`＋`expectedBaseId`、`mode`、`arrivalRadius`、`dismountOnArrival`、`timeoutMs`、`dryRun` |
| `stop_movement` | 发现并调用可用的 Navex 或 vnavmesh 停止入口；入口不存在时返回检查过的名称并提示移动可能继续，不宣称已经停止。 | 无 |

### 出行（可变更）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `teleport_to_aetheryte` | 通过 `Telepo` 按 ID 或名称传送至已解锁的以太之光，消耗与游戏传送菜单相同的金币。名称匹配忽略大小写、标点及前置冠词；存在多个候选项时可用 `territoryId` 限定。 | `aetheryteId`、`name`、`territoryId`、`subIndex` |

### 聊天与插件管理（可变更）

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `send_chat` | 通过游戏自身的聊天框入口处理器发送一行聊天。频道：`say`、`yell`、`shout`、`party`、`alliance`、`fc`、`tell`（需要 `target`）、`echo`。消息在到达游戏前强制 UTF-8 编码并有 500 字节上限。 | `message`（必需）、`channel`（默认 `say`）、`target` |
| `manage_plugin` | 通过聊天命令加载、卸载、重载或查询第三方插件。`reload` 会先停用再延迟重新加载。插件名只允许字母、数字与 `._-`；DLL 路径必须绝对、存在且以 `.dll` 结尾。拒绝管理本插件自身。 | `action`（必需：`load`/`unload`/`reload`/`all`）、`pluginName`、`filePath` |
| `slash_command` | 执行游戏或插件斜杠命令，优先交由 Dalamud 命令管理器处理，未处理时提交至聊天框。普通聊天消息应使用 `send_chat`。 | `command`（必需，须以 `/` 开头，最多 500 UTF-8 字节） |

### 插件桥接（IPC）

该组工具通过 Dalamud 标准 IPC 访问已声明端点，并接收其他插件推送的数据。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `query_push_data` | 读取其他插件推送到本插件 `PushData` 通道的条目（2000 条环形缓冲区），按从新到旧顺序，可按 key 过滤。 | `key`、`count`（默认 50） |
| `register_ipc_endpoint` | 声明另一个插件暴露了可调用端点，持久化到配置中、跨重启保留。 | `pluginName`、`methodName`、`signature`（必需：`Func<bool>`、`Func<string>`、`Func<int, string>`、`Action<bool>`、`Func<bool, string>`、`Func<string, bool>`、`Func<string, bool?>`、`Func<string, string>`）、`description` |
| `call_plugin_ipc` | 调用已注册端点，受可变更权限控制。`Func<bool>` 和 `Func<string>` 不接收参数；单参数签名要求与声明类型一致的整数、布尔值或有界字符串 `value`，不执行类型强制转换。未注册端点会被拒绝。 | `pluginName`、`methodName`、`value` |
| `list_ipc_endpoints` | 已注册的端点，可按插件过滤。 | `pluginName` |
| `plugin_data_subscribe` | 按 key 保留其他插件通过推送通道发来的载荷，写入专用队列供 `plugin_data_poll` 增量排空。无订阅期间到达的载荷只能通过 `query_push_data` 看到，并在环形缓冲区覆盖后丢弃。 | `key`（必需）、`capacity`（16-10000，默认 1000） |
| `plugin_data_poll` | 排空某个已订阅 key 保留的载荷，按从旧到新顺序。被排空的条目会移除，因此每个载荷仅投递一次；其余留待下次轮询。队列为空时报告 `no_data`。 | `key`（必需）、`maxItems`（1-10000，默认 200） |
| `plugin_data_unsubscribe` | 停止为某个 key 保留载荷，并丢弃该 key 仍在队列中的内容。 | `key`（必需） |

`register_ipc_endpoint` 和 `call_plugin_ipc` 为可变更工具。
推送数据读取、订阅管理和端点列表查询按只读工具开放；该分类不表示本地队列或配置完全不变。

### 战斗与网络记录

用 `get_combat_snapshot` 或 `sample_combat_frames` 同帧核对动作队列、复唱、量谱和目标。用 `analyze_combat_recording` 整理已经保留的动作效果及状态观测，不改录制设置。过滤条件、时钟字段及覆盖范围见[战斗诊断](combat-diagnostics.md)。

`execute_action` 可以用 `readyWaitMs` 等待原生就绪，必须提供精确目标、职业和区域，可选校验有效等级、同步标志、目标基础 ID 和未进战状态。`submitted` 表示只提交过一次，仍需单独验证进战或事件。怎样组合到场、开怪和结算见[游戏工作流](../.agents/skills/dalamud-development/references/gameplay-workflows.md)。

允许变更工具时，默认在后台按进出战斗记录服务端技能效果，不依赖 MCP 客户端或监听器。新配置默认记录 `all` 附近单位，已保存的有效范围会保留。每场结束自动压缩保存，最多保留 7 天、1000 场、总计 100 MiB。五个 `combat_recording_*` 工具可查询/配置，并在重载后读取归档。详见[战斗记录](combat-recording.md)的使用方式、容量和覆盖范围。

八个 `network_capture_*` 工具提供实验性的区域 IPC 捕获、按数字 opcode/方向筛选、十六进制和 ASCII 分页、声明式字段解析与包差异比较。捕获默认 10 秒，需要登录并开启变更权限。原生桥目前仅接受已检查的国服游戏二进制和 SDK 构建，其他版本会拒绝启用。数据仅保留在内存，开始新场或卸载后失效；发送观测不代表服务器收到了消息，未知字段含义仍需验证。详见[网络包诊断](network-packets.md)的容量、包头布局与验证范围。

`network_packet_schema` 和 `network_capture_parse` 提供内置 elpis 结构查询及按捕获 opcode 名称/别名/方向自动解析。来源、容量和版本未验证状态见[包体结构](packet-schemas.md)。
默认每次插件加载在后台检查一次包结构来源和固定 opcode JSON；包结构只报告变化，opcode 在开启变更权限时校验后更新。仍可手动调用 `network_packet_schema_check_updates`；启动结果见 `network_capture_status.startupUpdates`。



`network_opcode_lookup` 和 `network_opcode_refresh` 使用指定的 [FFXIVOpcodes 数据源](https://cdn.jsdelivr.net/gh/karashiiro/FFXIVOpcodes@latest/opcodes.min.json)，按地区、方向映射名称并提供版本、哈希来源。每场捕获固定一份映射；内置快照及最后可用缓存支持离线使用，显式刷新在游戏线程外执行并受时间、容量和变更权限限制。名称不代表客户端版本兼容或字段语义已确认。数据的 [MIT 声明](../src/DalamudMCP/Network/Data/FFXIVOpcodes.LICENSE)已嵌入插件。

### 事件采集器

事件采集器随框架更新记录状态变化，使用容量为 2000 的环形缓冲区。
支持 `hp_change`、`mp_change`、`gp_change`、`player_move`、`job_change`、`target_change`、
`focus_target_change`、`target_hp_change`、`combat_damage`、`combat_start`、`combat_end`、`map_change`、
`mount_change`、`duty_update`、`fate_update`、`nearby_enemy` 和 `nearby_player`。
登录后的首帧仅建立基线，事件按类型节流，默认间隔为 500 ms。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `query_events` | 缓冲的事件，按从新到旧顺序，可按类型与时间窗过滤。 | `types`、`count`（默认 50，上限 500）、`since`、`before`（epoch 毫秒） |
| `configure_event_collection` | 更新采集器记录的内容（玩家属性、目标属性、对象范围、战斗/系统事件、节流），先校验再持久化。省略的字段保持当前值。 | `config`（部分更新） |
| `get_event_config` | 当前采集配置与缓冲区占用。 | 无 |
| `events_wait` | 异步等待匹配事件或超时，按从旧到新顺序返回结果。将上次响应的 `lastId` 作为 `afterId` 以继续读取；`timedOut=true` 表示等待期间未返回匹配事件。 | `afterId`、`types`、`count`（1-500，默认 100）、`timeoutMs`（1-30000，默认 10000） |

四个工具均按只读工具开放；`configure_event_collection` 会修改本地采集配置。

### 聊天日志

客户端收到的聊天记录写入容量为 1000 的环形缓冲区。
每条记录包含频道（`XivChatType`）、发送者、消息、关系类型和时间戳。

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_chat_log` | 返回捕获的聊天行，按从旧到新顺序，可按聊天类型、发送者或消息子串过滤。使用上次响应的 `afterId` 只取更新的行；回复中的 `lastId` 是下一次调用的游标。 | `count`（1-500，默认 100）、`chatType`、`sender`、`contains`、`afterId`、`since`、`before` |

### 任务

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `get_quest_status` | 报告某个任务是已接受还是已完成、处于哪个序列步骤，按 ID 或（部分）名称查找。名称查找会搜索所有已安装的客户端语言，因此在非英文客户端上也能用英文名找到任务。 | `questId`、`query`、`maxResults`（1-20，默认 8） |
| `get_available_quests` | 读取客户端尚未接受的任务标记，返回当前可见任务及其地图位置、等级和目标 ID。 | `nameContains`、`maxResults`（1-20，默认 8） |

### 游戏窗口

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `set_game_window_state` | 显式最小化/恢复本进程游戏窗口，并报告观测结果。受变更工具开关控制，无需角色登录；恢复可能激活游戏。 | `state`（必需：`minimize`/`restore`） |

### 已安装插件

| 工具 | 描述 | 关键参数 |
| --- | --- | --- |
| `plugin_list` | 列出 Dalamud 报告的插件，含加载状态与 manifest 摘要，按游标分页。 | `query`、`cursor`、`limit`（1-100，默认 50） |
| `plugin_describe` | 完整报告一个插件的 manifest：作者、描述、版本、仓库、标签与加载状态。 | `pluginName`（必需） |

| `list_plugin_commands` | 从运行中的命令注册表读取帮助，包括不显示在帮助列表中的命令；不会调用处理器。处理器程序集仅作为归属线索。 | `query`、`cursor`、`limit`（1-100，默认 30） |
| `open_plugin_ui` | 请求精确匹配的已加载插件打开其公开主界面或设置界面；须另行读取界面验证结果。 | `pluginName`（必需）、`ui`（`main`/`config`，默认 `main`） |
| `get_tribal_quest_state` | 使用已安装 SDK 和本地化游戏数据表读取实际部族受理限额、有界友好度记录和日常任务账本。 | 无 |

### 插件仓库与安装

详见[安装器行为与验证](plugin-installer.md)。变更返回操作 ID；应使用 `get_plugin_operation` 查询到终态后再发起下一项变更。

| 工具 | 说明 | 参数 |
| --- | --- | --- |
| `list_plugin_repositories` | 查询仓库配置、运行时状态及主源／预设源保护。 | `cursor`、`limit` |
| `list_available_plugins` | 搜索 Dalamud 可安装目录，确认精确来源和版本。 | `query`、`repositoryUrl`、`cursor`、`limit` |
| `add_plugin_repository` | 添加、保存并刷新一个第三方仓库。 | `url`（必需）、`enabled`（默认 true） |
| `remove_plugin_repository` | 删除一个仓库配置，保留其已安装插件。 | `url`（必需） |
| `set_plugin_repository_enabled` | 启用／禁用一个仓库并刷新。 | `url`、`enabled`（均必需） |
| `refresh_plugin_repositories` | 刷新仓库，不安装或更新插件。 | 无 |
| `install_plugin` | 从精确来源安装指定版本，回读安装和加载状态。 | `internalName`、`repositoryUrl`、`expectedVersion`（均必需）、`testing` |
| `uninstall_plugin` | 卸载实例、标记文件清理并移除安装条目，保留配置。 | `internalName`、`expectedVersion`（均必需） |
| `get_plugin_operation` | 查询进行中／终态操作和结果。 | `operationId`（可选，默认最新） |
