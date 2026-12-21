# Addon frame probes and development-plugin loading

## Read-only probes

`get_addon_node_snapshot` takes an exact `addon` name and 1–32 unique `nodeIds`. It returns local geometry, scales, visibility, enabled flags, registered event types/parameters/listeners, node addresses, animation timelines, native `screenX`/`screenY`, origin, rotation, parent ID, and the 2x2 transform matrix. The first 32 integer/unsigned/float/bool `AtkValue` entries are captured in the same frame; `valueCount` reports the full table length. Optional `componentId` scopes IDs to a top-level component's `UldManager` to avoid duplicated child IDs.

`sample_addon_nodes` accepts the same selection plus `frames` (1–600) and `intervalFrames` (1–60). Sampling runs on `Framework.Update`, re-resolves the addon address each frame, and stops on identity change. Requests share a 20 s timeout, single active sampler, bounded storage, and unload cancellation.

```json
{"addon":"Hummer","nodeIds":[21,22,29],"frames":180}
```

## Frame-conditioned input

`click_addon_when_node_matches` observes each frame and dispatches at most one native UI event while the addon retains its identity, the observed node is visible, and the clicked node is visible and enabled. It rechecks the mutating-tools gate immediately before dispatch and shares the sampler's bounds and unload cancellation. `reason=triggered` reports dispatch; verify the resulting game state afterward.

```json
{"addon":"Hummer","observeNodeId":21,"clickNodeId":29,"minWidth":435,"maxWidth":448,"event":"buttonPress","param":0,"frames":180}
```

`click_addon_element` also accepts `componentId` to resolve duplicated child IDs (for example, `componentId=29, nodeId=4`).

### Screen-space alignment and axis matching

Instead of `minWidth`/`maxWidth`, `click_addon_when_node_matches` accepts `targetNodeId`:

- Default (`rightEdge`): compares the observed node's screen-space right edge with the target's transformed horizontal center within `targetFraction` of the target width (default `0.5`), preserving aim under UI zoom.
- Axis mode (`matchAxis` = `x` or `y`): compares screen-space anchors (`observeAnchor`, `targetAnchor` in `0`–`1`, default `0`) within `targetFraction` of the target's transformed width or height.

Native `screenX`/`screenY` already incorporate origin and ancestor transforms (summing local coordinates can miss under transforms). Rotated, reflected, hidden, degenerate, and non-finite geometry cannot trigger target modes.

Optional `guardValueIndex` with `guardValue` or `guardValues` restricts input to a scalar `AtkValue` state checked in the same frame:

```json
{"addon":"BasketBall","observeNodeId":14,"clickNodeId":10,"targetNodeId":18,"targetFraction":0.5,"guardValueIndex":0,"guardValues":[2,3],"event":"buttonPress","param":0,"frames":600}
```

```json
{"addon":"UfoCatcher","observeNodeId":36,"clickNodeId":2,"targetNodeId":37,"matchAxis":"x","targetFraction":0.5,"guardValueIndex":0,"guardValue":2,"event":"buttonClick","param":1,"frames":600}
```

This is a single-event tool: when an interaction requires press-and-release (such as `UfoCatcher` axes), callers must handle timeout and send release to the same addon instance (for `UfoCatcher`, wait for buttons to be visible and enabled, not only phase 2; use `matchAxis="y"`, `clickNodeId=3`, `param=2` for vertical control). `tests/AddonGeometryTest` covers transforms, zoom invariance, target movement, explicit anchors, and invalid geometry.

## Development plugin loader

Use `list_dev_plugins` to discover exact DLL paths and installer settings. See [dev-plugin-management.md](dev-plugin-management.md) for startup, auto-reload, error, unload, and removal settings.

- `get_dev_plugin_state` (read-only): takes an exact absolute `filePath` ending in `.dll`. Returns `registered`, `internalName`, `isDev`, `isLoaded`, `autoReload`, lifecycle `state`, `fileBuildMvid`, `loadedBuildMvid`, and `buildMatches`. Reads PE metadata without executing the DLL; refuses ambiguous paths, non-dev instances, and unsupported SDK shapes.
- `wait_for_dev_plugin` (read-only): use after building when `autoReload=true`. Pins the DLL's MVID (optional `expectedBuildMvid`) and waits for the matching assembly to stay loaded for 750 ms across per-frame re-resolution (resets on unload, replacement, or transient read failures). `buildWaitMs` is 1000–30000 ms (default 15000). A conflicting valid DLL MVID errors; timeout returns `status=timeout`, `buildVerified=false`, `buildMvid=null`, and last observed diagnostics. Only `status=ready` with `buildVerified=true` proves readiness. A disabled watcher will not load an obsolete assembly.
- `load_dev_plugin` (mutating): takes the absolute DLL path and sibling `.json` manifest, validates manifest API level against Dalamud, and calls the managed developer loader via shape-checked reflection. Omitting `autoReload` preserves an existing setting (new registrations default to `true`). Already-loaded/transitioning auto-reloading paths with no setting change take the read-only verification path; unloaded registrations receive initial load. If a same-name online copy exists, disable it first via `disable_repository_plugin`, confirm unload via `plugin_list`, and leave it disabled (enabled/wanted online copies, other dev paths, non-dev instances at the exact path, and the MCP host itself are refused). Unverified timeouts error rather than force-reloading.
- `reload_dev_plugin` (mutating): invokes Dalamud reload once for an already-loaded dev plugin (preserving registration and watcher) and verifies a new loaded assembly matching the file MVID for 750 ms (including unchanged wrapper DLLs). The MCP host cannot reload itself; reload disconnects pending requests, so reconnect and compare `/health.buildMvid`.
- `manage_plugin` `load` delegates to the verified loader and inherits preserved-watcher defaults. Other legacy actions dispatch chat commands and must be confirmed with `plugin_list` or `plugin_describe`.

Waiting for verified readiness avoids sending slash commands to an old instance right before auto-reload unloads it.

Offline checks: `tests/BuildIdentityTest` covers PE MVID reading; `tests/DevPluginTest` covers SDK shapes, read-only visibility, exact path resolution, watcher preservation, MVID/bounds guards, unloads, replacements, partial writes, timeout, and stalled framework reads.

## Callback-probe crash repair

`probe_callback_enable` takes `AtkUnitBase.MemberFunctionPointers.FireCallback` directly rather than re-decoding `ISigScanner.TryScanText`'s already-resolved E8/E9 target, and rejects unresolved, unreadable, guarded, or non-executable addresses before entering `HookManager.FollowJmp`. `tests/PluginLoadTest` checks unresolved-pointer rejection.

## Loaded addon discovery

`list_loaded_addons` enumerates the bounded native `AllLoadedUnitsList` on the framework thread. It defaults to visible windows and accepts `nameContains` (case-insensitive), `visibleOnly`, and `max` (1–256), returning `totalMatching`, `truncated`, exact names, IDs, readiness, and node/value counts. It is read-only and does not extend the `open_addon` allowlist.

MCP `tools/list` is paginated at 100 entries; follow `nextCursor` to retrieve the complete catalog.
