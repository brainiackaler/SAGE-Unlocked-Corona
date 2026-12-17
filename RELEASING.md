# SAGE Unlocked 日冕定制版交付流程

**首次迁移**：等旧任务结束，核对迁移 PR 检查并获准合入 `main` 后，从该合并提交建立 `release`。由管理员导入 `.github/release-ruleset.json` 并验证生效，要求严格的最新基线和 PR，禁止强推及删除。仅提交模板不会改设置。不要重跑历史发布工作流。

**开发**：从最新 `origin/release` 建独立任务分支。外部 PR 可先投 `main`，由维护者审阅后移入同仓分支。向 `release` 提同仓 PR，核对 `Release PR gate`、与 PR 编号/源 SHA/基线绑定的 `Release / PR verification`，基线变动应更新并重测。解决讨论后 Squash 或 Merge。普通推送和合入 `main` 均不发版。需要同步默认分支时从 `release` 向 `main` 提 PR。

**验收与回退**　合并后核对来源和成功回执，再对实际合并提交验证两份 DLL、固定版本的加载器、安装与还原、说明和完整 ZIP。比对 Windows 构建、下载包与草稿唯一附件的 SHA-256，确认 `release` 头及目标提交后发布。核对 `Release / production`、`build-<前12位>` 标签及 README 的稳定下载地址。失败、取消、跳过或过期均不能视为通过。先核对已发布文件及草稿，不覆盖已发布附件。需要回退时从最新基线发反向 PR，走同一流程。
