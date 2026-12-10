# Runtime Kernel V3 — 架构事实与简化基线

- 仓库：\`Lazyair150/space-game\`
- 基线分支：\`v3/event-model-contract\`
- 基线提交：\`c0ea5b23bc9eaa8eefba82927cf11906b4e608dd\`
- 本文档分支：\`v3/runtime-kernel-v3\`
- 文档性质：基于该提交源码、测试和现行 ADR 的架构事实整理；不是对尚未实现能力的承诺。

## 目标

用一组可互相校验的 PlantUML 图描述 V3 运行内核：系统边界、模块依赖、领域对象、状态提交、Execution 生命周期、Scheduler Tick、宿主接入和核心不变量。新设计不得绕过这些边界，也不得把图中未实现的宿主能力当成现状。

## 阅读顺序

1. [01-system-context.puml](01-system-context.puml) — 项目边界与责任归属
2. [02-component-architecture.puml](02-component-architecture.puml) — 程序集与依赖方向
3. [03-domain-model.puml](03-domain-model.puml) — World / Zone / Workbench / Jar
4. [04-command-commit-sequence.puml](04-command-commit-sequence.puml) — 状态写入与提交观察
5. [05-execution-lifecycle.puml](05-execution-lifecycle.puml) — Execution 状态机
6. [06-scheduler-tick-sequence.puml](06-scheduler-tick-sequence.puml) — 离散推进与公平性
7. [07-host-session-sequence.puml](07-host-session-sequence.puml) — Runtime API 与宿主线程边界
8. [08-invariants.puml](08-invariants.puml) — 不变量和禁止事项
9. [09-fps-game-flow.puml](09-fps-game-flow.puml) — FPS 游戏如何消费 V3
10. [CLEANUP-REVIEW.md](CLEANUP-REVIEW.md) — 文件整理审查和安全处置建议

## 当前架构结论

- **Contracts** 是宿主可见的稳定类型边界；不得暴露 Core 内部对象。
- **Runtime** 的核心门面是 \`V3WorldSession\`。宿主使用稳定 ID、命令结果、快照、提交记录和执行事件。
- **Core / Domain** 持有唯一权威世界状态，并通过 World 受控写入口提交修改。
- **Core / Solving** 负责订单需求、规划、执行、调度和只读监视。
- **Host** 拥有游戏时间、输入、画面、动画、存档和业务奖励；V3 拥有规则世界与离散推进。
- 一个 \`V3WorldSession\` 绑定创建线程；Runtime 不启动后台线程。宿主必须把调用编组到会话线程。
- Core 不提供存档恢复。确定性重放由宿主以种子和命令日志实现；快照不是恢复协议。
- 当前模型仍为 Resource / Main / Secondary / Order 四个固定位置；Workbench 实例身份与槽位位置是两个不同概念。
- FPS 宿主已通过 Contracts + Runtime 接入；\`v3/src/JarSystem.V3.Web\` 仍直接引用 Core，是单独的沙盒宿主，不应误认为已完成统一 Runtime 迁移。
- Godot .NET Host Adapter（GODOT-001）仍未完成；本图不把它画成已存在的实现。

## 设计简化规则

1. 不增加与现有职责重复的 Manager、Coordinator、Registry 或 Adapter。
2. 新的状态写入必须经过 World 的公开命令或 Core 内部 Primitive Transition；观察者只能读取提交后的事实。
3. Domain Event、Execution Event、World Commit Record、Snapshot 是不同语义，不得合并成一个万能事件对象。
4. Scheduler 只推进离散世界；实时帧率、暂停、倍率、动画插值由宿主负责。
5. 任何删除、合并或封存旧设计，必须先在替代登记表中记录证据，再更新调用方、测试、文档索引；不能仅凭文件名或时间判断废弃。
6. 图中标注为“待实现/缺口”的能力不得通过文档包装成已完成。

## 事实来源

主要代码：
- \`v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs\`
- \`v3/src/JarSystem.V3.Core/Domain/World.cs\`
- \`v3/src/JarSystem.V3.Core/Domain/Zone.cs\`
- \`v3/src/JarSystem.V3.Core/Domain/Workbench.cs\`
- \`v3/src/JarSystem.V3.Core/Solving/Execution.cs\`
- \`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs\`
- \`v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs\`
- \`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs\`
- \`fps-world/GameSession.cs\`

治理与状态：
- \`v3/docs/14-事件模型规范.md\`
- \`v3/docs/15-事件模型实现审计.md\`
- \`v3/docs/32-V3最终交付总计划.md\`
- \`v3/docs/33-V3未完成工作总清单.md\`
- \`v3/docs/35-V3最终验收矩阵.md\`
- \`v3/docs/36-V3实施日志.md\`
- \`v3/docs/39-ADR-提交观察中的Workbench身份.md\` 至 \`43-ADR-API版本治理.md\`
- \`v3/docs/architecture/adr-0009-design-supersession-policy.md\`

## 验收声明

这些文件是架构审查与文档整理的第一阶段交付。它们没有声称完成源码重构、清理删除或 Godot 接入。下一阶段应按 CLEANUP-REVIEW 的证据等级逐项处理，并以 Release 构建、全量测试、FPS 集成和真实 Godot 宿主验证作为不同验收门。