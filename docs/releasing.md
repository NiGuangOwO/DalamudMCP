# 自动构建、发布与插件索引同步

源码仓库为 `NiGuangOwO/DalamudMCP`，分发索引仓库为 `NiGuangOwO/DalamudPlugins`。安装包只上传到源码仓库的 GitHub Release；分发仓库仅同步 JSON 清单与 `release.json`，不提交新 ZIP。

## 发布步骤

1. 在 `src/DalamudMCP/DalamudMCP.csproj` 递增四段 `Version`。
2. 编写 `docs/release-<Version>.md`，包含对应的 `## 简体中文` 与 `## English` 章节（变更、实际验证、限制）。
3. 本地通过相关测试后提交并推送 `main`。
4. 跟进 [.github/workflows/release.yml](../.github/workflows/release.yml) 全部任务（`plan` → `build` → `publish` → `sync`）：
   - `publish` 上传并校验 `latest.zip`、`DalamudMCP.json`、`dalamud-development-skill.zip`、`dalamud-development.manifest.json`、`dalamud-development.payload.json`、`dalamud-mcp-bridge.zip`、`release-provenance.json`。
   - `sync` 使用 `PLUGIN_REPO_DEPLOY_KEY` 下载并校验正式 Release，更新分发仓库的 `plugins/DalamudMCP/DalamudMCP.json`、`plugins/DalamudMCP/release.json` 和 `pluginmaster.json`，推送后回读远程提交与包 SHA-256。
5. 仅在全部任务成功且远程索引/哈希校验通过后才视为发布完成。

已发布标签和资源不得删除、移动或覆盖；同版本哈希变化会被拒绝。

## 故障恢复

- Release 已创建但索引同步失败：在 **Release and plugin repository → Run workflow** 选择 `sync_only=true`。
- 分发仓库的 **Regenerate PluginMaster** 支持手动执行，并在每小时第 7/22/37/52 分钟兜底校对。
- `raw.githubusercontent.com` / CDN 可能短暂缓存旧索引，刷新插件安装器即可。
- 流程回归测试：`python -m unittest discover -s tests/ReleasePipelineTest -p "test_*.py"`。

## 适用范围

适用于打包进插件的修改（代码、依赖、资源、元数据）。纯文档编辑、发布记账与工作流维护无需递增插件版本或触发发版。修改 Skill 时需先运行 `python build/update-guidance-baselines.py`。
