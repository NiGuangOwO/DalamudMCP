# Combat diagnostics / 战斗诊断

## 简体中文

以下三个工具在变更权限关闭时也可使用，不发送游戏输入、不安装新钩子、不修改录制设置。游戏内采样需登录，归档分析无需登录。

| 工具 | 用法 |
| --- | --- |
| `get_combat_snapshot` | 单帧框架线程读取：本地玩家（含有效等级与同步）、当前目标、GCD 槽、动画锁、读条与队列。可传最多 16 个不同的玩家 `actionIds` 读取实际动作 ID、原生动作状态、等级门槛、单层复唱与充能；`includeStatuses: true` 读取玩家和目标各最多 16 个状态；`includeGauge: true` 读取当前职业量谱。 |
| `sample_combat_frames` | 按框架更新采样同一快照，如 `{"frames":30,"intervalFrames":2,"includeGauge":true}` 观测 30 次更新并在第 0、2、4… 次读取。上限 120 次更新 / 10 秒，同时只接受一个请求。掉线、读图、玩家/职业/区域/PvP 变化、监听停止或超时可能返回部分结果，检查 `complete`、`reason` 与 `framesObserved`。 |
| `analyze_combat_recording` | 配合 `combat_recording_list` 传入 `encounterId`（省略时取最新内存场次，否则最新归档）。支持闭区间 `fromMs`/`toMs`、`sourceId`、`actionId` 过滤（指定 ID 时排除缺少该字段的行）。返回按来源/动作类型/动作 ID 分组的效果次数与间隔，以及按 `(elapsedMs,id)` 排序的时间线。 |

字段说明：

- `timestamp` 为 Unix 毫秒，附带十进制字符串 `monotonicTicks`、`monotonicFrequency`；运行时对象 ID 同样为十进制字符串。
- 队列为空时 `queue=null`；不可用的原生段单独给出原因。
- 复唱槽 `totalMs`、`elapsedMs` 为原始计时，`remainingMs` 为二者差值（未激活时为 0）；多充能动作另读 `currentCharges`/`maxCharges`。冷却就绪仅反映复唱状态，不含资源、距离或目标等条件。
- 归档 `elapsedMs` 以进战为 0（开怪前可为负）；间隔是**已观察到的动作效果**之差，不等同于确认施放次数或 GCD 覆盖率。状态移除可能仅表示目标离开采样范围。
- 分析默认返回最多 80 行时间线（上限 300）和 32 个动作组（上限 100）；`maxTimelineEvents: 0` 仅返回汇总，汇总仍覆盖全部匹配行。
- 分别检查 `timelineTruncated`/`actionsTruncated`、`invalidRows`、`encounter.partialStart`/`droppedEvents` 与 `capture.packetLoss`（录制会话累计值，旧归档缺失时为未知）。原始效果用 `combat_recording_read` 分页读取，详见[录制范围](combat-recording.md)。

## English

These three tools work with mutation access disabled. They send no game input, install no new hooks, and leave recording settings unchanged. Live snapshots require a logged-in player; archive analysis does not.

| Tool | Use |
| --- | --- |
| `get_combat_snapshot` | Single framework-frame read: player (effective level and sync), current target, GCD slot, animation lock, cast, and queue. Pass up to 16 distinct player `actionIds` for adjusted IDs, native action status, level requirements, per-charge recast, and charges; `includeStatuses: true` for up to 16 statuses each on player and target; `includeGauge: true` for the job gauge. |
| `sample_combat_frames` | Sample the same snapshot by framework update, e.g. `{"frames":30,"intervalFrames":2,"includeGauge":true}` observes 30 updates and reads on 0, 2, 4, …. Max 120 updates / 10 s, one request at a time. Logout, loading screens, player/job/territory/PvP changes, listener stop, or timeout can return partial results; check `complete`, `reason`, and `framesObserved`. |
| `analyze_combat_recording` | Pass an `encounterId` from `combat_recording_list` (defaults to latest memory encounter, then latest archive). Filter by inclusive `fromMs`/`toMs`, `sourceId`, and `actionId` (ID filters exclude rows missing that field). Returns effect counts and gaps grouped by source/action type/action ID plus a timeline ordered by `(elapsedMs,id)`. |

Notes:

- `timestamp` is Unix ms alongside decimal-string `monotonicTicks` and `monotonicFrequency`. Runtime object IDs are decimal strings.
- Empty queue is `null`; unavailable native sections include their own reason.
- Recast-slot `totalMs`/`elapsedMs` are raw timers and `remainingMs` is their difference (0 when inactive); `currentCharges`/`maxCharges` are separate. Cooldown readiness excludes resource, range, and target checks.
- Encounter `elapsedMs` starts at combat entry (negative for pre-pull). Gaps measure **observed action effects**, not confirmed cast counts or GCD uptime. Status removal may mean the actor left sampling range.
- Analysis defaults to 80 timeline rows (max 300) and 32 action groups (max 100); `maxTimelineEvents: 0` returns summaries only, still over all matched rows.
- Check `timelineTruncated`/`actionsTruncated`, `invalidRows`, `encounter.partialStart`/`droppedEvents`, and `capture.packetLoss` (recorder-session counter, unknown in older archives). Page raw effects with `combat_recording_read`. See [recording coverage](combat-recording.md).
