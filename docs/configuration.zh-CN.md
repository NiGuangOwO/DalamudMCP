# 配置与连接

[English](configuration.md) | 简体中文 · [返回 README](../README.zh-CN.md)

## 设置项

通过 `/dalamudmcp` 或插件安装器按钮打开 **DalamudMCP** 设置窗口。

| 设置 | 默认值 | 说明 |
| --- | --- | --- |
| `Enabled` | `true` | 启用 HTTP 监听器。 |
| `AutoStart with the plugin` | `true` | 插件加载时自动启动监听器。 |
| `插件加载时检查网络包定义更新` | `true` | 每次加载后台检查包结构来源与 opcode JSON（应用 opcode 需变更权限）。 |
| `Port` | `18777` | 本机 TCP 端口（1024–65535），被占用时回退至系统分配端口。 |
| `Framework timeout (s)` | `10.0` | 框架线程调用超时（0.5–120 秒）。 |
| `Allow mutating tools` | `false` | 开放可修改游戏或插件状态的工具。 |
| `工具暴露模式`（`ToolExposureMode`） | `compact` | `compact`（核心 + `search_tools`/`invoke_tool`/`manage_toolsets`）、`toolsets`（核心 + 勾选组 + `search_tools`/`manage_toolsets`）或 `full`（全部工具）。 |
| `默认启用的工具集`（`EnabledToolsets`） | 空 | `compact` 或 `toolsets` 模式下默认额外暴露的可选分组（`player`、`world`、`inventory`、`data`、`gameplay`、`native_ui`、`imgui`、`plugins`、`runtime`、`network`、`combat`、`events`）。 |
| `Auth token` | 空 | 可选鉴权令牌（留空则不鉴权）。 |
| `Max object results` | `200` | 单次对象查询上限（1–5000）。 |
| `Max memory read (bytes)` | `65536` | 单次原始内存读取上限（16–1048576 字节）。 |
| `Log every MCP request` | `false` | 记录方法、ID、工具名、结果与耗时。 |
| `Language` | `auto` | 界面与命令语言（`auto` 跟随客户端、`en`、`zh`）。 |

端口和超时需点击 **Restart listener（重启监听器）** 生效，其余设置（含工具暴露模式与工具集）立即生效。输入框失焦时自动保存（也可点 **Save now**）。多实例端口发现见[本机客户端协作](local-cooperation.md)。

## 端点与传输

所有端点仅绑定 `127.0.0.1`：

| 端点 | 方法 | 用途 |
| --- | --- | --- |
| `/mcp` | POST / GET / DELETE | Streamable HTTP 传输（`initialize` 支持 `?mode=compact\|toolsets\|full` 与 `?toolsets=<csv\|all\|none>`）。 |
| `/sse` | GET | 旧版 HTTP+SSE 传输（`2024-11-05`，同样支持 `?mode=` 与 `?toolsets=`）。 |
| `/messages?sessionId=...` | POST | 与 `/sse` 配对的消息端点。 |
| `/health` | GET | 状态、工具数（`tools`、`totalTools`、`exposedTools`）、`exposureMode`、`enabledToolsets`、构建 MVID、会话数与权限标志。 |
| `/tools` | GET | 工具目录摘要（支持可选 `?mode=` 与 `?toolsets=`）。 |
| `/` | GET | 服务信息与端点列表。 |

- 支持协议版本：`2025-06-18`、`2025-03-26`、`2024-11-05`。
- 声明 `tools.listChanged=true`（HTTP/SSE 及新版 stdio 桥接），详见[目录通知](tool-list-notifications.md)。
- `initialize` 后须携带 `Mcp-Session-Id`；缺失（`400 session_required`）或失效（`404 session_not_found`）须重新初始化。
- 启用 `Auth token` 后需携带 `Authorization: Bearer <token>`（或 `?token=<token>`）；`OPTIONS` 和 `GET /` 豁免。
- `tools/list` 通过 `nextCursor` 分页。

```json
{
  "mcpServers": {
    "ffxiv": {
      "type": "http",
      "url": "http://127.0.0.1:18777/mcp",
      "headers": {
        "Authorization": "Bearer <token-if-set>"
      }
    }
  }
}
```

### 仅支持 stdio 的客户端

构建 `bridge/DalamudMcpBridge` 将 stdio JSON-RPC 桥接到插件 HTTP 服务：

```powershell
dotnet build bridge\DalamudMcpBridge\DalamudMcpBridge.csproj -c Release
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

参数：`--port`、`--url`、`--token`、`--mode`（`compact`|`toolsets`|`full`）、`--toolsets`（`<csv>`）、`--verbose`（环境变量：`DALAMUD_MCP_PORT`、`DALAMUD_MCP_URL`、`DALAMUD_MCP_TOKEN`、`DALAMUD_MCP_MODE`、`DALAMUD_MCP_TOOLSETS`）。启动时探测 `/health`，会话失效自动重建并重试一次（保留模式与工具集查询参数）；协议走 stdout，诊断走 stderr。

快速检查：

```powershell
Invoke-RestMethod http://127.0.0.1:18777/health
Invoke-RestMethod http://127.0.0.1:18777/tools | ConvertTo-Json -Depth 4
```

## 安全模型

- **权限**：`AllowMutatingTools` 同时约束 `tools/list` 与 `tools/call`，IPC 调用归为修改型。
- **网络**：仅绑定 `127.0.0.1`（无 TLS），可选令牌防止其他本地进程访问。
- **内存**：`MemoryProbe` 先经 `VirtualQuery` 校验页属性，再经 `ReadProcessMemory` 读取。
- **线程**：同步处理器经 `IFramework.RunOnFrameworkThread` 带超时执行；异步等待不阻塞框架线程。

客户端注册与技能同步见 [agent-setup.md](agent-setup.md)、[agent-guidance.md](agent-guidance.md) 与 [agent-efficiency.md](agent-efficiency.md)。
