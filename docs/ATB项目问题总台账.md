# ATB 项目问题总台账

> 当前台账只保留仍有效的问题与设计边界。已修复项移入 `docs/ATB执行记录.md`；历史审查细节见 `docs/archive/`。

## 1. 已确认完成（不再作为待办）

- **TGT-01~07**：Reach/Width 解耦、Free/Center 语义、Single 明确目标、FirstUnit 射线边界、显式兼容入口、Distance 公理、一维拓扑声明邻接。
- **DMG-01~04**：属性系数、通道顺序与甲池消耗、结构化 `Outcomes`、显式 `healingTarget`。
- **INS-01~05**：个体身份隔离、定义结构指纹、统一技能等级校验器。
- **TX-01/02/03/07**：Store 所有权与共享进程锁生命周期、跨层回滚与故障注入测试、ResourceWorld `Faulted` 结构化部分提交记录。
- **CI-01~03**：Windows URI 拼接、Actions Node 24 兼容版本、xUnit v3 直接执行门禁。
- **G1**：旧 ATB 原型归档到 `archive/atb-prototype-m0-m5`，独立 `verify-legacy.bat`，`verify.bat` 只验证 Next。
- **G2/G3/G4**：`TargetPatternDefinition` 统一目标模式内容语义、新内容只写新字段、`SkillPowerTierRules` 与 `ContentDefinitionFingerprint` 统一、删除无意义兼容参数与单层转发包装。
- **WEB-01/02**：UI 展示语义收敛到 `combat-semantics.js`，真实 Host 目录投影 E2E 断言。

## 2. 尚未实现（明确后续专项）

| 编号 | 问题 | 类型 | 处置建议 |
|---|---|---|---|
| TX-04 | `Revision` 不能代替 `CommandId`；HTTP 响应丢失后重复提交无法返回首次结果 | P2 可靠性专项 | 增加持久化 `CommandId`、命令收据与结果快照，与库存档案同事务提交；禁止只用内存 HashSet |
| G5（剩余） | `ContentPackV2.cs`、`ContentValidation.cs`、`PreparationSession.cs`、`CharacterDomain.cs` 已按职责拆分，但 `AuthoritySession.cs`、`KernelMatch.cs`、`DamageSettlement.cs` 仍偏大 | 维护性重构 | 继续按状态所有权边界拆分纯函数协作者，禁止拆散聚合根写入口 |
| G6（剩余） | `preparation-editor.js` / `character-collection.js` / `domain.js` / `preparation.js` / `battle.js` 仍较大 | 维护性重构 | 按状态、命令、视图进一步细分，保持 `app.js` 组合根与单一 UI 投影所有者 |
| G8（剩余） | 已有 `ATB测试覆盖矩阵.md`；反射型测试集中在契约/架构不变量，仍有历史重复 Fixture | 测试治理 | 增量归并重复 Fixture；禁止新增脆弱内部方法名反射断言 |

## 3. AUD-01~12 专项审查状态

审查清单保留为长期边界；本轮未发现需要推翻既有裁定的失败路径。每一项在对应层已有主测试入口（见 `docs/ATB测试覆盖矩阵.md`），持续审查时把新发现补入对应主入口，而不是复制测试。

| 编号 | 审查内容 | 当前判断 |
|---|---|---|
| AUD-01 | 预览分叉 | `ActionPipeline.Simulate` 统一供提交门、预览与执行；预览分支不写 RNG/缓存/事件 |
| AUD-02 | 候选会话 | Reset/Import/Adopt 使用候选并先持久化再接管；故障注入测试覆盖 |
| AUD-03 | 隐私投影 | 热座交接、观战与回放按 ViewerScope 过滤；E2E 覆盖公开视角序列连续 |
| AUD-04 | 事实与兼容镜像 | `CanAct` 与 `StateFactReadout` 对齐；`die/live` 事实显式 |
| AUD-05 | 战斗结束清理 | 占位不挡刀、回合末 `DefeatCleanup` 统一清理 |
| AUD-06 | 订单编译 | 订单 JAR 总量与技能等级表经同一冻结定义解析 |
| AUD-07 | 技能安装 | 技能个体身份与安装关系独立；同模板不同个体隔离测试覆盖 |
| AUD-08 | 概念替换 | 概念切换重算签名并重建派生状态；准备 E2E 覆盖 |
| AUD-09 | 内容版本 | 新内容只写新字段，旧内容兼容读数保留；迁移回归覆盖 |
| AUD-10 | 资源世界 | `Faulted` 结构化记录已补全；故障顺序与恢复信息持续审查 |
| AUD-11 | API 并发 | Revision 乐观锁与 Host 串行队列覆盖写入口；TX-04 仍待补 |
| AUD-12 | 回放摘要 | `KernelCanonical.WriteNonLegacyPattern` 覆盖新形式字段；旧 v1 摘要字节稳定 |

## 4. 明确保留的契约

`ActionPipeline` 先检查整个计划结构，再逐步检查目标合法性；后面步骤的结构冲突优先于前面步骤的目标错误。这是显式拒绝优先级契约，未做改动。
