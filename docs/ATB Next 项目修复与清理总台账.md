# ATB Next 项目修复与清理总台账

> 维护基线：`atb/code-review-hardening`。本台账只记录当前 ATB Next 主线的代码事实、已验证成果和剩余工作。
> 当前执行范围：`atb-demo/next`。冻结的旧 ATB 原型不作为当前主线参与开发或默认验证。
> 更新规则：已编写测试、已本地运行、CI 已运行是不同状态；没有真实验证证据时不得标记为通过。

## 1. 当前结论

当前主线已建立较完整的战斗规则执行管线、独立角色/装备个体模型、Host 会话协调、库存档案原子写入、转录回放和分层质量门禁。接下来的主要风险集中在：

1. Host 写入请求的重试幂等性与持久化命令收据尚未建立。
2. Host/Authority/库存档案跨层提交仍需逐入口审计。
3. Transcript、Replay、ResourceWorld 事件各自的输入范围、持久化边界和恢复责任需要正式矩阵。
4. 伤害/治疗的特殊目标、结构化结果消费和多通道显示口径仍需完成端到端核对。
5. 角色/装备/技能安装关系的完整生命周期仍需覆盖。
6. 新旧内容字段迁移、兼容入口退出条件和大型模块职责拆分仍未全部完成。
7. 正式架构文档与任务台账需要持续跟随代码和 CI 更新。

## 2. 已完成或已建立的基线

### 2.1 战斗目标规则

- [x] Reach 只约束中心锚点，Width 只定义锚点覆盖范围。
- [x] 锚点超射程与覆盖越界使用独立拒绝码。
- [x] Free 与 Center 是显式模式，不由 Width、Affected 或 RequiresOccupant 推断。
- [x] Center + Single 要求明确目标单位，不再按 UnitId 顺序静默选择。
- [x] 一维拓扑按显式邻接关系步进；不支持的分叉形态明确拒绝。
- [x] 自定义距离矩阵验证非负、自身为零、对称、三角不等式及相邻距离约束。
- [x] FirstUnit 的活体阻挡、冻结阻挡、友军阻挡、尸体不阻挡等行为已有内核测试。
- [x] 同格中心锚点的方向为零时，作为特殊范围攻击豁免射线阻挡，已有行为测试。

主要代码与测试：
- `AtbDuel.Kernel/Actions/TargetingPattern.cs`
- `AtbDuel.Kernel/Environment/BattlefieldLayout.cs`
- `AtbDuel.Kernel.Tests/TargetingPatternTests.cs`

### 2.2 Host 库存和资源生命周期

- [x] LocalDuelService 显式记录 PlayerCharacterCollectionStore 的释放所有权。
- [x] Reset 候选共享活动 Store 时不拥有释放责任。
- [x] 回放候选接管后转移 Store 所有权；旧 Store 在成功接管后释放。
- [x] LocalDuelService 构造期间初始化失败时释放已创建会话和自己拥有的 Store。
- [x] LocalDuelService.Dispose 在 Host 会话锁内串行执行，并且重复调用安全。
- [x] PlayerCharacterCollectionStore 构造期间加载或初始持久化失败时释放已取得的档案锁。
- [x] RemoveSkillInstance 将库存、装配关系和武器技能注册表重建全部纳入同一个回滚边界。
- [x] 已有档案写入故障注入测试，覆盖档案字节、Revision、Transcript 和部分库存回滚。
- [x] 新增构造失败锁释放、Store Dispose 幂等、释放后拒绝写入与锁重获测试。
- [x] Reset 与 Transcript 导入均在接管活动会话前物化响应；Reset 还预先分配空 Transcript 列表，接管后只执行引用替换。
- [x] 新增候选响应投影失败不得接管活动会话的回归测试。
- [x] 早期生命周期/档案锁回归由 CI #1551 通过：Host.Tests 89 项、Kernel.Tests 204 项，均 0 Error / 0 Failed。
  - CI：https://github.com/Lazyair150/space-game/actions/runs/52552111269
- [x] 伤害显示精度与浏览器格式测试由 CI #1575 通过；Host.Tests 89 项、Kernel.Tests 206 项、Node browser tests 43 项、Scale.Tests 10 项均 0 Failed。
  - CI：https://github.com/Lazyair150/space-game/actions/runs/52555377761
- [x] Reset Transcript 预分配修复由 CI #1576 全绿验证；Debug/Release Build、浏览器脚本与 E2E、架构/集成/单元测试、Scale 与 Windows Launcher 均通过。
  - CI：https://github.com/Lazyair150/space-game/actions/runs/52555819578
  - 代码提交：`3cd5387f0c3e9a6fd79fb36b9bdcaf9797e5c46c`

### 2.3 工程验证

- [x] CI 覆盖 Debug/Release 构建、内容包校验、浏览器脚本检查、浏览器 E2E、架构测试、集成测试、各测试程序集和性能测试。
- [x] Windows Launcher Smoke 已修复模块 URI 拼接，并在先前 CI 运行中通过。
- [x] Host 生命周期与档案锁修复由 CI #1551 验证通过；固定点显示修复由 CI #1575 验证通过。
- [x] Reset 提交边界修复由 CI #1576 全绿验证。

