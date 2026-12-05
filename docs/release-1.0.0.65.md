## 简体中文

- 修复 `load_dev_plugin` 只加载当前会话、遗漏保存启用状态的问题。验证运行中的 DLL 后，MCP 按开发版的独立标识保存启用状态。没有合集记录时使用默认合集，已有合集归属则保留。已加载的开发版可以通过再次调用修复保存状态。
- 保留已有的「启动时自动加载」和文件变更自动重载设置。在国服 Dalamud 的默认合集中，启动加载同时需要已保存的启用状态和「启动时自动加载」开关。同名仓库版的启用状态保持原样。
- 本地 Debug 和 Release 构建通过，开发插件回归 120/120、插件加载 270/270、协议 98/98。已在运行中的国服客户端使用临时插件核验首次启用、补写状态和关闭启动开关三种情况的磁盘配置，并清理了临时注册。未重启游戏验证完整启动流程。

## English

- Fixed `load_dev_plugin` so it saves the enabled preference for the exact developer plugin identity after verifying the running DLL. Plugins without a profile entry use the default profile. Existing profile membership is preserved. Calling the tool again can repair the saved preference for an already loaded build.
- Preserved the existing Start on Boot and file-change auto-reload settings. CN Dalamud's default profile requires both a saved enabled preference and Start on Boot to load a developer plugin at startup. The enable state of a same-name repository plugin is preserved.
- Local Debug and Release builds passed, along with 120/120 developer plugin, 270/270 plugin load, and 98/98 protocol checks. An inert fixture on the running CN client verified the on-disk configuration for initial enable, preference repair, and keeping Start on Boot off. The fixture registration was cleaned up. The full startup sequence was not tested with a game restart.
