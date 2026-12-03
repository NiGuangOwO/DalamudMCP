## 简体中文

- 恢复国服 7.59 的实时 Zone IPC 抓包。插件使用当前 SDK 解析发送入口，检查相邻收包入口、相对跳转、包布局指令和可执行内存。兼容性判定不再依赖固定 PE 或 SDK 构建指纹。校验失败时拒绝安装 hook，并报告原因。
- 每次抓包按角色当前世界的数据中心地区固定 CN 或 Global 的 opcode 表。地区未知时保留数字 opcode。第三方 opcode 表与当前补丁的对应关系仍未经验证。
- Debug 和 Release 构建及网络、协议、插件加载、技能和发布流程离线检查通过。运行同一 ABI 校验器检查归档中的 24 个国服和 40 个国际服 7.x 可执行文件，全部通过，覆盖两区归档中的 7.58。归档中的 3 个国服 6.x 构建因发送布局不同而被拒绝。
- 国服 7.59 实测捕获了发送和接收包，包头 opcode 与工具元数据一致，未观测到非法输入或缓存竞争丢弃，采集停止后两侧 hook 均已关闭。国际服验证覆盖离线可执行文件，实流待验证。

## English

- Restored live Zone IPC capture on CN 7.59. The plugin resolves the send entry through the current SDK and checks the adjacent receive entry, relative branches, packet-layout instructions and executable memory. Compatibility no longer depends on fixed PE or SDK build fingerprints. Failed checks prevent hook installation and report a reason.
- Each capture pins the CN or Global opcode table based on the current world's data center region. An unknown region retains numeric opcodes. The third-party opcode table remains unverified against the current game patch.
- Debug and Release builds and offline network, protocol, plugin load, skill and release pipeline checks passed. The same ABI validator passed all 24 CN and 40 Global 7.x executables in the archive, including 7.58 for both regions. It rejected the three archived CN 6.x builds because their send layout differs.
- Live CN 7.59 testing captured both send and receive packets. Header opcodes matched tool metadata, there were zero observed invalid inputs or contention drops, and both hooks were disabled after capture stopped. Global validation covered offline executables. Live Global traffic remains unverified.