## 3. P1：可靠性与规则正确性收尾

### 3.1 Host 命令幂等性

- [ ] 为需要重试的写入命令定义稳定 CommandId。
- [ ] 命令收据必须持久化，不能只用进程内 HashSet。
- [ ] 收据保存请求身份/规范化摘要、提交结果和结果快照。
- [ ] 同一 CommandId 携带相同请求时返回首次提交结果，不重复执行。
- [ ] 同一 CommandId 携带不同请求时明确拒绝。
- [ ] 命令收据与库存档案提交需要有一致的原子提交策略。
- [ ] 覆盖 Host 重启、响应丢失模拟、并发重复请求和过期 Revision。

### 3.2 跨层写事务

- [x] BeginBattle 的订单能力注册与开战合并为 Kernel 原子命令：整批校验后暂存注册；若阶段图拒绝 BeginBattle，则同时撤销待执行能力和 ReplayLog 命令，避免被拒绝的开战污染后续重试。覆盖“第二项 Unit 不存在”和“无 BeginBattle 转换”两种回归场景；CI `52555278854` 全绿（Kernel.Tests 206 项、Authority.Tests 160 项、Host.Tests 89 项、Characters.Tests 135 项、ResourceWorld.Tests 623 项、Scale.Tests 10 项及其余套件全部 0 Error / 0 Failed；Debug/Release Build、浏览器 E2E、Windows Launcher Smoke 均通过）。

- [x] 资源域跨域转移后端异常保护：若转移适配器在部分提交后抛出异常，CharacterDomain 将其归一为 Faulted，冻结双方并保留结构化故障事件；模拟“源侧版本变化 + 目标侧 JAR 到达后抛错”的回归测试已通过 CI `52553544628`（Characters.Tests 135 项，0 Error / 0 Failed；完整 ATB Next CI 与 Windows Launcher Smoke 均通过）。

逐一核对角色创建/修改/转移、武器创建/修改/删除、防具创建/修改/删除、技能创建/删除、装配保存、技能安装/卸载和准备阶段命令：

- [ ] 候选 Authority 状态与候选库存先准备完成，再进入提交阶段。
- [ ] 文件写入失败时，Authority、库存、Revision 和 Transcript 均不发生部分提交。
- [ ] 任何候选构建/注册表重建失败均回滚全部内存快照。
- [x] 候选响应投影失败发生在接管前；候选档案写入失败时，活动会话和活动 Store 保持原样。
- [ ] 补充进程级故障注入，覆盖档案提交后、内存接管中断的恢复语义。
- [ ] 进程崩溃边界有明确恢复语义；不把普通异常回滚等同于崩溃一致性。

### 3.3 Transcript / Replay 责任

- [x] 已建立并补全 Kernel ReplayLog、Authority ProjectedReplay、HostTranscript、只读导出、CharacterDomain 事件、ResourceWorld ExecutionEvent、CommitEnvelope/CommitFaultRecord 与库存档案的责任矩阵（`docs/ATB Next Host 转录与回放责任矩阵.md`）。
- [x] 矩阵明确各类记录的输入范围、持久化方式、可见性/私有信息、状态覆盖范围、编号坐标、导入权限和恢复能力；明确 CommitId、WorldVersion、ExecutionEvent.Sequence 与 GlobalTick 不可混用。
- [x] 明确 HostTranscript 是可回放的 Host 命令转录子集，不是完整 Host 命令审计；库存 archive 是当前快照，二者没有共同提交序号或崩溃恢复日志。
- [ ] 当前没有角色个体创建的 Transcript 操作；回放候选把最终档案中的角色视作转录基线，需决定这是否符合所需历史语义。
- [ ] 对每种库存变更验证正向重放与逆向恢复是否成对覆盖。
- [ ] 内容摘要不匹配、操作不支持、回放中途失败时，实时会话保持不变。

### 3.4 伤害与治疗

- [x] 基础武器与技能效果路径统一经过 DamagePacket → DefenseSnapshot → Settlement → StateCommit；基线行动不再直接拼接目标伤害数值。
- [x] 每个攻击段提交前重新捕获目标防御快照；多段攻击测试验证前段耗甲影响后段。
- [x] 治疗目标由调用方显式指定；普通治疗、友方治疗和吸血式治疗有独立目标测试。
- [x] 伤害先提交、死亡事件随后发出；致死包中的后续治疗不能复活目标。
- [x] 同通道抗性先合并舍入再分配回组件；不同通道按原始组件顺序消耗共享护甲池，结构化 Outcomes 保留顺序。
- [x] Authority 投影复制结构化 DamageOutcomes；战斗事件时间线优先显示 Outcomes，Detail 仅在 Outcomes 缺失时作为兼容展示。
- [ ] 统计与回放 UI 的所有消费者仍需端到端核对，确认不把 Detail 当作结构化数据输入。
- [x] 固定点 UI 显示改为完整 4 位小数，保留 1/10000 精度；新增浏览器格式测试已随 CI #1575（43 项 Node browser tests）通过；Host.Tests 89 项、Kernel.Tests 206 项、Scale.Tests 10 项均 0 Error / 0 Failed。CI：https://github.com/Lazyair150/space-game/actions/runs/52555377761

