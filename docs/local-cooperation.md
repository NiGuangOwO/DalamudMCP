# 本机客户端协作 · Local client cooperation

## 简体中文

同一个 Windows 用户运行多个游戏客户端时，每个 DalamudMCP 优先监听配置中的 `Port`。如果该端口已被占用，这一次监听会使用系统分配的 loopback 端口，原配置端口保持不变。`/dalamudmcp status` 显示实际地址。Codex 连接任意一个已启动的实例即可调用 `list_local_clients`，自动读取各实例的实际端口、角色、世界、区域、副本实例和坐标。结果有 `nextOffset` 时，将它传为下一页的 `offset`。监听器重启会生成新的 `instanceId`，运行前重新发现。

`move_local_clients_and_wait` 接受 1–8 个参与者。每个元素需要从发现结果取得的 `instanceId`、十进制字符串 `contentId`，以及指定的 `position`（世界坐标 `x/y/z`，包括高度）。还要指定共同的 `expectedWorldId`、`expectedTerritoryId` 和 `expectedInstance`。多角色运行要求各端本地小队名单都能验证其他参与者。源端和每个参与端都须开启 `Allow mutating tools`。启用认证的参与端须使用与入口相同的 bearer token，令牌不写入实例登记。

先保持默认的 `dryRun: true`。所有角色预检通过后，明确传入 `dryRun: false` 才会执行。预检检查当前角色、队伍、区域、目的地距离和移动状态。实际路径在执行阶段由各端 Navex 或 vnavmesh 独立规划。每次移动持续校验角色、世界、区域实例及小队成员，全部结束后再逐端复核到位。只有 `status: arrived` 且 `outcomeVerified: true` 表示全员确认到位。若得到 `incomplete`，查看各端结果，先读取游戏状态再决定是否重试。某端在下发后失败时，其他端可能已经移动。

入口监听器关闭会断开当前 MCP 连接。可从另一窗口的 `/dalamudmcp status` 取得地址并连接仍在运行的实例。当前协作工具只发现同一 Windows 用户的本机进程。

## English

When one Windows user runs multiple game clients, each DalamudMCP listener tries the configured `Port` first. If the port is occupied, that listener uses an OS-assigned loopback port and preserves the configured value. `/dalamudmcp status` shows the actual address. Connect Codex to any running instance and call `list_local_clients` to discover each listener's port, character, world, territory, instance and position. Pass `nextOffset` as the next page's `offset` when present. Discover again after listener restart because the `instanceId` changes.

`move_local_clients_and_wait` accepts 1–8 participants. Each target needs the discovered `instanceId`, the exact decimal `contentId` string, and a destination `position` with world `x/y/z`, including height. Supply the shared `expectedWorldId`, `expectedTerritoryId` and `expectedInstance`. For multiple characters, each local party roster must contain the other participants. Enable `Allow mutating tools` on the coordinating client and each participant. Authenticated peers must use the coordinating client's bearer token. Instance registrations contain no credentials.

Start with the default `dryRun: true`. After every participant passes preflight, explicitly pass `dryRun: false` to move. Preflight checks current characters, party membership, location, destination distance and travel state. Each Navex or vnavmesh instance plans its route during execution. Travel continuously guards each character, world, territory instance and party membership, and the coordinator checks everyone's position again after travel finishes. `status: arrived` with `outcomeVerified: true` verifies every arrival. For `incomplete`, inspect each result and read game state before deciding whether to retry. Other clients can already have moved if a participant fails after dispatch.

Stopping the coordinating listener disconnects its MCP session. In another window, use `/dalamudmcp status` to find and connect to a remaining listener. Discovery currently covers local processes for the same Windows user.
