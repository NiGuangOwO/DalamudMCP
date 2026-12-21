# 后台战斗记录

插件加载后自动在后台待命记录战斗（`BackgroundCombatRecording` 默认 `true`，无默认时长上限），无需 MCP 连接或 HTTP 监听器。受 `AllowMutatingTools` 控制：关闭时暂停采集，重新开启后恢复；退出登录封存当前场，重新登录后恢复。

## 保存与容量

进战自动开场，脱战以 `combat_exit` 结算。每场结束后在独立后台线程将紧凑 JSON 压缩为 `.json.gz`，写入配置目录 `combat-recordings/auto/`；游戏线程不执行压缩或自动写盘。默认范围 `all`，记录客户端收到的附近单位动作（队友与 Boss），仍按自身进出战分场，读条/状态有界采样。无战斗时不写场次文件，仅保留短暂开怪缓存。

自动归档上限为 **7 天、1000 场、总计 100 MiB**，任一触发即清理旧文件。插件加载、归档写入及每分钟执行清理，仅操作本记录器格式文件。正常卸载会封场并最多等待 3 秒刷盘；进程崩溃可能丢失未结束场次及待写队列。

后台待写队列上限 4 场（另有 1 场可同时写入），满队不阻塞游戏线程。`combat_recording_status` 的 `archive` 报告目录、文件数、字节数、待写数、成功/失败/丢弃计数与最后错误。手动 JSON 导出独立保留最近 10 个，不计入自动归档预算。

## 控制与查询

- 设置窗口“后台自动记录战斗”开关，或 `combat_recording_configure {"enabled":false}` 持久关闭；`{"enabled":true}` 持久开启（重复相同设置不中断当前战斗）。
- `scope`：`all`（默认及无效值回退）或 `local`（仅自身、宠物及指向自身的动作）；省略时保留当前有效值。`maxEvents` 100–50000（默认 20000）、`maxEncounters` 1–10（默认 5）控制内存缓存并持久化；修改会封存当前场并重建缓存。
- 临时定时模式：`durationSeconds` 设 10–1800 时到期或登出自动持久关闭；`0`（默认）为持续后台记录。
- `combat_recording_status {}`：查看 `backgroundEnabled`、`enabled/hooked`、`pausedByMutationGate`、`startError`、构建 MVID 及 `archive`。原生接口不可解析或采集异常时停止自动重试，需排查后重配或重载。
- `combat_recording_list {}`：列出内存场次与压缩归档的 ID、结束时间、字节数和绝对路径。
- `combat_recording_read {"count":100}`：读取指定 `encounterId`（默认最新内存场次，否则最新压缩归档）；将 `lastId` 传作下一页 `afterId`。归档在游戏线程外解压，上限 16 MiB。
- `analyze_combat_recording`：只读分析内存或归档场次，见[战斗诊断](combat-diagnostics.md)。
- `combat_recording_export {}`：将内存场次（默认最新，可指定 `encounterId`）导出为缩进 JSON。

## 内容与限制

记录器独立于 `combat_damage` 掉血采样及 500ms 节流，通过 SDK 的 `ActionEffectHandler.Receive` 采集服务端效果：来源/目标/拥有者 ID、技能 ID、本地化名称、动作类型、序列、动画锁及每目标最多 8 条原始效果。直接伤害/治疗解码扩展数值、暴击/直击与来源标志（未必等于最终有效伤害/治疗或 FFLogs DPS）。

- 每 100ms 采样最多 256 个战斗对象的读条、状态与死亡状态（`local` 下仅自身和宠物）。
- 内存场次受数量及约 8 MiB 紧凑 JSON 预算限制（预留结束标记），截断计数见 `droppedEvents`；包队列上限 2048，丢弃/无效包另计。
- 入战前保留最多 1.5 秒、256 条自身动作（`elapsedMs<0`、`prePull=true`）。中途启用标记 `partialStart=true`。
- 切换区域、停止/重配、登出、卸载均带明确原因封场。按采集顺序分页，展示可按 `(timestamp,id)` 排序。导出不含角色名，含运行时对象 ID。
- 不覆盖周期 DoT/HoT 跳伤归因、技能请求/失败、精确读条结束原因或极短状态；状态移除可能表示离开采样范围；不上传数据。

## 验证

`dotnet run --project tests/CombatRecordingTest -c Release` 覆盖战斗闸门、开怪保留、分页、截断、SDK 布局、原生读取边界、后台 gzip、重载后读取、清理、队列满与写盘失败。现场验证前核对 `/health.buildMvid`。
