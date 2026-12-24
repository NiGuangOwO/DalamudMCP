<div align="center">
  <img src="src/DalamudMCP/images/icon.png" width="112" height="112" alt="DalamudMCP 水晶与连接节点标志" />
  <h1>DalamudMCP</h1>
  <p><strong>让 AI 助手连接 FFXIV，辅助插件开发与游戏内调试。</strong></p>
  <p>读取实时状态 · 调试游戏界面 · 确认实际运行的插件构建</p>
  <p>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/releases/latest"><img src="https://img.shields.io/github/v/release/NiGuangOwO/DalamudMCP?style=flat-square&amp;color=0891b2" alt="最新版本" /></a>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/releases"><img src="https://img.shields.io/github/downloads/NiGuangOwO/DalamudMCP/total?style=flat-square&amp;color=16a34a" alt="GitHub Release 下载量" title="GitHub Release 附件下载请求总数" /></a>
    <a href="https://github.com/NiGuangOwO/DalamudMCP/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflows/build.yml/badge.svg" alt="构建状态" /></a>
    <a href="src/DalamudMCP/DalamudMCP.csproj"><img src="https://img.shields.io/badge/Dalamud_API-15-6366f1?style=flat-square" alt="Dalamud API 15" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT 许可" /></a>
  </p>
  <p><a href="README.md">English</a> · <strong>简体中文</strong></p>
  <p><a href="#快速开始">快速开始</a> · <a href="#示例任务">示例任务</a> · <a href="docs/tool-reference.zh-CN.md">工具参考</a> · <a href="#文档导航">文档导航</a></p>
</div>

---

