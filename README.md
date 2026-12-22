# Space Game

本仓库包含多个阶段与边界不同的游戏系统。当前 ATB 对战系统的活跃开发主线是 **`atb-demo/next`**。

## 当前 ATB 开发入口

- 解决方案：`atb-demo/next/AtbDuel.Next.slnx`
- 内容包：`atb-demo/next/content/base.v2.json`
- 本地运行：Windows 下执行 `atb-demo/play.bat`
- 完整验证：Windows 下执行 `atb-demo/verify.bat --no-pause`
- 文档入口：[`atb-demo/docs/README.md`](atb-demo/docs/README.md)
- CI：[`atb-next-ci.yml`](.github/workflows/atb-next-ci.yml)

## 冻结基线

- `atb-demo/src`、`atb-demo/AtbDuel.slnx` 与 `atb-demo/content/base/pack.json`：早期 ATB 原型，作为冻结的行为/回归参考。
- `v3/`：独立资源转化系统基线，当前作为冻结的兼容来源。
- 冻结目录的改动需要单独明确授权；不要把它们当作 `atb-demo/next` 的活跃实现。

## 仓库维护

构建输出、测试结果、IDE 状态、临时文件和本地 AI 工作区不应提交。不同子项目的 CI 与维护边界以各自工作流和文档为准。
