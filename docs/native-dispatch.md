# Native addon dispatch / 原生界面派发地址

`get_addon_native_dispatch` inspects one loaded addon read-only without hooks or native calls. Dalamud lifecycle instrumentation can replace a window's vtable with a managed wrapper, placing `ReceiveEvent` outside the game module (unsuitable as a game executable RVA).

该工具只读检查当前已加载界面，不安装钩子也不调用原生函数。Dalamud 生命周期监测可能将虚函数表替换为托管包装表，导致当前 `ReceiveEvent` 位于游戏模块外，不能直接作为可执行文件 RVA。

```json
{"addon":"MiniGameBotanist"}
```

It matches the addon address and replaced vtable against up to 1024 entries in the lifecycle registry, verifying private field names and pointer types first (`available=false` on SDK layout mismatch). Handler slots are read via `MemoryProbe`; `receiveEventRva` is populated only when the original handler falls inside the game's main module.

工具最多检查 1024 条生命周期记录，匹配窗口地址与替换表地址，读取前校验私有字段名与指针类型（SDK 布局不匹配时返回 `available=false`）。虚表槽通过 `MemoryProbe` 读取，仅当原始处理器位于当前游戏主模块内时返回 `receiveEventRva`。

Addresses are process- and build-specific. Re-query after window replacement, reload, or restart, and match the binary version before static analysis. A valid address is not permission to call or hook it.

地址仅适用于当前进程与构建；窗口替换、重载或重启后应重新查询，静态分析前核对可执行文件版本。有效地址不代表可直接调用或安装钩子。
