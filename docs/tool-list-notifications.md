# Tool catalog notifications / 工具目录变化通知

Initialization advertises `capabilities.tools.listChanged=true`. The server sends this JSON-RPC notification (no id, no reply expected):

握手声明 `capabilities.tools.listChanged=true`，服务端发送以下无 `id` 的标准通知：

```json
{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}
```

## Changes and delivery / 检测与发送

- Visible tool add/remove, `ToolRegistry.Replace` metadata/schema changes, and `NotifyChanged` after in-place schema edits invalidate affected sessions. Identical metadata, hidden-tool changes, and edits outside a session's active toolsets do not notify.
- While running, the listener checks the mutation gate and default exposure config (`ToolExposureMode`/`EnabledToolsets`) every 100 ms (independent of requests); toggling them notifies sessions whose effective catalog changes.
- Calling `manage_toolsets` (`enable`/`disable`/`reset`) notifies only the calling session when its exposed tool list changes.
- Every initialized session whose catalog hash changed receives an invalidation; changes during handshake defer until `notifications/initialized`.
- At most one unread notification is coalesced per session. On HTTP SSE reconnect, unfetched invalidations are re-sent.
- Stop, delete, expiry, and dispose close session channels; restarts invalidate old session IDs. Notifications never bypass auth or the mutation gate.

- 可见工具增删、`ToolRegistry.Replace` 元数据/Schema 更新及原位修改后调用 `NotifyChanged` 会使受影响会话失效；相同内容、隐藏工具及未激活工具集的变化不通知。
- 监听期间每 100ms 检查外部写入权限开关与默认暴露配置（`ToolExposureMode`/`EnabledToolsets`）；切换仅通知实际目录变化的会话。
- 调用 `manage_toolsets`（`enable`/`disable`/`reset`）时，仅在暴露列表变化时通知当前会话。
- 握手期间的变化延迟到 `notifications/initialized` 后发送；每会话最多合并一条未读通知，HTTP SSE 重连时未重新读取的失效会重发。
- 停止、删除、过期、卸载关闭会话通道，重启后旧会话 ID 失效；不绕过鉴权与写入权限。

## HTTP and legacy SSE / HTTP 与旧版 SSE

After initialization, HTTP clients open `GET /mcp` with `Accept: text/event-stream`, `Mcp-Session-Id`, `Mcp-Protocol-Version`, and the bearer token (when configured). Legacy `/sse` + `/messages` uses its existing stream. Supported protocol revisions: `2025-06-18`, `2025-03-26`, `2024-11-05`.

On notification, invalidate the cached catalog and re-fetch **all** `tools/list` pages (never splice a fresh first page into stale later pages).

HTTP 客户端初始化后携带上述头部打开 `GET /mcp` 持续读取 SSE；旧版 `/sse` + `/messages` 使用既有流。收到通知后丢弃缓存并重新拉取**全部** `tools/list` 分页。

## stdio bridge / stdio 桥接

Use `dalamud-mcp-bridge.zip` from Releases (.NET 10) or build `bridge/DalamudMcpBridge`. It opens an authenticated event stream after client initialization, forwards notifications to stdout serialized with responses, reconnects on session changes, re-handshakes when the notification endpoint explicitly rejects a stale session (emitting an invalidation), and cancels the stream on stdin EOF. Tool calls still replay only after explicit pre-dispatch session rejections. Older bridge binaries cannot deliver unsolicited notifications.

使用 Release 中的 `dalamud-mcp-bridge.zip`（.NET 10）或自行编译 `bridge/DalamudMcpBridge`。新版在初始化后建立带鉴权的事件流，与响应串行转发至 stdout；会话变更时重连，旧会话被通知端点明确拒绝时重新握手并提示刷新，stdin EOF 时取消流。工具调用仅在明确的派发前会话拒绝后重试。旧版桥接不支持主动通知。
