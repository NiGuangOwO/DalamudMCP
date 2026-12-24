# Native debugging and failure recovery

Always read layouts from the developer's installed Dalamud and FFXIVClientStructs assemblies/source and rebuild when the SDK changes.

## Native read boundaries

- Use `get_addon_native_dispatch` for an addon's original `ReceiveEvent` (returns an RVA only for original game-module handlers, not Dalamud lifecycle thunks).
- Access game objects and UI on the framework thread; re-resolve identity immediately before access and bound counts, depth, lengths, and duration.
- Validate/copy the entire struct before dereferencing fields (`&pointer->Field` faults before a guarded read runs). Do not unmarshal short region-clamped buffers as larger structs.
- Component ULD metadata comes from `AtkUldManager.Objects` (base type), not `ComponentData`; validate discriminators before casting. Node IDs repeat across components — use authoritative bounded ULD arrays, not unchecked child/sibling recursion.
- Readable memory does not prove object type, lifetime, or ownership.

## Values and addresses

- HQ item IDs carry quality encoding: use `BaseItemId` for Excel lookups, keep encoded IDs where the API expects them.
- `StatusManager` active slots may be sparse: iterate full declared capacity and skip empty IDs.
- Single-text `memory_inspect(action="scan_signature")` returns SDK E8/E9 resolved targets (`addressKind=sdkResolvedText`). Other scans return raw matches translated from any scanner copy to the live module. Distinguish `address` (live) from `searchAddress` (copy); `maxResults=0` caps at 4096.

## Recover from an access violation

1. Stop the failing probe/call path immediately; save arguments, SDK version, DLL MVID, and crash log/dump.
2. Analyze offline and reproduce the exact crashing branch in an isolated test.
3. Fix and pass the regression test before retrying live.
4. Verify the running build matches (`dev_plugin_query(action="state")` + `dev_plugin_query(action="wait")`, or `/health.buildMvid` after MCP reload), then run one bounded live check.
5. Before installing new hooks, verify the resolved executable address via the SDK, bound storage, filter scope, and remove hooks on disable/unload. Managed try/catch does not catch native access violations.
