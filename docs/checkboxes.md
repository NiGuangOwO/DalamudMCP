# Native checkbox state

`set_addon_checkbox` updates a native `CheckBox` via `SetChecked` and then dispatches its registered addon `ButtonClick` notification. Because an addon click alone may not update the component's checked flag, `click_addon_element` refuses `CheckBox` controls and directs callers here.

```json
{"addon":"SelectYesNoTextScroll","nodeId":3,"checked":true,"expectedChecked":false,"dryRun":true}
```

Inspect the dialog and locate the control with `list_addon_elements` first. Remove `dryRun` to execute; the tool does not press the dialog's confirmation button.

- `checked`, `expectedChecked`, and `dryRun` require JSON booleans (no string/numeric coercion).
- `expectedChecked` guards the prior state. If the current state already matches `checked`, no mutation or notification is sent.
- Optional `componentId` scopes duplicate child node IDs.
- Guards require exact `CheckBox` metadata, matching owner node, visible ancestry, enabled control, and one registered addon `ButtonClick` notification. ULD arrays, native copies, and event chains are bounded; unreadable, ambiguous, or oversized layouts are refused.
- `dryRun` requires mutation permission. The returned `checked` value is verified after `SetChecked` and before the addon notification; verify resulting UI state afterward.

## 中文

`set_addon_checkbox` 通过 `SetChecked` 修改原生复选框状态，再派发注册的 `ButtonClick` 通知（`click_addon_element` 会拒绝复选框）。建议先用 `dryRun: true` 预览，执行后复核界面；该工具不会自动确认对话框。
