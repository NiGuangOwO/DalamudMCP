# Agent setup / Agent 接入

DalamudMCP provides live tools, the `dalamud-development` skill provides workflows, and `AGENTS.md` routes project work.

DalamudMCP 提供实时工具，`dalamud-development` Skill 提供工作流，`AGENTS.md` 提供项目入口。

## 1. Connect the MCP server / 连接 MCP

On the same computer as the game, register the endpoint (e.g. Codex):

在与游戏同一台电脑上注册默认端点（以 Codex 为例）：

```powershell
codex mcp add dalamud --url http://127.0.0.1:18777/mcp
codex mcp list
```

Reuse an existing working connection; match custom ports and bearer tokens. Read-only tools work with `AllowMutatingTools` off; follow `tools/list.nextCursor` for the full catalog.

已有连接直接复用，自定义端口或令牌须与插件设置一致。默认只读，读取目录需跟进 `nextCursor`。

## 2. Install or sync the skill / 安装与同步 Skill

MCP initialization guides compatible agents to install/update `dalamud-development` from the running plugin via `get_agent_guidance` (no GitHub access needed; local edits preserved). See [agent-guidance.md](agent-guidance.md).

MCP 握手会引导兼容 Agent 通过 `get_agent_guidance` 从运行插件自动同步 Skill（无需访问 GitHub，保留本地修改），详见 [agent-guidance.md](agent-guidance.md)。

Canonical source: `.agents/skills/dalamud-development/`. To copy manually into another plugin repo (refuses to overwrite an existing folder):

源码位于 `.agents/skills/dalamud-development/`。手动复制到其他插件项目（已有目录时会中止，避免覆盖）：

```powershell
$skillSource = (Resolve-Path '.agents/skills/dalamud-development').Path
$pluginProject = 'C:\path\to\YourPlugin'
if (-not (Test-Path -LiteralPath $pluginProject -PathType Container)) { throw 'Missing project directory.' }
$skillParent = Join-Path $pluginProject '.agents\skills'
$skillTarget = Join-Path $skillParent 'dalamud-development'
if (Test-Path -LiteralPath $skillTarget) { throw 'Skill already exists; merge updates manually.' }
New-Item -ItemType Directory -Path $skillParent -Force | Out-Null
Copy-Item -LiteralPath $skillSource -Destination $skillTarget -Recurse
```

For user-scoped installation across repos, replace `$skillParent` with `Join-Path ([Environment]::GetFolderPath('UserProfile')) '.agents\skills'`. GitHub Releases also ship `dalamud-development-skill.zip`, its manifest, and an offline sync payload.

个人跨项目使用可改用用户目录下的 `.agents\skills`（避免项目级/用户级重名）。GitHub Release 另附 `dalamud-development-skill.zip`、清单与离线同步 payload。

## 3. Configure project routing / 配置项目入口

Merge [dalamud-project.AGENTS.md](dalamud-project.AGENTS.md) into your plugin repo's `AGENTS.md`, keeping your own rules (build config, input limits, commit/push authorization).

将 [dalamud-project.AGENTS.md](dalamud-project.AGENTS.md) 合并到目标插件项目的 `AGENTS.md`，保留项目自身规则。

## 4. Verify discovery / 验证发现

HTTP clients receive `notifications/tools/list_changed` via `GET /mcp` SSE; stdio clients need the updated bridge (see [tool-list-notifications.md](tool-list-notifications.md)). In Codex, confirm `dalamud-development` is listed (`$dalamud-development` invokes it explicitly).

HTTP 客户端通过 `GET /mcp` SSE 接收目录变化通知，stdio 用户需更新桥接程序（见 [tool-list-notifications.md](tool-list-notifications.md)）。在 Codex 中确认已列出 `dalamud-development`（可用 `$dalamud-development` 显式调用）。

References / 官方参考: [Skill discovery](https://learn.chatgpt.com/docs/build-skills) · [Skills with MCP](https://developers.openai.com/plugins/concepts/skills) · [MCP and AGENTS](https://developers.openai.com/learn/docs-mcp)
