# 内置包体结构 / Bundled packet schemas

`network_packet_schema` 查询内置 elpis 结构；`network_capture_parse` 对已捕获字节应用结构。两者均为只读工具，不安装 hook、不联网、不执行 JavaScript。

```json
{"name":"network_packet_schema","arguments":{"contains":"NpcYell"}}
{"name":"network_packet_schema","arguments":{"name":"NpcYell"}}
{"name":"network_capture_parse","arguments":{"sessionId":"<session>","packetId":1,"count":40}}
```

自动选型使用捕获固定的 opcode 表，按唯一 `opcodeName`、FFXIVOpcodes 显式别名和区域 IPC 收发方向匹配；未知、歧义或缺失结构会直接返回对应状态。传入精确 `schemaName` 可手动指定同方向区域结构（`selection=caller_selected`）。

发送布局自动跳过 32 字节、接收布局跳过 16 字节。字段返回 `name`、`offset`、`payloadOffset`、`length`、`available` 和值，支持嵌套对象、固定数组、整数、浮点、UTF-8、原始字节和 bitset；64 位整数与非有限浮点用字符串。枚举附 `enumNames`，定点转换保留原始 `value` 并附 `displayValue`。缺失字节、无效 UTF-8 和不支持的转换显式标出。

分页最多 128 行（默认 40），用 `nextCursor` 继续。上限：展开 8192 行、深度 16、单字段 4096 字节。完整性由 `expansionLimited` 和 `allFieldsAvailable` 表示；长度状态区分 `short_payload`、`truncated_capture` 和 `decoded_unverified`。条件显示/条目有效性规则仅保留元数据（`conditionalDisplayApplied=false`、`condition`、`structureCondition`），EXD 引用只返回 db 元数据。

快照来源为 npm `@ffcafe/elpis-network@0.1.0` 和 `@ffcafe/elpis-struct@0.1.0`，共 177 项包映射、218 个可达结构；170 项含区域方向和名称目录元数据（接收 157、发送 13），其余 7 个 Fellowship 结构仅供查询。

运行 `python tools/import-elpis.py`（需要 Python、PyYAML、Node >=22）可重现快照；脚本校验固定 tarball SHA-512 和目录 SHA-256，不运行 npm 生命周期脚本。插件运行时只读嵌入 JSON。元数据见工具 `catalog`。

来源：[elpis](https://github.com/thewakingsands/elpis)（GPL-3.0-only）、[opcode-worker 固定目录](https://github.com/zhyupe/ffxiv-opcode-worker/blob/06df8d0ddf52e230c73826006cfbc50e6c2891a6/packets.yaml)（AGPL-3.0），保留 FFXIVClientStructs（MIT）声明；许可全文嵌入程序集并随 ZIP `licenses/` 分发。

## 在线检查更新

只读工具 `network_packet_schema_check_updates` 接受 `{}` 或 `{"force":true}`（跳过缓存），无需登录或变更权限：

- `packages`：比较已安装版本与 npm `latest` 及 SHA-512（`publishedUpdateAvailable`、`packageArtifactChanged`、`latestPackageVersionsAligned`）。
- `referenceStructures`：下载固定 GitHub 源码 ZIP，仅计算包结构目录内容摘要与审阅基线比较（`referenceChanged`）。
- `aliasCatalog`：比较 opcode-worker 目录文件 SHA-256。
- 每个来源独立报告 `status/error`，总体 `complete/partial/failed`；未知比较返回 `null`。成功缓存 5 分钟，部分/失败缓存 30 秒，拒绝并发重复检查。

四个固定 HTTPS GET 在游戏线程外并行执行，总期限 10 秒：元数据每项 ≤1 MiB；源码 ZIP ≤2 MiB、4096 条目、512 目录文件、单文件 ≤1 MiB、解压总计 ≤8 MiB，仅内存读取，ASCII 相对路径，无重定向、无自定义 URL、无凭据。始终返回 `applied=false` 和 `compatibilityVerified=false`。

目录基线摘要算法：对目录内各文件计算小写 SHA-256，按 ASCII 相对路径排序，拼接 `relativePath + NUL + fileHash + LF` 的 UTF-8 字节后再次计算 SHA-256。

## English

`network_packet_schema` inspects bundled elpis definitions; `network_capture_parse` applies them to captured bytes. Both are read-only, with no hooks, HTTP, or JS execution.

Auto-selection matches the capture's pinned opcode name, explicit FFXIVOpcodes alias, and zone direction; unknown, ambiguous, or missing entries return explicit status. Passing an exact `schemaName` overrides selection within the same direction (`selection=caller_selected`). Header offsets are skipped automatically (send 32, receive 16).

Output fields include `name`, `offset`, `payloadOffset`, `length`, `available`, values, `enumNames`, and fixed-point `displayValue`. 64-bit integers and non-finite floats serialize as strings. Limits: 128 fields/page (default 40, `nextCursor`), 8192 expanded rows, depth 16, 4096 bytes/field. Status distinguishes `short_payload`, `truncated_capture`, and `decoded_unverified`; `expansionLimited` and `allFieldsAvailable` report completeness. Conditional rules (`conditionalDisplayApplied=false`, `condition`, `structureCondition`) and EXD references are metadata only.

Pinned npm packages: `@ffcafe/elpis-network@0.1.0` and `@ffcafe/elpis-struct@0.1.0` (177 packet mappings, 218 reachable structures; 170 with direction/alias metadata: 157 receive, 13 send; 7 Fellowship schemas query-only). Rebuild with `python tools/import-elpis.py` (Python, PyYAML, Node >=22); runtime reads embedded JSON only. Licenses (GPL-3.0-only elpis, AGPL-3.0 opcode-worker, MIT FFXIVClientStructs) ship in `licenses/`.

### Online update checks

Read-only `network_packet_schema_check_updates` (`{}` or `{"force":true}`) requires no login or mutation gate. It runs four parallel fixed HTTPS GETs off the game thread (10s deadline; metadata ≤1 MiB each; source ZIP ≤2 MiB, 4096 entries, 512 directory files, 1 MiB/file, 8 MiB uncompressed, in-memory only, no redirects/custom URLs/credentials). Results report per-source `status/error`, overall `complete/partial/failed`, and cache 5 min on success / 30 s on partial/failure. `applied=false` and `compatibilityVerified=false` are always set.

## 插件加载时检查 / Per-load checks

`CheckNetworkUpdatesOnLoad` 默认 `true`（可在设置中关闭，下次加载生效）。每个插件实例后台并行执行一次 schema 检查和 opcode JSON 检查，不阻塞游戏线程、不依赖登录或客户端连接。schema 仅报告；opcode 仅在开始和应用时变更权限都开启的情况下发布更新与缓存（关闭时仅只读检查并返回 `reason=mutation_gate_closed`）。

结果写入 Dalamud 日志并记录在 `network_capture_status.startupUpdates`（顶层 `completed` 表示结束，需检查子项状态）。无自动重试或定时轮询；监听器重启和重连不会重发。卸载时取消网络任务，不发布迟到结果。

`CheckNetworkUpdatesOnLoad` defaults to `true` (effective on next load). Each plugin instance runs one background check (schema + opcode in parallel) off the game thread. Opcode updates apply only if mutation access is enabled at both start and application; otherwise the check reports `mutation_gate_closed`. Outcomes appear in logs and `network_capture_status.startupUpdates`. Unload cancels pending requests without publishing late results.
