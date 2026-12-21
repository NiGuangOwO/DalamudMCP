# 构建与验证

[English](development.md) | 简体中文 · [返回 README](../README.zh-CN.md)

## 构建

项目使用 [`Dalamud.NET.Sdk`](https://www.nuget.org/packages/Dalamud.NET.Sdk)（无 `.sln` 文件，直接构建 `.csproj`）。源码编译截图采集器需 PowerShell 7 及 Visual Studio 2022+（C++ 桌面开发 + Windows SDK 10.0.19041.0+）。

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -c Debug
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -c Release
```

`src\DalamudMCP\Directory.Build.props` 优先使用 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`，保留 `DALAMUD_HOME`，否则回退至 `%APPDATA%\XIVLauncher\addon\Hooks\dev`。手动指定路径：

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -p:Platform=x64 -p:DalamudLibPath="D:\some\Hooks\dev\"
```

### 打包输出（相对于 `src\DalamudMCP`）

| 配置 | 输出 |
| --- | --- |
| `Debug` | `bin\x64\Debug\DalamudMCP.dll`、`DalamudMCP.json`、`DalamudMCP.deps.json` |
| `Release` | 二进制文件及 `bin\x64\Release\DalamudMCP\latest.zip`（含 `dalamud-mcp-capture.exe`） |

## 开发插件安装

1. 在 `/xlsettings` → `Experimental` → `Dev Plugin Locations` 添加 `<仓库根目录>\src\DalamudMCP\bin\x64\Debug\DalamudMCP.dll`（保留同目录 `.json` 与 `.deps.json`）。
2. 在 `/xlplugins` → `Dev Tools > Installed Dev Plugins` 启用 `DalamudMCP`。
3. 输入 `/dalamudmcp status` 检查状态。

### 命令

| 命令 | 作用 |
| --- | --- |
| `/dalamudmcp` | 打开设置。 |
| `/dalamudmcp start` / `stop` / `restart` | 控制监听器。 |
| `/dalamudmcp status` | 显示状态与端点。 |
| `/dalamudmcp port <1024-65535>` | 修改端口（运行中自动重启）。 |
| `/dalamudmcp tools` | 列出已注册工具。 |

## 架构

```text
MCP 客户端
  -> MiniHttp           基于 TcpListener 的 HTTP/1.1
  -> McpServer          JSON-RPC 路由、认证与会话
  -> ToolRegistry       工具查找、schema 与权限检查
  -> GameThread         框架线程同步调用（或异步处理器）
  -> Dalamud / FFXIVClientStructs / IPC
```

`MiniHttp` 与 `McpServer` 不依赖 Dalamud，可离线测试。

## 验证

| 测试套件 | 覆盖范围 |
| --- | --- |
| `tests/ProtocolSmokeTest` | HTTP 传输、会话、认证、权限、并发、编码。 |
| `tests/BridgeSmokeTest` | stdio 桥接、会话转发、认证、子进程生命周期。 |
| `tests/LoadabilityCheck` | 清单、服务、结构体偏移、本地化键。 |
| `tests/ImGuiInputTest` | 原生 ImGui 控件、虚拟输入、抢占、取消。 |
| `tests/PluginLoadTest` | 插件构造、工具注册、schema、离线 HTTP 调用。 |
| `tests/McpInterop` | 官方 TypeScript MCP SDK 互操作与 JSON Schema 校验（需 Node/npm）。 |
| `tests/NativeUiReadTest`、`tests/AddonGeometryTest`、`tests/StatusSlotTest` | 原生界面读取、几何、稀疏状态槽。 |
| `tests/IpcArgumentTest`、`tests/SignatureScanTest`、`tests/BuildIdentityTest` | IPC 参数、签名扫描边界、构建标识。 |
| `tests/DevPluginTest`、`tests/PluginInstallerTest` | 开发插件生命周期与安装器操作。 |

```powershell
dotnet build src\DalamudMCP\DalamudMCP.csproj -c Debug -p:Platform=x64
dotnet build bridge\DalamudMcpBridge\DalamudMcpBridge.csproj -c Release
dotnet run --project tests\ProtocolSmokeTest\ProtocolSmokeTest.csproj -p:Platform=x64
dotnet run --project tests\BridgeSmokeTest\BridgeSmokeTest.csproj -p:Platform=x64
dotnet run --project tests\LoadabilityCheck\LoadabilityCheck.csproj
dotnet run --project tests\PluginLoadTest\PluginLoadTest.csproj -p:Platform=x64
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\McpInterop\run-interop.ps1
```

## 局限

- 内存布局、签名和原生界面随游戏与 Dalamud 版本变化。
- 导航依赖 [Navex](https://github.com/AtmoOmen/Navex) 或 [vnavmesh](https://github.com/awgil/ffxiv_navmesh)（优先 Navex）。
- 内存会话空闲 2 小时或插件重载后失效。
- 请求日志不记录参数与返回值内容。
- 仅支持 stdio 的客户端需使用[桥接程序](configuration.zh-CN.md#仅支持-stdio-的客户端)。
- 历史审计记录：[tool-audit-2026-10-17.md](tool-audit-2026-10-17.md)。
