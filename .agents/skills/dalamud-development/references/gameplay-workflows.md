# Run a live test as a sequence

Orient with `get_client_state` and `get_local_player`, define the next checkpoint, and batch independent reads in parallel. When the host can compose MCP calls, chain dependent guarded calls in one block and stop at a new menu, conflict, or unverified outcome. Do not retry an action whose result is unknown.

## Collect runtime evidence efficiently

- Prefer `combat_frames(action="sample")`, `combat_recording_query(action="wait")`, and filtered `combat_recording_query(action="analyze")` over repeated full polls.
- For custom managed state, fetch needed `paths` in one `object_access` `Read` call per sample.
- Filter schemas, logs, and snapshots before returning them (~2 KiB per routine checkpoint). Carry forward only hypothesis, verified facts, and open checks.

## Travel

Use `move_and_wait` (current territory only; `mode: prefer_flight` outdoors). Pass exact NPC `gameObjectId` + `baseId` when walking to an NPC (dismounts by default). For raw coords, set `dismountOnArrival: true` if landing is required. Verify `status: arrived`; check `movementCleanup` after a stop.

## Approach an NPC and open a known menu

1. Locate the exact targetable `EventNpc` with `get_game_objects` (pass `gameObjectId` as string + `baseId`).
2. Call `interact_with_npc` with `expectedBaseId`, `expectedTerritoryId`, `expectedAddon`, and optional `approach: true`.
   - Omit `menuLabel` to stop at dialogue and inspect entries.
   - Or pass exact `menuLabel`, a different `expectedResultAddon`, and optional `expectedResultText`.
3. Continue on `dialogue_opened` / `completed` with `outcomeVerified: true`. If stopped, inspect `lastStage`, `interactionAttempted`, `menuAttempted`, and `menuDispatched` before retrying.

## Press a known button and verify the result

Find the enabled button with `list_addon_elements` (check `addon_node_probe(action="snapshot")` if unfamiliar) and call `click_addon_button_and_wait` with exact addon name/ID, `nodeId`, `componentPath`, label, and territory (`dryRun: true` if unfamiliar).

- **New window**: `result.kind: addon_visible` with different exact `addon` and optional `text`.
- **Yes/no prompt**: `SelectYesno` requires `sourceText` (`nodeId`, `componentPath`, exact `text`). Use `source_hidden` for cancel/dismiss, or `destination` with `territoryId` / `position` / `effectiveLevel` / `isLevelSynced` / `nearbyObject`.
- **Timeout/changed UI**: Read current state before retrying.

## Check a regular duty in Duty Finder

1. Call `duty_finder_control(action="open", cfc=...)` and poll `duty_finder_query(action="state")` until `agent.selectedDuty` matches as `Regular`.
2. Match the exact localized row label from `duty_finder_query(action="list")`, then call `duty_finder_control(action="check", cfc=..., addonId=..., expectedName=...)` (`dryRun: true` first, then `dryRun: false`, require `outcomeVerified: true`).
3. Verify `agent.checkedDuties` and the enabled Join button before queueing.

## Repeat a combat scenario

- **Reset ordinary striking dummy**: `reset_striking_dummy_enmity` with exact `gameObjectId`, `expectedBaseId`, `expectedTerritoryId` (`dryRun: true` default; set `dryRun: false` and require `confirmed: true`). Excludes duty instances (Stone, Sky, Sea).
- **Opener**: Call `execute_action` with explicit target, base ID, job, territory, effective level, `requireOutOfCombat: true`, and optional short `readyWaitMs`.
- **Encounter wait**: Record a pre-run `get_chat_log` cursor (`streamId`, `lastId`), pin the encounter ID from `combat_recording_query(action="status")`, and call `combat_recording_query(action="wait", phase="ended", ...)` (with optional `outcome` matching exact localized system messages). Use bounded waits (<= 20s each) for long fights.
- Rediscover runtime object IDs, addon IDs, and node paths on every run.
