## 简体中文

- 更新内置 `dalamud-development` Skill，指导 Agent 优先使用现有的战斗记录等待和查询工具，将自定义字段采样放进有时限的本地任务，只回传关键变化、采样覆盖和异常证据。
- 对后台任务使用有界等待，合并独立查询，缩小日志和状态结果，并在长任务的阶段切换时保留简短检查点，以减少模型轮次和上下文体积。
- Debug 和 Release 均使用已校验的截图辅助程序构建成功。离线检查覆盖 Skill 链接、内置清单与同步流程。本次未复跑游戏战斗，实际额度节省尚未测量。

## English

- Updated the bundled `dalamud-development` skill. It directs agents to use existing combat recording waits and queries, sample custom fields in a bounded local task, and return key changes, sample coverage, and evidence of anomalies.
- The workflow uses bounded waits for background work, batches independent queries, filters log and state output, and keeps short checkpoints between phases of a long investigation to reduce model rounds and context size.
- Debug and Release builds passed using the verified capture helper. Offline checks covered skill links, the bundled manifest, and synchronization. No encounter was replayed for this update, and the effect on usage allowances has yet to be measured.
