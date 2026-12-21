# 背包装备转入兵装库 / Carried equipment to armoury

## 简体中文

先调用 `get_armoury_inventory`，查看各分类实时 `capacity`、`used`、`free` 和 `carriedEquipment`。`unavailable` 中的容器视为未知，不当作空仓。目标分类取客户端 `EquipSlotCategory` 的正标记（双手武器副手的负标记不作存放位置）。

调用 `move_inventory_item_to_armoury` 传入物理 `container`、`slot` 和包含 HQ 编码的 `expectedItemId`。`dryRun` 默认 `true`（仅检查来源、容量与预期分类）。显式传 `false` 后，工具通过原生库存上下文打开右键菜单，核对目标物品、当前语言的“放入兵装库”文字及唯一注册列表事件，再调用游戏菜单处理程序（需要时自动打开背包；已有右键菜单则拒绝）。要求数量 1、角色空闲、实时容器已加载、目标有空位且开启变更权限。背包 UI 显示顺序不是物理槽位；目标空位由游戏选择并返回读回结果。

请求串行执行，在打开菜单和发送列表事件前重新核对物品与空位，最多等待 3000 ms。仅当来源为空且恰好一个原先为空的目标槽位在 ID/HQ、数量、耐久、精炼、制作者、幻化、魔晶石及双染色上完全一致并维持至少 250 ms 时返回 `confirmed=true`（`confirmationScope=nativeMenuAndClientInventory`）。超时不自动重试；`unconfirmedMove` 记录待确认请求并阻塞后续提交，直至读回确认或角色切换。主机重载清空会话状态，重连后需重新读取库存。

仅支持四个随身背包到兵装库分类的单向转移；不交换、不丢弃、不装备。满格、未加载、物品变化或非装备均拒绝。实现走原生右键菜单流程，不直接调用 `MoveItemSlot`。后续角色界面核验可使用 `open_addon` / `close_addon` 的 `character` 入口。

## English

Call `get_armoury_inventory` first to inspect live category `capacity`, `used`, `free`, and `carriedEquipment`. Containers in `unavailable` are unknown rather than empty. Destinations follow positive flags in `EquipSlotCategory` (negative offhand flags on two-handed weapons are excluded).

Call `move_inventory_item_to_armoury` with physical `container`, `slot`, and HQ-encoded `expectedItemId`. `dryRun` defaults to `true` (validates source, capacity, and category only). Explicit `false` opens the native inventory context menu, verifies the target item, exact localized Store in Armoury Chest label, and unique registered list event, then invokes the game's menu handler (opening inventory if needed; refusing an existing context menu). Requires quantity 1, idle character, loaded live containers, an empty target slot, and mutation permission. Displayed bag order is not physical slot order; the game chooses the destination slot and the tool returns the observed slot.

Requests are serialized, revalidate item and free space before opening the menu and before sending the list event, and wait up to 3000 ms. `confirmed=true` (`confirmationScope=nativeMenuAndClientInventory`) requires an empty source and exactly one previously empty destination matching ID/HQ, quantity, condition, spiritbond, crafter, glamour, materia, and both dyes for at least 250 ms. Timeouts never auto-retry; `unconfirmedMove` blocks subsequent submissions until readback confirms it or the character changes. Host reload clears session state, so re-read inventory after reconnecting.

Only one-way moves from the four carried bags to armoury categories are supported (no swaps, discards, or equips). Full/unloaded storage, changed item identity, and non-equipment are refused. The tool uses the native context-menu workflow rather than calling `MoveItemSlot` directly. Use `open_addon` / `close_addon` with `character` for subsequent character-screen checks.
