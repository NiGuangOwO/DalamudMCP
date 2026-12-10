## 简体中文

- 新增 `check_duty_finder_duty`，按任务搜索器窗口 ID、任务 ID 和本地化行名核验高亮任务，再通过复选框所属任务行的原生事件勾选。默认预检，已勾选时不重复派发，有其他现有勾选时拒绝修改。提交参加和接受副本是独立操作。
- `get_contents_finder_state` 的 `selectedDuty` 继续报告高亮任务，`checkedDuties` 和 `selectedDutyCount` 报告实际待排队任务。此前作为 `selectedDutyCount` 返回的目录项数改由 `contentListCount` 报告。
- 在国服实测空列表勾选「零式万魔殿 边境之狱1」、重复调用保持原样，以及随后点击参加进入目标副本。该工具支持任务搜索器的常规任务单项勾选。
- 本地 Debug 和 Release 构建复用已校验的截图辅助程序。原生界面 280 项、协议 98 项、指引目录 22 项、指引同步 23 项和发布流程 14 项检查通过。

## English

- Added `check_duty_finder_duty`. It checks the window ID, duty ID, and localized row label before using the checkbox's native row event. It defaults to dry run, dispatches nothing if already checked, and refuses to change a different existing selection. Joining and accepting the duty are separate operations.
- In `get_contents_finder_state`, `selectedDuty` still reports the highlighted duty. `checkedDuties` and `selectedDutyCount` report the actual queue selections. The catalog count formerly returned as `selectedDutyCount` is now reported as `contentListCount`.
- Verified on the Chinese client that an empty selection could be changed to Asphodelos: The First Circle (Savage), a repeated call was a no-op, and the Join button entered the expected instance. The tool supports checking one regular duty in the Duty Finder.
- Local Debug and Release builds reused the verified capture helper. All 280 native UI, 98 protocol, 22 guidance catalog, 23 guidance sync, and 14 release pipeline checks passed.
