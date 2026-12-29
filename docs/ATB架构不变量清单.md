# ATB 长期架构不变量清单

既有一线四命题：**实体先行 / 缺席合法 / 规则涌现 / 单一事实源**；五面元模型：**身份、原型、组成、状态（显式枚举+迁移）、关系**。改动 L1–L9 时先修纲领再改代码。以下是不随时间漂移的工程不变量：

## 1. 规则单一入口

1. 所有以格位拓扑为基础的目标选取概念，都编译为内核 `TargetingPattern` 并由 `TargetingResolver` 统一执行。
2. 内容层武器与技能共用 `TargetPatternDefinition`；Authority 编译单点 `AuthoritySkillCatalog.ToPattern`。
3. 技能等级表唯一规则源是 `SkillPowerTierRules`；内容校验与运行时会话只传入不同上下文。
4. 定义等价判断唯一机制是 `ContentDefinitionFingerprint.StructurallyEqual`，禁止逐字段手写比较。
5. 前端展示语义唯一来源 `js/core/combat-semantics.js` 与 Host/Authority 投影；前端不得重算射程、阻挡、阵营或覆盖范围。
6. 伤害公式 `D = B + A×C/10000`；结构化 `Outcomes` 为正式协议，`Detail` 仅兼容摘要。

## 2. 状态所有权与事务

7. `PreparationSession` 单一写入口；`KernelMatch` 确定性状态所有权；`CharacterDomain` 资源域事务边界；`AuthoritySession` 唯一权威状态。
8. 拆分只能抽离纯函数与协作者，禁止多个对象同时持有同一聚合的可写状态。
9. Store 所有权明确：谁创建谁释放；共享候选不拥有；Adopt 成功后所有权转移；释放只发生一次。
10. 任一写步骤失败，库存、Authority、Revision、Transcript 均不得留下部分提交或分叉。
11. `die` 占位但不挡刀，回合末 `DefeatCleanup` 统一清理；`CanAct` 与 `StateFactReadout` 对齐。

## 3. 兼容与退出机制

12. 新内容只写新字段；旧 `targetSide` / `canSelectTargetsBehindUnits` 只在加载与兼容投影读取。
13. 旧内容兼容状态在编译期一次性固化为 `LegacyUnitSelection`，内核执行期只读显式标记，不按属性组合推断。
14. 兼容入口必须有版本边界与迁移测试；迁移完成后删除无意义参数、单层转发包装与过期执行分支。
15. 旧原型归档只读，不进入当前默认质量门禁。

## 4. 工程门禁

16. CI 直接执行 xUnit v3 测试 DLL；任何一项门禁失败都不能标记项目通过。
17. 核心规则各有唯一主测试入口（见 `ATB测试覆盖矩阵.md`）；反射仅用于公开 API 快照与架构不变量。
18. 拒绝优先级契约：`ActionPipeline` 先验整份计划结构，再逐步验目标合法性；结构冲突优先于目标错误，未经明确裁定不得变更。
