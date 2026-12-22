# ATB 双人对决 · 文档索引

本目录只保留当前规则与工程治理所需的文档。**源码和测试是实现现状的事实源**；文档用于定义规则、记录不可逆决策和解释边界，不复制开发过程日志。

| 文档 | 适用范围 |
|---|---|
| [00 文档与开发规范](00-文档与开发规范.md) | 文档、ADR、决策台账和验证要求 |
| [02 游戏规则与世界观规范](02-游戏规则与世界观规范.md) | ATB 规则契约 |
| [04 内容调优与动作接入检查清单](04-内容调优与动作接入检查清单.md) | **仅冻结原型**的内容与动作接入参考；不作为 `next` 的内容模型规范 |
| [09 决策台账](09-决策台账.md) | 玩法/治理决策、待裁决项与 ADR 状态 |
| [12 原型基线冻结登记](12-原型基线冻结登记.md) | 冻结原型的哈希与历史验收证据 |
| [ADR 索引](adr/README.md) | ADR-0001 至 ADR-0033 的正式决策 |
| [工程基线](engineering/01-当前基线与工程依赖.md) | 当前分支、依赖、运行入口与 CI 基线 |
| [运行链与状态所有权](engineering/02-运行链与状态所有权.md) | 当前运行链和权威状态归属 |
| [待裁决与边界清单](engineering/03-待裁决与边界清单.md) | 尚未决定的产品事项和明确边界 |
| [领域语义与扩展边界](engineering/04-领域语义与扩展边界.md) | Definition / Instance / Capability / Operation / Effect & Fact / Projection 语义 |

## 当前事实源

- 活跃重建工程：`atb-demo/next`。
- 运行代码和测试：`atb-demo/next/src`、`atb-demo/next/tests`。
- 内容包：`atb-demo/next/content/base.v2.json`。
- 治理检查：`python atb-demo/scripts/check-governance.py`。
- 完整验证入口：`atb-demo/verify.bat --no-pause`。

`atb-demo/src`、根级 `AtbDuel.slnx` 与旧内容包属于冻结原型资产；`v3/` 是冻结的独立基线。两者不应被误认为当前 `next` 的活跃实现。
