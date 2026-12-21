# Dalamud runtime logs

`get_dalamud_log` reads Dalamud and plugin diagnostic logs separately from game chat (`get_chat_log`). It is read-only and works at the login screen. It passively subscribes to the installed SDK's managed console log sink without changing log levels, reading files, or installing native hooks. If the SDK event shape changes, it returns `available=false` with `reason`.

```json
{"name":"get_dalamud_log","arguments":{"count":50,"minLevel":"Warning"}}
```

## Filters and levels

- `source`: case-insensitive substring on Serilog `SourceContext` (max 256 chars); missing sources remain empty.
- `contains`: case-insensitive substring on rendered message and exception (max 256 chars).
- `minLevel`: `Verbose`, `Debug`, `Information`, `Warning`, `Error`, `Fatal`.

## Pagination and retention

For live polling, pass the previous response's `streamId` and `nextAfterId` as `afterId`. Drain `hasMore` pages before waiting for new entries. Do not use `lastId` as a cursor—it is a buffer watermark and can skip unreturned entries. Filtered-out entries advance the cursor; keep filters constant across a polling sequence, or restart from `afterId=0` to re-query retained history. Concurrent readers hold independent cursors.

- Retains the latest 1000 entries since plugin load (including while the listener is stopped), with no file backfill. Overwritten entries trigger `historyLost=true` when a nonzero cursor falls behind.
- Initial reads start at the oldest retained entry.
- Plugin reload resets the buffer and `streamId`; a mismatched `streamId` is rejected. Omit both cursor fields to restart.
- `count`: 1–200 (default 100). Message/exception capped at 4096 chars, `source` at 256 (`truncated` marks clipped entries). Page budget: 64000 chars of entry JSON plus separators and metadata.
- Entry fields: monotonic `id`, Unix-ms `timestamp`, `level`, `source`, `message`, `exception`.
- Logs below Dalamud's configured level are not captured. Log callbacks never emit new logs; unloading unsubscribes.

## Validation

`dotnet run --project tests/DalamudLogTest` exercises the SDK event, filtering, pagination, concurrency, retention, size limits, reload guards, and disposal. `PluginLoadTest` checks registration.
