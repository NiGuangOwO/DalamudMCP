## 简体中文

- 同一个 Windows 用户运行多个游戏客户端时，DalamudMCP 会在配置端口被占用时领取系统分配的 loopback 端口，并登记实际地址。`list_local_clients` 从一个 MCP 连接分页发现各实例，并核对游戏进程和当前角色。登记文件不含角色数据或认证令牌。
- 新增 `move_local_clients_and_wait`。它先检查每个指定角色、区域及本地小队，默认只做预检。显式执行时并行调用各端的 `move_and_wait`，结束后再次确认各角色实际到位。无法确认的结果保留各端状态。该流程支持同一个 Windows 用户下的本机进程，实际移动需要各端启用变更工具并具备可用的 vnavmesh。
- Debug 和 Release 已使用本机 Dalamud SDK 构建。本机复用上一正式版本经哈希验证且源码未改动的截图组件。协议测试使用两个独立测试进程覆盖端口冲突、身份校验、部分失败和全员到位结果。当前运行的国服构建完成了单客户端发现和单角色 dry-run，未发起移动。双游戏客户端中的实际移动仍待联调。
- 本机协议检查 98/98 通过，插件加载检查 270/270 通过，技能包和发布流水线回归通过。

## English

- When one Windows user runs multiple game clients, DalamudMCP falls back to an OS-assigned loopback port when the configured port is occupied and registers the actual address. One MCP connection can page through `list_local_clients`, which verifies the game process and current character of each instance. Registrations contain no character data or credentials.
- Added `move_local_clients_and_wait`. It first checks the specified characters, location and local party on every client and defaults to a dry-run. An explicit execution calls `move_and_wait` concurrently and checks each character's arrival again after the moves finish. Unverified outcomes include per-client status. The workflow covers local processes for one Windows user. Movement requires mutation access and a working vnavmesh on the participating clients.
- Debug and Release were built with the local Dalamud SDK. Local builds reused the hash-verified screenshot worker from the previous release, whose source was unchanged. The protocol suite used two independent test processes to cover port conflicts, identity checks, partial outcomes and verified arrival. The running CN build discovered its single game client and completed a one-character dry-run without issuing movement. Actual movement with two game clients remains to be tested.
- Local testing passed 98/98 protocol checks, 270/270 plugin-load checks, and the skill package and release pipeline regressions.
