# Agent response efficiency

- **Single parameter documentation source**: Tool registration keeps parameter docs in `inputSchema` without duplicating a `Parameters:` block in descriptions. Read the schema and follow every `tools/list.nextCursor`.
- **Compact JSON results**: Ordinary JSON tool results are serialized compactly inside the MCP text content block. Unicode, whitespace inside string values, raw text results, and native image content are preserved.
- **Error signaling**: Handlers returning `Json.ToolError` emit an outer MCP `isError=true` result, matching `ToolException`. An internal marker distinguishes explicit MCP content from ordinary JSON so business data containing `content` or `isError` stays data.
- **Bridge session recovery**: The stdio bridge recovers once from HTTP 400/404 responses whose JSON `error` is exactly `session_required` or `session_not_found`. It initializes a new session, waits for a successful `initialized` acknowledgment, and resends the rejected request once. Other HTTP errors, malformed bodies, text mentions of session codes, and network failures are not replayed; failed recovery returns the original rejection.
- **Opt-in compact UI queries**: Pass `detail="compact"` to `list_addon_elements`.

## Verification

`tests/ProtocolSmokeTest` checks loopback HTTP protocol behavior with fake handlers: sync/async returned errors, ordinary data resembling MCP content, compact JSON, Unicode, schema docs, native images, and mutation gates. `tests/BridgeSmokeTest` checks stdio bridge session deletion, single recovery, failed handshakes/acknowledgments, and non-replayable rejections.
