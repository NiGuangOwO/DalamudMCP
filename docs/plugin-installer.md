# Plugin installer tools

These tools wrap Dalamud's managed plugin manager with signature checks before accessing internal APIs. They work without a logged-in character once Dalamud plugins are ready.

For **local development DLLs**, inspect `get_dev_plugin_state` for the auto-reload setting and loaded/file MVID. When auto-reload is enabled, build and call read-only `wait_for_dev_plugin` (requiring `buildVerified=true`) instead of `load_dev_plugin`. Use `load_dev_plugin` for registration, loading, or explicit watcher changes (`autoReload` omitted preserves the existing setting). See [development build readiness](addon-probes-and-dev-loader.md#development-plugin-loader).

When a same-name online installation is enabled, run `disable_repository_plugin` to terminal state before loading the local DLL; the online copy and its config remain installed. See [developer-plugin management](dev-plugin-management.md).

| Tool | Arguments and result |
| --- | --- |
| `list_plugin_repositories` | Read-only, paged `cursor` / `limit` (1–100). Lists configured and effective runtime repositories, main/preset protection, enabled state, refresh status, and config/runtime agreement. |
| `add_plugin_repository` | Exact `url`, optional `enabled` (default true). Adds, queues save, and refreshes. Existing entries are refused. |
| `remove_plugin_repository` | Exact configured `url`. Removes entry and refreshes; keeps installed plugins and config. |
| `set_plugin_repository_enabled` | Exact configured `url`, explicit boolean `enabled`. Saves and refreshes without loading/unloading plugins. |
| `refresh_plugin_repositories` | Refreshes current repository configuration without installing or updating plugins. |
| `list_available_plugins` | Read-only, paged `query`, optional exact `repositoryUrl`, `cursor`, `limit`. Reads Dalamud's cached filtered catalog without refreshing. |
| `install_plugin` | Exact `internalName`, `repositoryUrl`, `expectedVersion`, optional `testing` (default false). Installs an available manifest and attempts to load it. Testing requires Dalamud's testing setting to be enabled. |
| `uninstall_plugin` | Exact installed `internalName`, `expectedVersion`. Unloads, schedules cleanup, and removes the installed entry while preserving config. Refuses dev plugins and the MCP host. |
| `disable_repository_plugin` | Exact online `internalName`, `expectedVersion`. Sets the plugin's preference to false in its declaring profiles, unloads it, and verifies no active profile wants it. Keeps installation, files, and config; ignores same-name dev instances. |
| `get_plugin_operation` | Read-only `operationId` (newest when omitted). Returns `running`/`succeeded`/`failed`, `terminal`, and result/error. |

The seven mutating tools require `AllowMutatingTools` and return an operation record immediately; poll `get_plugin_operation` until `terminal=true` before starting another change. Limits: 1 active operation, 20 retained records (lost on reload; unknown IDs return `available=false`).

```json
{"name":"list_available_plugins","arguments":{"query":"Example"}}
{"name":"install_plugin","arguments":{"internalName":"Example","repositoryUrl":"https://example.org/pluginmaster.json","expectedVersion":"1.2.3.4"}}
{"name":"get_plugin_operation","arguments":{"operationId":"<returned operationId>"}}
```

## Guards and limits

- Repository URLs: absolute HTTP(S), ≤2048 chars, no credentials or fragments. Scheme/host/default port are normalized; path/query case is preserved.
- Main repositories, automatically enabled presets, and duplicate configured URLs are refused.
- Scan limits: 512 configured/runtime repositories, 4096 installed plugins, 10000 available manifests. Exceeding a bound errors rather than partially mutating.
- `install_plugin` refuses existing installations (including dev plugins), safe mode, startup transitions, stale/unactive sources, and mismatched API levels. `installed=true` and `isLoaded=true` are reported separately.
- `uninstall_plugin` uses Dalamud's deferred deletion: `removedFromManager=true`, `deletionScheduled=true`, `filesDeleted=false` means unloaded and queued for normal cleanup. Unload failures abort removal.
- The SDK provides no task cancellation; disconnects, host disposal, or closing the mutation gate cannot cancel an in-flight Dalamud task, and there is no automatic retry, timeout, or rollback. On mid-operation failure, `stateMayHaveChanged=true`: inspect repositories, `plugin_list`, and `get_dalamud_log`. `saveQueued=true` means Dalamud queued persistence.
- A repository refresh task can finish with individual download errors; check `result.refreshSucceeded` and repository `state` (`NotActive` is expected for disabled repositories).

## Tests

```powershell
dotnet run --project tests/PluginInstallerTest
dotnet run --project tests/PluginLoadTest
```
