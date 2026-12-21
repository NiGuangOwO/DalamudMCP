# Cooldown and gearset state

## Cooldown queries

`get_cooldowns` covers job-specific, inherited class and shared role actions using client `ClassJobCategory` data, filtered by effective level (including level sync). The primary GCD group is identified in the 1-based Action sheet before resolving the runtime recast index.

Results include actions with an active recharge, including partially depleted multi-charge actions:

| Field | Meaning |
| --- | --- |
| `remainingSeconds` | Time until at least one charge is available (`0` if any remain). |
| `nextChargeInSeconds` | Time until the next charge regenerates. |
| `fullRechargeSeconds` | Time until all charges allowed at the current level are restored. |
| `totalRecastSeconds` | Recharge interval for one charge. |
| `currentCharges` / `maxCharges` | Native current count and current-level maximum. |
| `cooldownReady` | True when at least one charge remains (does not check target or resource conditions). |

Example: a 3-charge ability with a 30 s interval, 10 s after exhausting all charges, reports `remainingSeconds=20`, `nextChargeInSeconds=20`, `fullRechargeSeconds=80`. With 1 charge available, `remainingSeconds=0` and `cooldownReady=true` while another charge regenerates. The tool uses the adjusted interval and current charge count because the raw native gauge includes unspent-charge credit and can reflect a higher-level cap.

Results are capped at 100 rows, ordered by `fullRechargeSeconds`. Only active non-GCD recharges are returned.

## Saved gearsets

`get_gearsets` scans the fixed 100-entry array and returns only `Exists` entries. `NumGearsets` is a count, not the highest occupied index, because deleted or reassigned sets leave holes. Exact and substring name matching scan the same occupied entries (including high IDs), reject ambiguity, and ignore stale names without `Exists`. For the active row, `equipmentMatches` compares saved and equipped item IDs (including HQ encoding); it is `null` for inactive entries or unavailable inventory.

`equip_gearset` requires a JSON integer `gearsetId` (fractional values, booleans, numeric strings and overflow are rejected). `gearsetId` takes precedence over `name`; an omitted or `null` ID enables name lookup.

The tool always invokes the client's equip operation—even if the same set and job are already active—to restore saved items after manual changes. `alreadyActive` reflects only the prior index. Confirmation requires the target index, target job and equipped item IDs to match the saved snapshot (unavailable inventory never confirms). The obsolete belt slot is ignored. Materia, dyes and glamour are not checked by the identity comparison; linked glamour plates apply normally through the client.

## Verification

Build the plugin first, then run `dotnet run --project tests/AbilityGearsetTest` (pass an optional DLL path as the first argument). It checks installed game data for inheritance/role filtering, isolated SDK memory for sparse/stale/ambiguous gearsets, strict ID parsing, charge timing, and equipment identity (including HQ and unavailable inventory).
