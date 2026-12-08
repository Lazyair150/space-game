# V3 宿主接入与 API 设计

> 状态：V1 Preview 宿主边界基线；API 版本治理已由 docs/43 定稿，当前契约版本以 `V3ApiVersion.Version` 为准（当前为 `1.0.0-preview.12`）。正式 1.0.0 发布仍受 docs/33 的 P0/P1 门槛约束。
> 用途：保留宿主边界的初始设计与实现决策；当前 API 用法见 [38 公开 API 使用手册](38-V3公开API使用手册.md)，版本规则见 [43 API 版本治理](43-ADR-API版本治理.md)。

## 1. 设计目标

宿主（Godot 游戏、服务端模拟器、测试程序或其他应用）只依赖 V3 的公开 API。宿主不得直接修改 World、Zone、Workbench、Execution 等 Core 内部状态，也不得依赖 Web 的 DTO 或内部索引。

V3 不依赖宿主的角色、装备、技能、场景、节点、帧循环或 UI 类型。

## 2. 分层建议

1. **Core**：纯领域规则和确定性状态转换。
2. **Runtime**：持有一个或多个 World 实例，负责生命周期、推进、调度入口和故障边界。
3. **Public API / Contracts**：稳定命令、查询、结果、事件、DTO、ID 和错误码。
4. **Host Adapter**：把外部身份、时间和事件映射为公开 API 调用。
5. **Presentation**：UI、调试面板和 Web 演示；只消费公开查询/事件，不拥有规则。

这些是逻辑边界；最终是否拆分程序集，应由依赖审计和构建验证决定，不能仅为分层而拆项目。

## 3. 外部能力

初版公开契约至少需要评估以下能力：

- Runtime 创建、初始化、关闭和释放。
- World 创建、配置、启动、暂停和销毁。
- 通过稳定 ID 查询世界、区域、工作台、Jar、订单需求和 Execution。
- 提交资源创建/转移/加工、工作台装配/卸载、订单创建/取消等命令。
- 明确的推进 API：由宿主显式驱动，或由 Runtime 按配置驱动；不可同时存在语义含糊的两套时钟。
- 获取命令结果、Execution 状态和只读快照。
- 在启动订单前执行只读预览，返回当前可行性、路线、计划动作和资源需求；预览不锁定资源、不创建 Execution。
- 订阅提交完成、资源变化、执行状态变化和故障通知。
- 诊断能力：世界版本、提交身份、拒绝码和可关联的 CorrelationId。

具体命令集合以现有 Core 规则审计为准，不在本文件中提前承诺尚不存在的业务能力。

## 4. 身份与对象引用

- 外部 API 使用稳定 ID，不把 Zone/Workbench/Jar/Execution 的可变对象引用交给宿主。
- WorkbenchId 与 Zone/Slot 身份分离；卸载后 Workbench 身份仍可查询，但当前位置为空。
- 外部游戏对象 ID 与 V3 ID 的映射由 Host Adapter 持有。
- ID 的创建者、作用域、唯一性、生命周期和重建语义必须明确。
- 不将数组索引、Main/Secondary 位置编号当作长期外部身份。

## 5. 命令与结果

每个命令应包含：
- 命令类型和契约版本；
- 世界实例标识；
- 必要的稳定对象 ID；
- 可选的宿主 CorrelationId；
- 明确的参数和前置条件。

结果至少区分：
- 接受并提交；
- 领域规则拒绝（稳定拒绝码）；
- 请求无效；
- 对象不存在/身份过期；
- 执行尚未完成；
- 世界故障/不可继续；
- 宿主调用错误。

拒绝与故障不可混为一谈。拒绝应遵循对应命令的零副作用契约；提交后故障不得伪装为成功回滚。

## 6. 推进与线程模型

必须在 API 定稿前明确：
- V3 是由宿主显式 Tick/Advance，还是由 Runtime 内部调度；
- 一次推进允许处理多少系统 Tick；
- 同一 World 是否只允许一个写入线程；
- 命令在推进前、推进中还是推进后接纳；
- 观察者是否同步执行、能否重入；
- 事件的提交顺序、投递顺序和异常处理；
- 多 World 实例是否相互隔离。

默认设计倾向：单 World 单写入者、显式推进、提交后只读观察；如源码审计或游戏需求要求改变，先写 ADR。

## 7. 事件和查询

- 查询返回不可变 DTO/快照，不暴露内部集合。
- 事件描述已经提交的事实，不作为修改世界的第二入口。
- 观察者异常不得回滚已提交状态；必须有明确的故障隔离和诊断策略。
- 事件包含 WorldId、CommitId、事件类型、稳定对象 ID 和版本信息（适用时）。
- 订阅取消、重复订阅、事件顺序、缓冲/丢弃策略必须明确。

## 8. 兼容策略（已由 docs/43 定稿）

- API 采用语义化版本；当前 Preview 版本以 `V3ApiVersion.Version` 为唯一事实来源（当前 `1.0.0-preview.12`）。
- Preview 阶段不承诺不同 Preview 版本之间的兼容；正式版后按 Major / Minor / Patch 规则演进。
- 破坏性变更必须先有 ADR 和迁移路径；公开面快照测试锁定类型、成员、DTO 属性与错误码。
- 稳定错误码和 ID 语义不可随意重命名或复用。
- HostSample 与 FPS Host 已通过 Contracts / Runtime 接入；Web 仍直接引用 Core，迁移属于 P2；Godot Host Adapter 尚未实现。
- 内部 Core 类型不属于宿主兼容承诺范围。

