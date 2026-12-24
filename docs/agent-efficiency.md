# Agent response efficiency

- **Single parameter documentation source**: Tool registration keeps parameter docs in `inputSchema` without duplicating a `Parameters:` block in descriptions. Read the schema and follow every `tools/list.nextCursor`.
- **Compact JSON results**: Ordinary JSON tool results are serialized compactly inside the MCP text content block. Unicode, whitespace inside string values, raw text results, and native image content are preserved.
- **Error signaling**: Handlers returning `Json.ToolError` emit an outer MCP `isError=true` result, matching `ToolException`. An internal marker distinguishes explicit MCP content from ordinary JSON so business data containing `content` or `isError` stays data.
- **Bridge session recovery**: The stdio bridge recovers once from HTTP 400/404 responses whose JSON `error` is exactly `session_required` or `session_not_found`. It initializes a new session, waits for a successful `initialized` acknowledgment, and resends the rejected request once. Other HTTP errors, malformed bodies, text mentions of session codes, and network failures are not replayed; failed recovery returns the original rejection.
- **Opt-in compact UI queries**: Pass `detail="compact"` to `list_addon_elements`.
- **Compact default exposure & toolsets**: By default, `compact` mode exposes 15 core tools plus `search_tools`, `invoke_tool`, and `manage_toolsets` instead of all 205 tools. `search_tools` returns schemas automatically for exact `names` or <=5 matches (capped at 10) and respects `AllowMutatingTools`. `invoke_tool` executes hidden permitted tools through the same mutation gate. Override per session via `?mode=full` / `?toolsets=<csv>` or bridge `--mode` / `--toolsets`.
- **Slim tool annotations & schemas**: `ToJson()` emits only `readOnlyHint` and `destructiveHint` inside `annotations` (dropping duplicate `annotations.title`, default `openWorldHint: true`, and `idempotentHint`).

## Verification

`tests/ProtocolSmokeTest` checks loopback HTTP protocol behavior with fake handlers: sync/async returned errors, ordinary data resembling MCP content, compact JSON, Unicode, schema docs, native images, mutation gates, exposure modes, `search_tools`/`invoke_tool`/`manage_toolsets`, and slim annotations. `tests/BridgeSmokeTest` checks stdio bridge session deletion, single recovery, failed handshakes/acknowledgments, non-replayable rejections, and exposure query preservation across re-handshake.