### 3.5 角色与装备个体关系

- [ ] 覆盖角色换装、角色切换、技能安装/卸载、武器删除、技能删除和战斗结束的完整关系生命周期。
- [ ] 覆盖相同模板下不同武器个体的技能槽独立性。
- [ ] 明确准备锁定、战斗编译、战斗运行和战斗结束各阶段的 Profile 快照与回写边界。
- [ ] 确保个体验证、内容上下文验证、存档迁移和 Host 入口验证各司其职。

## 3.6 旧 ATB 原型隔离

- [x] `atb-demo/src` 已添加冻结说明；明确禁止新增玩法、同步 Next 代码或进入默认验证。
- [x] `atb-demo/verify.bat` 默认只构建和测试 `next/AtbDuel.Next.slnx`，不再构建冻结原型。
- [x] `atb-demo/run.bat` 已标记为历史原型入口，并明确提示当前版本使用 `play.bat`。
- [x] 根目录旧 `AtbDuel.slnx` 已标记为冻结历史解决方案；当前主线解决方案为 `next/AtbDuel.Next.slnx`。
- [x] Next CI 的路径过滤已收窄到 `next/**` 与当前启动/验证脚本；冻结原型的 `src/content/tools/tests` 变更不会触发 Next CI。
- [x] Windows CI 已执行 `verify.bat --help` 入口烟测并通过（run #1568）。
- [x] `atb-demo/README.md` 已说明当前启动/验证入口和冻结区域。
- [x] `atb-demo/next/README.md` 已补充 Next 工程入口、项目职责、构建命令和 xUnit 测试执行方式。
- [ ] 继续核对历史 ContentTool、根目录旧内容包及旧工具入口，确认哪些只需保留作对照、哪些可移动到归档区；不得改动旧原型运行时代码。

## 4. P2：兼容代码与 Web 语义收敛

- [ ] 为旧内容字段建立读取/迁移边界；新内容只写当前正式字段。
- [ ] 逐项记录兼容字段是否仍写入、只读版本范围、迁移测试和退出条件。
- [ ] 迁移完成后删除无调用者的兼容包装、无效参数、重复投影和旧执行分支。
- [ ] 保持目标模式只有一份内核语义来源，Web 不自行重算射程、阵营、阻挡、随机候选或覆盖范围。
- [ ] 补充真实 Host DTO + 浏览器 E2E：中心锚点、空格施法、友伤、范围治疗、前排阻挡、尸体穿透、多段随机、装备更换和技能安装。
- [ ] 核对结构化伤害结果在战斗 UI、事件时间线和回放中的消费路径。

## 5. P2–P3：模块边界与文档治理

重构以职责和状态所有权为准，不以行数为目标。

- [ ] 将 PreparationSession 中可独立的纯验证、解析、快照和编译协作者拆出；保留唯一写入口和 Revision 所有权。
- [ ] 将 CharacterDomain 的纯转换、事件适配和配置构造协作者拆出；保留资源域事务边界。
- [ ] 整理 ContentPackV2 / ContentValidation 的定义与校验职责。
- [ ] 整理 LocalDuelService 的准备、战斗、候选重建和回放协调职责；不复制权威状态。
- [ ] 按状态、命令、视图拆分大型 Web Feature；不让多个模块共同拥有同一份 UI 状态。
- [ ] 建立测试覆盖矩阵，合并重复 Fixture，避免删除仍有独立边界价值的测试。
- [x] 架构总览已标记为历史审查快照，并链接到现行台账，避免旧 HEAD/旧 CI 状态冒充当前状态。
- [x] 已建立 Host Transcript / Replay 责任矩阵，记录候选回放提交顺序与未解决的崩溃恢复边界。
- [x] 已补充 atb-demo 工程入口说明、ATB Next README 和 Next-only 默认验证入口。
- [ ] 重新基于当前代码做一次完整架构审查，并建立可持续维护的测试覆盖矩阵。
- [ ] 归档已完成的过程记录；当前文档只保留现行设计、代码事实和未完成工作。

## 6. 验收规则

一个任务只有同时满足以下条件，才能从未完成移动到已完成：

1. 修改落在当前主线正确边界内。
2. 代码行为和用户确认的玩法语义一致。
3. 有针对失败路径的测试，而不只是字段/属性测试。
4. 实际执行了对应测试或构建；如依赖 CI，必须等到包含该提交的 CI 完成。
5. 检查提交差异，确认没有误改冻结区域、无关内容或历史项目。
6. 更新本台账，写明提交、测试命令和实际结果。

不要将待审查假设标记为 Bug；不要把未执行的测试标记为通过；不要为抽象而抽象，也不要为了减少文件数量拆散聚合状态所有权。
