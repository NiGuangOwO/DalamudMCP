## 简体中文

- 适配新寻路插件 [Navex](https://github.com/AtmoOmen/Navex) 的 `Navex.*` IPC 接口，同时保留对 `vnavmesh` 的完整兼容；两者均加载且就绪时优先使用 Navex，Navex 未就绪时可回退至 `vnavmesh`。
- `NavmeshBridge` 新增对 `Navex.Nav.IsReady`、`Navex.Nav.IsGroundReady`、`Navex.Query.Ground.NearestPoint`、`Navex.Move.To`、`Navex.Move.CurrentPlanID` 与 `Navex.Move.Stop` 的绑定；地面移动按 `IsGroundReady` 校验并使用模式 `1`（Ground），允许飞行时按 `IsReady` 校验并使用模式 `0`（Hybrid）。返回结果新增 `provider`（`navex` / `vnavmesh`）和 `planId`（仅 Navex）。`TryStop` 优先探测 `Navex.Move.Stop`，双插件共存时按实际运行状态停止对应插件（或同时停止两者）。
- `OwnedNavPath` 支持 Navex 的异步规划生命周期（`SessionEpoch`、`Plan.Create`、`Plan.GetInfo`、`Plan.Cancel`、`Plan.Release`、`Move.Execute`、`Move.CurrentPlanID`、`Move.Stop`），在取消、失败、会话纪元变化、未执行路径或结束时清理并释放自身句柄，且不会影响其他插件或外部规划；双插件共存时 `RequireIdle` 会跨提供方检查活跃移动。
- 更新 `move_to_position`、`move_to_entity`、`move_to_nearby_targetable_object`、`stop_movement`、`move_and_wait`、`interact_with_npc` 与 `move_local_clients_and_wait` 的调用逻辑与描述，并在 `move_and_wait` 中适配 Navex 地面/飞行两阶段就绪检测（`prefer_flight` 在飞行数据未就绪时回退地面模式）。
- 同步更新中英文工具参考、开发文档、本机协作文档与内置 `dalamud-development` Skill，并在 `build/guidance-baselines.json` 记录历史 Skill 基线。
- 修正 `tests/PluginLoadTest` 中过时的预期工具数（`204` -> `205`，对应此前提交 `012ef45` 新增的 `check_duty_finder_duty`），并新增覆盖仅 Navex、仅 `vnavmesh`、双插件共存及无寻路插件四种场景的离线测试。
- 离线验证结果：
  - `DalamudMCP.csproj` Debug / Release 构建均成功（0 错误，2 个既有 `CS0618` 警告）。
  - `PluginLoadTest`（Debug 与 Release）均为 313/313 通过。
  - `ProtocolSmokeTest` 98/98 通过。
  - `AgentGuidanceTest` 22/22 通过；Python 指引同步测试 23/23 通过；`ReleasePipelineTest` 14/14 通过。
- 限制：检查期间游戏客户端处于未登录状态（已观察到 `Navex 0.9.4.0` 与 `vnavmesh CN 0.9.5.0` 同时加载），本次未执行游戏内真实移动与寻路验证。

## English

- Added support for the [Navex](https://github.com/AtmoOmen/Navex) pathfinding plugin's `Navex.*` IPC surface while keeping full backwards compatibility with `vnavmesh`. When both plugins are loaded, Navex is preferred whenever it is available and ready, with fallback to `vnavmesh` when Navex is not ready.
- Extended `NavmeshBridge` with bindings for `Navex.Nav.IsReady`, `Navex.Nav.IsGroundReady`, `Navex.Query.Ground.NearestPoint`, `Navex.Move.To`, `Navex.Move.CurrentPlanID`, and `Navex.Move.Stop`. Ground movement checks `IsGroundReady` and uses mode `1` (Ground); flight-permitted movement checks `IsReady` and uses mode `0` (Hybrid). Responses now include `provider` (`navex` / `vnavmesh`) and `planId` (Navex only). `TryStop` probes `Navex.Move.Stop` first and stops only the running provider (or both when both are running or status is unknown).
- Extended `OwnedNavPath` to drive Navex's asynchronous plan lifecycle (`SessionEpoch`, `Plan.Create`, `Plan.GetInfo`, `Plan.Cancel`, `Plan.Release`, `Move.Execute`, `Move.CurrentPlanID`, `Move.Stop`), cancelling and releasing owned plan handles on cancellation, failure, session epoch change, unused candidates, or completion without touching unrelated plans. When both plugins are loaded, `RequireIdle` guards across providers.
- Updated `move_to_position`, `move_to_entity`, `move_to_nearby_targetable_object`, `stop_movement`, `move_and_wait`, `interact_with_npc`, and `move_local_clients_and_wait` callers and descriptions. `move_and_wait` now handles Navex's two-stage ground/flight readiness (`prefer_flight` falls back to ground when flight data is not ready).
- Updated English and Simplified Chinese tool references, development docs, local cooperation docs, and the bundled `dalamud-development` skill, and recorded the prior skill baseline in `build/guidance-baselines.json`.
- Updated the stale `ExpectedTools` count in `tests/PluginLoadTest` (`204` -> `205`, matching `check_duty_finder_duty` added in `012ef45`) and added offline IPC tests covering Navex-only, `vnavmesh`-only, dual-loaded, and no-provider configurations.
- Offline validation:
  - `DalamudMCP.csproj` Debug and Release builds succeeded (0 errors, 2 pre-existing `CS0618` warnings).
  - `PluginLoadTest` passed 313/313 on both Debug and Release.
  - `ProtocolSmokeTest` passed 98/98.
  - `AgentGuidanceTest` passed 22/22; Python guidance sync tests passed 23/23; `ReleasePipelineTest` passed 14/14.
- Limitation: the running game client was logged out during verification (both `Navex 0.9.4.0` and `vnavmesh CN 0.9.5.0` were observed loaded), so no live in-game movement or pathfinding test was performed in this run.
