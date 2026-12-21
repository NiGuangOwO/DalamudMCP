# 本机客户端协作 · Local client cooperation

## 简体中文

同一 Windows 用户运行多个游戏客户端时，每个 DalamudMCP 优先监听配置的 `Port`；若端口被占用，本次监听改为系统分配的 loopback 端口，配置值不变。`/dalamudmcp status` 显示实际地址。连接任意已启动实例并调用 `list_local_clients`，读取各实例的实际端口、角色、世界、区域、副本实例和坐标。结果含 `nextOffset` 时传入下一页 `offset`。监听器重启会生成新 `instanceId`，需重新发现。

`move_local_clients_and_wait` 接受 1–8 个参与者。每项提供发现结果中的 `instanceId`、十进制字符串 `contentId` 和世界坐标 `position`（含 `x/y/z`），并指定共同的 `expectedWorldId`、`expectedTerritoryId`、`expectedInstance`。多角色时，各端本地小队名单须包含其他参与者。协调端与所有参与端均须开启 `Allow mutating tools`；启用认证的参与端须使用与协调端相同的 bearer token（令牌不写入实例登记）。

默认 `dryRun: true`。预检检查角色、小队、区域、目的地距离和移动状态；全部通过后再传 `dryRun: false` 执行。各端由 Navex 或 vnavmesh 独立规划路径。移动期间持续校验角色、世界、区域实例与小队成员，结束后逐端复核到位。仅 `status: arrived` 且 `outcomeVerified: true` 表示全员到位；得到 `incomplete` 时先检查各端结果和游戏状态再决定是否重试（单端下发后失败时，其他端可能已移动）。

关闭协调端监听器会断开当前 MCP 会话，可从另一窗口的 `/dalamudmcp status` 获取地址并重连。仅发现同一 Windows 用户的本机进程。

## English

When one Windows user runs multiple game clients, each DalamudMCP listener binds the configured `Port` first, falling back to an OS-assigned loopback port without changing config. `/dalamudmcp status` prints the active address. Connect to any running instance and call `list_local_clients` to read each listener's port, character, world, territory, instance, and position. Pass `nextOffset` as `offset` for the next page. Re-discover after a listener restart because `instanceId` changes.

`move_local_clients_and_wait` accepts 1–8 participants. Supply each discovered `instanceId`, decimal `contentId` string, and world `position` (`x/y/z`), plus shared `expectedWorldId`, `expectedTerritoryId`, and `expectedInstance`. Multi-character runs require each client's local party roster to include the other participants. Enable `Allow mutating tools` on the coordinator and every participant; authenticated peers must share the coordinator's bearer token (tokens are not stored in registrations).

Start with default `dryRun: true`. Preflight checks characters, party membership, location, destination distance, and travel state; pass `dryRun: false` after all checks pass. Each Navex or vnavmesh instance plans its route independently. Travel continuously guards character, world, territory instance, and party membership, then rechecks every position. Only `status: arrived` with `outcomeVerified: true` confirms all arrivals. On `incomplete`, inspect per-client results and game state before retrying (peers may have moved if one fails after dispatch).

Stopping the coordinating listener disconnects the MCP session; use `/dalamudmcp status` in another window to connect to a remaining instance. Discovery covers local processes for the same Windows user only.