## 9. 暂不承诺的能力

以下能力必须先经过独立需求和设计，不应被默认包含：
- 任意多线程并发写入；
- 网络分布式事务；
- 完整 Event Sourcing / 任意历史回放；
- 崩溃后无损恢复；
- 自动迁移或自动重规划；
- 具体游戏角色、技能、装备和 UI 语义。

## 10. 设计阶段问题快照（历史记录；已决事项以 ADR 和当前实现为准）

1. Runtime 和 World 是否一对多？一个进程是否允许多个独立 World？
2. 宿主时间是固定步长、回合 Tick，还是显式工作量推进？
3. API 命令是同步完成，还是返回 CommandId 后异步查询？
4. 是否需要保存/恢复；若需要，谁拥有存档格式和迁移责任？
5. 公开 API 以 .NET 程序集、进程内接口，还是进程外协议为第一交付形态？
6. 是否要求非 .NET 宿主直接接入？若要求，需要另行定义稳定线协议或 C ABI。

以上问题应通过实际游戏接入需求和最小宿主原型回答，而不是凭空扩大 API。


## 11. V1 设计决策

宿主 Runtime 边界已由 `architecture/design-note-0005-host-runtime-api-boundary.md` 定案：

- 第一交付形态：.NET 进程内 API，优先服务 Godot .NET / C# 宿主。
- 一个 `V3WorldSession` 对应一个 Core World + WorldScheduler；多个 Session 相互隔离。
- Session 创建线程是唯一写入线程；不启动后台线程，由宿主显式调用 `AdvanceTick(s)`。
- 命令同步执行并返回结构化结果；查询返回不可变 DTO。
- Contracts 与 Runtime 分程序集；公开签名不包含 Core 类型。
- Workbench/Jar/Order/Execution 使用公开 GUID 句柄；Zone 使用当前固定拓扑语义枚举。
- Runtime 维护 Core 对象与公开句柄的映射；Core 的 Jar 已拥有稳定 `JarId`，Runtime `V3JarId` 由 Core 身份派生；初始 Jar 可显式指定身份。
- V1 公开 AbortExecution(handle, reason)，复用 Core Execution.Abort；终态执行拒绝重复终止，Session 负责将失败映射为结构化错误。
- V1 公开 SessionRevision：区分 Core World 变化计数器与 Runtime 注册表等 API 可见状态变化；快照和 StateChanged 使用同一单调修订号。
- Runtime 的 Jar 句柄在成功 RemoveJar 后失效；Core `JarId` 是领域稳定身份，不随位置变化。WorkbenchId 在 Detach 后仍有效，ExecutionHandle 在 Delivered/Aborted 后仍可查询。
- V1 不承诺存档恢复、并发写入、网络协议或跨语言绑定。
- V1 的状态变化通知由 Runtime 包装公开 API 命令和 Scheduler 推进产生；不能直接把 Core 当前只覆盖 RunTransition 的内部观察器宣称为完整事件流。

这些决策作为首版实现边界；如实际游戏接入证明需要改变，必须新增 ADR。

## 12. 只读订单预览

`V3WorldSession.PreviewOrder(request)` 是同步只读查询，与 `StartOrder` 共用 Core 的 Prepare 预检。它不分配执行身份、不锁定 Jar、不预留液体、不写入 World，也不触发 `StateChanged`。返回的 `WorldVersion` / `SessionRevision` 只标识预览所依据的快照；启动时必须重新预检，不能把预览当作资源预留令牌。详细字段语义见 `docs/46-V3只读订单预览API设计.md`。


## 宿主身份映射

宿主应维护自己的实体键到 V3 句柄的映射，例如 GameObjectId → V3WorkbenchId、InventoryItemId → V3JarId、MissionOrderId → V3ExecutionHandle。该映射属于宿主适配层，不得把 Godot Node、游戏实体 ID 或其他宿主对象引用加入 Core。HostSample 的 HostIdentityRegistry 是最小参考实现。


## 13. 当前实现状态（2026-12-07 校正）

本文件前半部分保留初版宿主 API 设计过程。后续实现已完成以下变化，阅读旧条款时不得把它们当作未实现：

- API 版本治理已定稿，见 docs/43；当前契约版本为 `1.0.0-preview.12`。
- Core Jar 已有稳定 `JarId`；Runtime 的 `V3JarId` 从 Core 身份派生；初始 Jar 可显式指定身份，见 ADR-0005。
- Runtime 公开提交观察和执行事件查询已实现，见 ADR-0010；FPS Host 已迁移至 Contracts + Runtime。
- Web 仍直接引用 Core；Web 公开 API 迁移为 P2，不应误写成已完成。
- Godot Host Adapter 尚未实现；HostSample 的成功不能替代 Godot 集成验收。
- 正式 1.0.0 发布门槛和剩余工作以 docs/33、docs/35 的当前记录为准。