**DalamudMCP** 是一个 [Dalamud](https://github.com/goatcorp/Dalamud) 插件，通过本地 [Model Context Protocol](https://modelcontextprotocol.io) 服务将 AI 助手连接到正在运行的 **FINAL FANTASY XIV** 客户端。

## 能力概览

| 场景 | 提供的工具 |
| --- | --- |
| **游戏状态** | 角色、对象、小队、物品栏、任务、技能冷却与本地化 Excel 数据。 |
| **界面调试** | 原生界面文字、节点树、回调、Dear ImGui 布局/输入、截图与裁剪。 |
| **插件检查** | 已安装版本、命令帮助、公开界面入口、IPC 与 Dalamud 日志。 |
| **构建核验** | 比对 DLL 与运行中程序集的 MVID，等待自动重载就绪。 |
| **记录与抓包** | 事件、后台战斗归档与有界区域 IPC 网络包诊断。 |
| **运行时探索** | 服务/成员发现、FFXIVClientStructs 布局、受保护内存访问与扫描。 |

状态变更、输入、方法调用与 hook 需手动开启 `AllowMutatingTools`（默认关闭）。

## 快速开始

需要**运行中的 FFXIV（已启用 Dalamud）**及**同一台电脑**上的 MCP 客户端。源码构建与 stdio 桥接程序需要 **.NET 10**。

### 1. 安装插件

在 Dalamud 自定义插件仓库中添加：

```text
https://raw.githubusercontent.com/NiGuangOwO/DalamudPlugins/main/pluginmaster.json
```

1. 输入 `/xlsettings` → **Experimental → Custom Plugin Repositories**，添加地址并保存。
2. 输入 `/xlplugins`，刷新列表，安装 **NiGuangOwO** 的 **DalamudMCP**。
3. 输入 `/dalamudmcp` 打开设置，或 `/dalamudmcp status` 查看监听状态。

默认监听 **`http://127.0.0.1:18777/mcp`**（随插件自动启动）。

### 2. 连接 AI 客户端

支持 **Streamable HTTP** 的客户端：

```json
{
  "mcpServers": {
    "dalamud": {
      "type": "http",
      "url": "http://127.0.0.1:18777/mcp"
    }
  }
}
```

设置鉴权令牌后需附带 `Authorization: Bearer <token>`。

<details>
<summary>Codex CLI</summary>

```powershell
codex mcp add dalamud --url http://127.0.0.1:18777/mcp
codex mcp list
```

自定义端口或令牌详见 [Agent 接入](docs/agent-setup.md)。

</details>

<details>
<summary>仅支持 stdio 的客户端</summary>

使用 .NET 10 SDK 构建配套桥接程序：

```powershell
dotnet build bridge/DalamudMcpBridge/DalamudMcpBridge.csproj -c Release
```

```json
{
  "mcpServers": {
    "dalamud": {
      "command": "C:\\path\\to\\DalamudMCP\\bridge\\DalamudMcpBridge\\bin\\Release\\net10.0\\dalamud-mcp-bridge.exe"
    }
  }
}
```

支持 `--port`、`--url`、`--token` 及 `DALAMUD_MCP_*` 环境变量，详见[连接选项](docs/configuration.zh-CN.md#仅支持-stdio-的客户端)。

</details>

### 3. 检查连接

```powershell
Invoke-RestMethod http://127.0.0.1:18777/health
```

向 Agent 发送：

```text
先检查客户端和当前角色状态，再读取当前打开的游戏界面文字。
不要点击任何控件，也不要修改设置。
```

## 示例任务

- **分析界面回调**：*“检查当前 addon，找到目标按钮节点和注册事件，说明测试回调前还缺哪些契约信息。”*
- **核验开发构建**：*“检查 `<DLL 路径>` 的开发插件；若开启自动重载，等待运行构建与 DLL 一致后读取日志。”*
- **发现插件入口**：*“通过 MCP 查看 `<插件名>` 的已加载版本和命令帮助。”*

内置的 [`dalamud-development` Skill](.agents/skills/dalamud-development/SKILL.md) 封装了上述流程。兼容 Agent 会在连接时自动同步（保留本地修改），详见 [Agent 接入](docs/agent-setup.md)与[技能同步](docs/agent-guidance.md)。

## 权限与边界

- **默认只读。** `AllowMutatingTools` 默认关闭，同时控制 `tools/list` 与 `tools/call`。
- **仅监听本机。** 绑定 `127.0.0.1`（可选鉴权令牌；留空时其他本地进程也可访问）。
- **兼容性依赖运行构建。** 原生布局、回调与 hook 随游戏/SDK 变化；网络捕获仅支持已检查的国服构建，`Managedhook` 需宿主提供兼容的 0Harmony。

## 文档导航

| 主题 | 文档 |
| --- | --- |
| 配置与连接 | [configuration.zh-CN.md](docs/configuration.zh-CN.md) |
| 工具参考 | [tool-reference.zh-CN.md](docs/tool-reference.zh-CN.md) |
| Agent 接入与技能同步 | [agent-setup.md](docs/agent-setup.md) · [agent-guidance.md](docs/agent-guidance.md) |
| 界面与 ImGui | [addon-queries.md](docs/addon-queries.md) · [addon-text.md](docs/addon-text.md) · [imgui-input.md](docs/imgui-input.md) |
| 运行时与插件发现 | [runtime-explorer.md](docs/runtime-explorer.md) · [runtime-plugin-discovery.md](docs/runtime-plugin-discovery.md) |
| 日志与物品 | [dalamud-logs.md](docs/dalamud-logs.md) · [item-holdings.md](docs/item-holdings.md) |
| 战斗与网络 | [combat-recording.md](docs/combat-recording.md) · [network-packets.md](docs/network-packets.md) · [packet-schemas.md](docs/packet-schemas.md) |
| 构建与发布 | [development.zh-CN.md](docs/development.zh-CN.md) · [releasing.md](docs/releasing.md) |

`tools/list` 通过 `nextCursor` 分页；权限变化或重载后需刷新全部分页，详见[目录通知](docs/tool-list-notifications.md)。

## 常见问题

| 现象 | 排查方式 |
| --- | --- |
| 无法连接 | 确认游戏/插件已运行，检查 `/dalamudmcp status`，核对端口和令牌。 |
| 缺少工具 | 检查 `AllowMutatingTools`，读取全部 `tools/list.nextCursor` 分页并刷新客户端目录。 |
| 看不到更新 | GitHub 索引缓存可能滞后几分钟，稍后刷新插件安装器。 |
| 仍是旧构建 | 用 `dev_plugin_query(action=state)` 对比文件与运行 MVID；开启自动重载时使用 `dev_plugin_query(action=wait)`。 |

## 参与开发

```powershell
git clone https://github.com/NiGuangOwO/DalamudMCP.git
cd DalamudMCP
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Debug
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Release
```

默认优先选择国服 Dalamud 目录，其次 SDK 默认路径（可通过 `DALAMUD_HOME` 覆盖）。详见 [development.zh-CN.md](docs/development.zh-CN.md) 与 [releasing.md](docs/releasing.md)。

## 许可

DalamudMCP 原创源码采用 [MIT 许可证](LICENSE)。

内嵌的第三方数据及运行时依赖仍遵循各自的独立许可：
- `FFXIVOpcodes`、`FFXIVClientStructs`、`ECommons`：MIT
- `elpis` 包体结构：GPL-3.0-only
- `ffxiv-opcode-worker` 别名目录：AGPL-3.0
- Dalamud 运行时与 SDK：GPL-3.0

完整声明见 [src/DalamudMCP/Network/Data/](src/DalamudMCP/Network/Data/) 与 [src/DalamudMCP/licenses/](src/DalamudMCP/licenses/)。

[提交问题](https://github.com/NiGuangOwO/DalamudMCP/issues) · [发行版](https://github.com/NiGuangOwO/DalamudMCP/releases)
