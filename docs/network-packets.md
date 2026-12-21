# 网络包诊断 / Network packet diagnostics

七个实验工具用于被动观察游戏进程内的 **区域连接 IPC 消息**（非 TCP/PCAP 抓包，不覆盖登录大厅或全部聊天通道）。不会构造或重发消息。

Seven experimental tools passively observe in-process **zone IPC messages** (not TCP/PCAP, lobby traffic, or every chat channel). They do not construct or resend messages.

## 流程 / Workflow

1. 先调用 `get_client_state {}`、`get_local_player {}` 和 `network_capture_status {}`。需要登录、本地角色和变更权限；检查 `hooks.supported`、`unavailableReason` 和两种包头布局。状态查询不安装 hook。
2. `network_capture_start {"direction":"both","durationSeconds":10,"maxPackets":1000,"maxBytesPerPacket":512}`。`opcodes` 最多 64 个 0–65535 整数，空或省略表示全部；未知 opcode 也可捕获。存在活动捕获时拒绝替换；新场会替换上一场内存数据。
3. `network_capture_list {"sessionId":"...","count":30}`。按 `lastId` 作为下一页 `afterId` 翻页（最多 100 条），支持方向和 opcode 筛选。读取不消耗缓存；活动捕获时 `hasMore` 仅反映当前已有数据。
4. `network_capture_read {"sessionId":"...","packetId":1,"offset":0,"count":256}`。每次最多返回 1024 字节 hex 及带绝对偏移的 hex/ASCII 行，按 `nextOffset` 翻页。`declaredLength` 为入口长度，`capturedLength` 为实际复制长度，`truncated=true` 表示尾部未捕获。
5. `network_capture_decode` 按调用方声明字段解析缓存；`network_capture_compare` 比较同场两包（每页最多 256 字节位置）。
6. `network_capture_stop {"sessionId":"..."}` 提前结束捕获。重复停止幂等，数据仍可读。关闭变更权限、登出、到期、达到容量或卸载会自动停止并清理 hook；状态查询观察到到期时也会同步清理 hook。卸载清空数据。

Start with `get_client_state`, `get_local_player`, and `network_capture_status`, then start a short filtered capture. Pass the returned `sessionId` to list, read, decode, compare, and stop. Packet IDs are session-scoped. List reads do not drain the buffer. Ended status snapshots reconcile hook cleanup synchronously before returning. Captured bytes remain readable with mutation access disabled until replaced or unloaded.

## 字段解析 / Field decoding

```json
{
  "sessionId": "copy-from-status",
  "packetId": 1,
  "baseOffset": 16,
  "fields": [
    {"name":"candidateId","type":"u32","offset":0,"endian":"little"},
    {"name":"candidateValues","type":"u16","offset":4,"count":4},
    {"name":"raw","type":"hex","offset":12,"count":16}
  ]
}
```

`baseOffset` 默认 0，不自动跳过包头。支持 `u8/i8/u16/i16/u32/i32/u64/i64/f32/f64/bool/hex/utf8`，每次 1–64 个字段，每字段 `count` 1–256（标量为元素数，hex/utf8 为字节数），总计最多 4096 字节，支持 little/big endian。64 位整数用十进制字符串，非有限浮点用字符串。越界字段和非法 UTF-8 标为不可用，不补零，不解引用原生指针。`semanticsVerified=false` 表示字段含义由调用方声明。

No header is skipped automatically. Up to 64 fields / 4096 interpreted bytes are supported with explicit byte order. 64-bit integers and non-finite floats serialize as strings. Missing bytes and invalid UTF-8 remain unavailable without zero-filling or dereferencing native pointers.

## 原生布局 / Native layouts

- **发送 / Send — `zone_send_call_header32`**：32 字节内部调用头（非线上 TCP 头）+ 负载。opcode 在 `+0`（uint32 限至 uint16），`+8` 的 uint64 为 `16 + payloadLength`，实际可复制范围 `ipcLength + 16`，负载从偏移 **32** 开始。
- **接收 / Receive — `zone_received_ipc_header16`**：在 `ZoneClient` 出队后、派发/释放前读取结果包装器 `+0x10` 描述符（`+0x30` uint64 长度、`+0x38` IPC 数据指针、`+0x20` 目标 ID）。复制 IPC 头和负载；opcode 在 `+2`，负载从偏移 **16** 开始。

