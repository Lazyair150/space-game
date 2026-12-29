# ATB Duel 工程入口

当前持续开发与默认验证的主线是 **ATB Next**，位于 `next/`。

## 日常使用

- 启动当前可玩版本：在本目录运行 `play.bat`。
- 默认质量门禁：在本目录运行 `verify.bat`。
- Next 解决方案：`next/AtbDuel.Next.slnx`。
- 当前内容包：`next/content/base.v2.json`。
- 当前架构与修复台账：仓库根目录 `docs/ATB Next 项目修复与清理总台账.md`。

`play.bat` 构建并启动 Next Host；它不会启动冻结的旧原型。

## 冻结区域

- `src/`、`content/`、`tools/`、`tests/`、`AtbDuel.slnx` 和 `run.bat` 属于历史 ATB 原型，已冻结，仅供必要的历史对照。
- 默认 `verify.bat` 不构建、不测试该冻结原型。
- 不要向冻结原型添加新玩法、同步 Next 代码或把它纳入 Next 的发布验证。
- `run.bat` 仅在明确需要运行历史原型进行对照时使用。

旧原型的冻结说明见 `src/README.md`。
