# Agent skill synchronization / Agent 技能同步

The running plugin embeds `dalamud-development`, a stdlib Python updater, and historical pristine baselines. MCP initialization advertises the current content revision so compatible agents keep the active skill aligned without GitHub access or server-side disk writes.

运行中的插件内置 `dalamud-development`、仅依赖 Python 标准库的同步器及历史原版指纹。MCP 握手公布当前内容修订号，引导兼容 Agent 在不访问 GitHub、不由游戏进程写客户端磁盘的情况下保持同步。

## Client flow / 客户端流程

1. Call `get_agent_guidance` (pass managed `knownRevision` if available). Returns `manifest`, `revisionMatches`, `instructions`, and `clientInstallState="unknown"`.
2. If missing or stale, call with `includeBundle=true`. Save the JSON payload and `updaterScript` to temp files, and verify the script's SHA-256 against `manifest.files["scripts/sync_skill.py"]`.
3. Run `python <updater.py> --payload <payload.json> --target <skill-dir> --apply` (omit `--apply` to dry-run). Target must be named `dalamud-development` (default on Codex if absent: `~/.agents/skills/dalamud-development`).
4. On `installed`, `updated`, or `current`, read the resulting `SKILL.md`. On conflict or without local execution, read `get_agent_guidance(file="SKILL.md")` for the session and report once.

1. 调用 `get_agent_guidance`（有受管副本时传 `knownRevision`），返回清单、比较结果与指引（`clientInstallState="unknown"`）。
2. 缺失或过期时传 `includeBundle=true`，将 JSON 和 `updaterScript` 存为临时文件，核对脚本 SHA-256 与 `manifest.files["scripts/sync_skill.py"]` 一致。
3. 执行 `python <updater.py> --payload <payload.json> --target <skill-dir> --apply`（省略 `--apply` 仅检查）。目标目录名必须为 `dalamud-development`（Codex 无现有副本时默认 `~/.agents/skills/dalamud-development`）。
4. 状态为 `installed`/`updated`/`current` 后阅读 `SKILL.md`。冲突或无本地执行权限时，调用 `get_agent_guidance(file="SKILL.md")` 供本次会话使用并报告一次。

## Safety & preservation / 安全与保留

- Validates ZIP bytes, file hashes, content-derived revision, paths, and size budgets before writing (recognizes CRLF/BOM differences). Rejects symlinks/junctions, traversal, duplicates, and reserved Windows names.
- `.dalamud-mcp-guidance.json` tracks managed hashes. Unchanged managed and known pristine legacy copies upgrade automatically; local edits/deletions, unknown/newer revisions, collisions, and this repo's canonical source are never overwritten. Unmanaged extra files are preserved.
- Individual file writes are atomic with best-effort rollback on ordinary write errors (not whole-directory crash atomic).

- 写入前校验 ZIP、每文件哈希、内容修订、路径与容量（兼容 CRLF/BOM）；拒绝符号链接、路径穿越、重复路径和 Windows 保留名。
- `.dalamud-mcp-guidance.json` 记录受管哈希。未改动的受管副本与已知旧版自动升级；本地修改/删除、未知/较新修订、文件冲突及本仓库源码永不覆盖，其他非受管文件保留。
- 按文件原子替换并在普通写失败时尽力回滚。

## Publication / 发布

1. Before editing a released skill, run `python build/update-guidance-baselines.py` to record prior pristine fingerprints.
2. Run `dotnet run --project tools/AgentGuidancePack -- <plugin-version> <output-dir>` to emit `dalamud-development-skill.zip`, `dalamud-development.manifest.json`, and `dalamud-development.payload.json` for GitHub Release assets.
3. Content revisions and ZIPs are deterministic and change only when skill files change.

1. 修改已发布 Skill 前，运行 `python build/update-guidance-baselines.py` 记录旧版指纹。
2. 运行 `dotnet run --project tools/AgentGuidancePack -- <plugin-version> <output-dir>` 生成 `dalamud-development-skill.zip`、`dalamud-development.manifest.json` 和 `dalamud-development.payload.json`，随 GitHub Release 发布。
3. 修订号与 ZIP 仅随 Skill 文件变化而改变。