All read/decode/compare offsets are relative to the stored layout above.

通过当前 SDK 解析 `ZoneClient.SendPacket`，由其前置包装器定位接收出队入口。安装前校验两个包装器、相对跳转、包布局相关指令和可执行内存（优先使用 SDK 原始搜索副本），hook 链由 SDK 管理。地址按客户端动态解析；不以 PE 指纹或 SDK MVID 判定兼容性。失败时拒绝安装并写入 `hooks.unavailableReason`。布局依据见 [ABI evidence](../research/network-packets-2026-11-01/abi-evidence.md)。

Entry points are resolved dynamically per client via `ZoneClient.SendPacket` and its preceding wrapper. Both wrappers, relative branch targets, packet-layout instructions, and executable memory are validated before hooking. Failures refuse capture and populate `hooks.unavailableReason`.

## 上限与测试 / Limits and tests

- 时长 1–120 秒（默认 10）；包数 1–4096（默认 1000）；单包 32–4096 字节（默认 512）；总缓存 8 MiB；原生声明长度上限 1 MiB。达限即停，不覆盖旧包。
- hook 内仅做有界元数据读取、过滤和复制。缓存繁忙计入 `contentionDroppedPackets`，非法/不可读输入计入 `invalidPackets`。
- 离线测试：`dotnet run --project tests/NetworkPacketTest -c Release` 和 `tests/PluginLoadTest`。

## Opcode 名称映射 / Opcode name mapping

数据源固定为 [FFXIVOpcodes JSON](https://cdn.jsdelivr.net/gh/karashiiro/FFXIVOpcodes@latest/opcodes.min.json)，内置快照并异步加载本地缓存。默认每次插件加载后在后台联网检查一次；变更权限开启时校验并应用更新，关闭时仅报告差异。`network_opcode_refresh {}`（需要变更权限）在游戏线程外下载最多 1 MiB、超时 10 秒，无 URL/路径参数；失败保留旧映射，错误见 `network_capture_status.opcodeCatalog`。

按 **region + direction + opcode** 查找。捕获按当前世界的数据中心选表（CN 用 CN；日/美/欧/大洋洲用 Global）；地区未知时仍可按数字抓包。发送查 `ClientZoneIpcType`，接收查 `ServerZoneIpcType`。

```json
{"region":"CN","direction":"receive","opcodes":[408,872,65535]}
```

只读工具 `network_opcode_lookup` 另支持 `contains`、`cursor`、`count`（1–100）以及 Global/CN/KR/TW。包元数据包含 `opcodeName`、`opcodeNames`、`opcodeMappingStatus`（`named_unverified_version`/`unknown`/`ambiguous`）、`opcodeRegion`、`opcodeTableVersion`；场次 `opcodeMapping` 记录来源 URL、SHA-256、载入来源和时间。每个捕获开始时固定不可变快照。第三方表版本与语义均未针对当前补丁认证（`versionMatch=unverified`）。

Fixed source: FFXIVOpcodes JSON with bundled snapshot, async last-good cache, and one background check per load (applied only when mutation access is enabled). `network_opcode_refresh` fetches up to 1 MiB in 10s off the game thread. Lookups scope by region, direction (`ClientZoneIpcType`/`ServerZoneIpcType`), and opcode; `network_opcode_lookup` supports explicit IDs, `contains`, and paging. Each capture pins its own immutable mapping snapshot.

- Snapshot SHA-256: `33030F2AF9B718BFCF012A7E7970DA287617641F26585F84B5A8289DC892F7B0`
- License: [MIT](../src/DalamudMCP/Network/Data/FFXIVOpcodes.LICENSE)
- Packet body schemas: [packet-schemas.md](packet-schemas.md)
- Startup check behavior: `CheckNetworkUpdatesOnLoad` (default true) and `network_capture_status.startupUpdates`, documented in [packet-schemas.md](packet-schemas.md).
