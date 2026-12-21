# Developer plugins in the Dalamud installer

These tools manage local DLL development plugins (distinct from repository testing channels) via Dalamud's managed developer-plugin lifecycle. Mutations require the mutation gate and an exact absolute DLL `filePath`.

## Switching from a same-name online plugin

1. Check `plugin_list` for an exact matching `internalName` with `isDev=false`.
2. If enabled, call `disable_repository_plugin` with its `internalName` and `expectedVersion`.
3. Poll `get_plugin_operation` until terminal success with `stateVerified=true`, then re-read the unloaded state before calling `load_dev_plugin`.

The online copy stays installed with its configuration preserved; keep it disabled while using the local copy. Legacy `manage_plugin` cannot disable online instances on this SDK. Coexistence is allowed only with a disabled, unloaded online instance; enabled/wanted instances or another developer path are refused.

## Tools

| Tool | Behavior |
| --- | --- |
| `list_dev_plugins` | Read-only paginated list of developer instances and explicit absolute DLL locations (including disabled registrations and missing files). Returns lifecycle, `startOnBoot`, `autoReload`, `notifyForErrors`, location flags, and file existence. Supports `query` (max 128 chars), `cursor`, and `limit` (1–100). |
| `set_dev_plugin_settings` | Updates supplied boolean flags (`startOnBoot`, `autoReload`, `notifyForErrors`; at least one required), queues a save, and verifies observed flags. Does not change load state. |
| `unload_dev_plugin` | Unloads the DLL and verifies state. Preserves registration, files, and flags. An enabled watcher may reload on later file changes. |
| `remove_dev_plugin` | Unloads/disposes the instance, removes one exact explicit DLL load-location entry, and removes the installer instance (including missing-file registrations). Preserves binaries, manifests, and plugin config. |
| `disable_repository_plugin` | Matches only the online instance by exact `internalName`/`expectedVersion`, sets its preference to `false` in each declaring Dalamud profile, unloads it, and verifies no active profile wants it. Uses installer operation polling. |
| `load_dev_plugin` | Registers and loads the DLL, verifies running MVID, and saves `enabledInProfile=true` (uses default profile if undeclared). Repeated calls repair missing/disabled entries for an already loaded build. Preserves `startOnBoot`. |
| `reload_dev_plugin` | Reloads a registered plugin and verifies the new assembly and MVID. Use `wait_for_dev_plugin` after a build when auto-reload is enabled. |

Example:

```json
{"filePath":"C:\\Projects\\MyPlugin\\bin\\Debug\\MyPlugin.dll","autoReload":false}
```

## Behavior and limits

- `unload_dev_plugin` / `remove_dev_plugin` accept optional `timeoutMs` (1000–30000, default 15000). Confirm results with `status=completed` and `stateVerified=true`.
- Timeouts do not cancel started Dalamud tasks; mutations stay serialized until the underlying task finishes. Inspect `list_dev_plugins` before retrying (a timed-out removal may need a follow-up cleanup call).
- In the default profile on CN Dalamud, startup requires both `enabledInProfile=true` and `startOnBoot=true`. Custom profiles follow their own rules. If multiple profiles declare the plugin with none enabled, select the target profile in Dalamud.
- `list_dev_plugins` does not scan directories or resolve relative locations (`otherLocationCount` reports them). `remove_dev_plugin` requires a single explicit absolute DLL entry and never removes folder registrations; files inside Dalamud's default developer directory may be rediscovered on scan. `saveQueued` indicates a queued disk write.
- Settings, unload, and removal refuse the MCP host, ambiguous/duplicate paths, production plugins, and in-progress or failed unloads. Unrecognized SDK reflection shapes fail explicitly.
- `disable_repository_plugin` touches only the target plugin's profile identity; if a profile override still wants it, it fails without automatic rollback of already updated preferences.

## Validation

- `tests/DevPluginTest`: SDK shapes, discovery, exact paths, duplicate names, settings, gating, transitions, unload verification, timeout serialization, disposal, missing files, and preservation guarantees.
- `tests/PluginInstallerTest`: exact online identity/version and profile changes.
- `tests/DevPluginTest/management-live-test.py`: live check using temporary inert online/local copies against a running host.
