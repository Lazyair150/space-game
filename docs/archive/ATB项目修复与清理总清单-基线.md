# **ATB 项目修复与清理总清单（历史基线，已归档）**

> 本文件是 2026-12-29 修订后的原始修复清单基线，保留用于追溯任务编号（TGT/TX/DMG/INS/WEB/CI/G/AUD）。
> 其开头的 HEAD `d6fe30c` 与「Windows 启动验证仍有失败」为当时的历史状态，**已被后续修复覆盖**，不再代表当前事实。
> 当前架构、已完成项与剩余问题请见 `docs/ATB当前架构总览与查漏补缺.md`、`docs/ATB项目问题总台账.md`、`docs/ATB执行记录.md`。

我会把这份清单分成两大类：**必须修正的逻辑与事务问题**，以及**长期累积的重复实现、兼容层、旧项目和文档垃圾**。这两类不能混为一谈：前者会造成游戏行为错误或数据不一致；后者会增加维护成本，但不能为了减少文件数量而误删仍在使用的兼容代码。

本次核对基于仓库 `Lazyair150/space-game` 的 `atb/code-review-hardening` 分支，当前 HEAD 为 `d6fe30c`。我也对照了最新 CI：Linux 构建、常规测试、性能测试和两组浏览器 E2E 已通过；Windows 启动验证仍有失败。因此，下面会标明哪些是已确认问题，哪些是需要专项验证的设计边界，不会把待审查事项冒充成已发生的故障。

## **一、必须修正的战斗逻辑问题**

### **1.1 目标选取与攻击形式：优先级最高**

相关代码：[TargetingPattern.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Kernel/Actions/TargetingPattern.cs?utm_source=chatgpt.com)、[ContentDefinitions.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Characters/Content/ContentDefinitions.cs?utm_source=chatgpt.com)。

P1：必须修复

**TGT-01：Reach 和 Width 仍然被错误地耦合。**

这是目前最明确的战斗规则问题。

当前 `ResolveCells` 不仅检查中心锚点是否在射程内，还会逐格检查攻击形式覆盖的格位是否也在射程内：

```csharp
if (cell is not null && battlefield.Distance(origin, cell) <= pattern.Reach)
    cells.Add(cell);
```

这样会导致攻击形式范围被射程截断。

应该改为：

- `Reach` 只限制中心锚点的放置位置。
- `Width` 决定中心锚点周围覆盖多少格。
- 只要覆盖格存在于战场拓扑中，就可以参与攻击形式解析。
- 覆盖格是否存在，属于战场边界规则，不属于射程规则。

**需要增加的测试：**

- 中心锚点恰好处于最大射程，宽度为 3，左右覆盖格仍然正常生效。
- 中心锚点超出射程，必须拒绝。
- 覆盖格超出战场边界，按照明确的边界规则处理。
- 自定义非连续 Cell 编号时，仍然正确展开攻击形式。

另外，当前 `PatternOutOfReach` 同时承担了锚点超出射程和攻击形式覆盖不完整两种情况。建议增加独立的 `PatternOutOfBounds` 拒绝码，避免前端给出错误提示。

**TGT-02：Free / Center 锚点模式没有完全落实到执行逻辑。**

当前 `PatternAnchorMode` 有：

- `Free`
- `Center`

但是执行时，`ResolveCells` 只要得到一个锚点，就会以该位置展开攻击形式。

同时 `IsLegacyUnitTargeted` 会根据 `Width`、`Affected`、`RequiresOccupant` 等属性判断是否进入旧路径。

结果是：

- `Anchor=Free` 并不保证真的使用自由选取模式。
- 宽度大于 1 的攻击形式即使没有显式设置 Center，也会进入需要锚点的路径。
- `Affected=Both` 或 `RequiresOccupant=false` 也会影响是否进入旧式单体路径。
- UI 展示的中心锚点语义可能与内核实际要求不一致。

建议明确唯一规则：

1. `Free`：在射程内自由选择目标，不自动展开中心格攻击形式。
2. `Center`：必须指定中心锚点，按照 Width 展开。
3. 不允许通过宽度、受影响阵营或是否要求占位，隐式推导锚点模式。
4. 如果某种新形态必须使用中心锚点，应在内容校验阶段直接拒绝不完整配置。

当前测试 `Center_anchor_mode_is_explicit_and_not_derived_from_width_or_affected` 主要验证属性值，而不是完整执行路径。需要补充真正的行为测试。

**TGT-03：中心格攻击的 Single 目标选择缺少明确规则。**

当前非旧式目标选取允许只提交 `TargetPositionId`，不提交 `TargetUnitId`。

当宽度覆盖范围内有多个单位时，`ResolveOccupants` 按 `UnitId` 排序，Single 模式再取第一个：

```csharp
var target = step.TargetUnitId is UnitId chosen
    ? occupants.FirstOrDefault(unit => unit.Id == chosen) ?? occupants[0]
    : occupants[0];
```

这意味着玩家只选择了一个中心格，最终却可能因为单位 ID 的大小而攻击某个目标。

需要明确：

- Single 是否必须指定具体目标单位？
- 如果只指定中心格，是否攻击中心格上的单位？
- 如果中心格没有单位，是否选择最近的受影响单位？
- 如果有多个目标，应该按照什么顺序选择？

我的建议是：**Single 必须有明确目标；中心格只负责确定攻击形式范围，不应该默默代替目标选择。**

**TGT-04：FirstUnit 的射线语义需要形成完整契约。**

这部分已经比上次好很多，当前实现能够区分：

- 受影响阵营；
- 是否穿透；
- 首个占位单位；
- 冻结单位；
- 死亡单位。

而且已经有友军阻挡、冻结阻挡、尸体不阻挡等测试。

仍需补齐以下边界：

- 中心锚点与攻击者处于同一格时，`direction=0`，目前不会执行射线阻挡。应明确这是允许的特殊范围攻击，还是需要双向射线。
- 宽度为 3 的 Group 攻击遇到第一个单位后，是只影响第一个单位，还是允许影响阻挡者之前的所有单位？
- 如果第一阻挡者属于不受影响阵营，攻击是否完全停止？当前实现是停止。
- 如果第一阻挡者被冻结，攻击是否停止？当前实现是停止。
- 第一阻挡者是否必须处于攻击形式覆盖格中，还是只要在射线经过的中间格就可以被命中？

当前实现选择了比较明确的射线语义：首个活着的占位单位截断射线，并且可能成为唯一目标。应把这一点写进正式设计文档和内容编辑器说明，避免将来有人把它理解为普通的“前排遮挡”。

**TGT-05：旧式目标判定与新式目标判定需要最终统一。**

当前仍然存在：

- `ActionTargeting`
- `TargetingResolver`
- `TargetingPattern.FromLegacy`
- `IsLegacyUnitTargeted`
- 旧 `TargetSide`
- 旧 `CanSelectTargetsBehindUnits`
- 新 `Affected`
- 新 `BlockerRule`

目前保留旧路径有兼容价值，但不能无限期保留两套执行规则。

需要：

1. 建立旧字段到新模式的迁移表。
2. 确认旧存档、旧转录、旧内容包仍然能正确解释。
3. 让新内容只使用新模式。
4. 给旧模式设置明确的兼容入口。
5. 在完成内容与回放迁移后，删除旧式执行分支。

不能直接删除 `ActionTargeting`，否则可能破坏旧内容和回放；但也不能让新功能继续在两套规则中分别实现。

### **1.2 战场拓扑与距离**

相关代码：[BattlefieldLayout.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Kernel/Environment/BattlefieldLayout.cs?utm_source=chatgpt.com)。

P1：必须修复

**TGT-06：自定义 Distance 缺少输入合法性验证。**

当前构造函数会将距离委托计算的结果物化到距离表中，但没有验证：

- 距离是否为负数；
- 自身到自身的距离是否为 0；
- A 到 B 和 B 到 A 是否一致；
- 是否存在不符合距离定义的数值。

这意味着错误的自定义距离函数可能造成：

- 负距离导致射程判定异常；
- 非对称距离导致两个方向的射程结果不一致；
- 非零自身距离导致自我定位异常。

建议至少验证：

\\[ d(a,b)\geq 0 \\]

\\[ d(a,a)=0 \\]

\\[ d(a,b)=d(b,a) \\]

如果这个概念采用数学意义上的距离，还应考虑三角不等式。

另外，需要明确自定义 Distance 和拓扑步进之间的关系。当前 `Step`、`Ray` 仍然依靠 Cell 坐标方向，距离则使用独立的距离矩阵。两者必须有明确约束，避免距离认为目标可达，但射线无法解释其路径。

**TGT-07：不要把当前一维拓扑误称为通用图拓扑。**

当前实现已经修复了连续 Cell 编号跨越未连接边的问题，也会拒绝同方向分叉。

这是正确的。

但当前实际支持的是：

- 一维线性拓扑；
- 不对称长度；
- 显式相邻关系；
- 中线连通或不连通；
- 自定义距离矩阵。

并不是任意网格、树形图、环形图或者一般图拓扑。

建议暂时保留一维限制。将来真的需要分叉、环形或二维战场时，再引入明确的方向、路径和射线策略，不要继续往当前 `Step` 里塞特殊判断。

## **二、伤害、治疗与战斗数值**

相关代码：[DamageSettlement.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Kernel/Combat/DamageSettlement.cs?utm_source=chatgpt.com)、[ActionContext.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Kernel/Actions/ActionContext.cs?utm_source=chatgpt.com)。

这一部分目前架构方向正确，不建议推翻。

已经建立的基本结构是：

```plaintext
攻击者属性、武器或技能
        ↓
DamagePacketComposer
        ↓
DamagePacket
        ↓
目标防御快照
        ↓
DamageSettlement
        ↓
DamageSettlementResult
        ↓
ActionContext 状态提交
        ↓
事件、事实、回放
```

后续需要完成以下工作。

### **2.1 必须补齐的逻辑**

**DMG-01：确保每个攻击段都读取最新防御。**

必须覆盖：

- 多段攻击；
- 多个目标；
- 前一段击破护甲；
- 前一段造成死亡；
- 前一段改变目标状态；
- 目标在战斗中途改变装备或属性的合法路径。

每段结算都应使用当时目标的防御快照，不能使用整次攻击开始时的旧快照。

目前已有相关测试，但还需要确保所有武器和技能路径都统一经过 `ApplyDamagePacket`。

**DMG-02：明确治疗对象与伤害对象的关系。**

当前 `DamagePacket` 允许同时携带伤害和治疗，`ActionContext.ApplyDamagePacket` 也提供了独立的 `healingTarget`。

当前提交顺序是：

1. 结算伤害；
2. 修改护甲和 HP；
3. 判断死亡；
4. 再执行治疗；
5. 死亡单位不能复活。

这个规则可以保留，但需要正式明确：

- 普通治疗：治疗目标就是当前目标。
- 吸血：治疗目标是攻击者。
- 伤害后治疗自己：需要显式指定。
- 范围治疗：每个目标各自结算。
- 伤害与治疗同时发生且目标死亡：不会复活。

另外，当前代码允许未来调用方传入 `healingTarget`，但现有 `SkillEffectResolver` 使用的是默认目标。不能因为接口存在，就认为吸血等特殊治疗语义已经完整实现。

**DMG-03：明确多通道结算顺序。**

当前多个伤害通道按 packet 原始顺序消耗相应护甲池。

这可能影响：

- 哪个通道消耗了多少护甲；
- 哪个通道发生溢出；
- 哪个通道触发护甲击破标记；
- 事件中逐通道的结果归属。

需要决定：

- 内容作者是否可以控制通道顺序？
- 相同通道是否应该合并？
- 回放是否必须保留原始顺序？
- UI 是按实际结算顺序展示，还是按固定通道顺序展示？

不能让展示层重新排列后又试图推算原始结算结果。

**DMG-04：结构化伤害结果必须成为唯一正式消费方式。**

当前保留了结构化 `Outcomes`，也保留旧的 `Detail` 字符串。

后续应当：

- 战斗 UI 使用结构化结果；
- 回放使用结构化结果；
- 统计和伤害分析使用结构化结果；
- `Detail` 只作为旧协议兼容字段；
- 不再允许新代码解析 `Detail` 字符串获得战斗数据。

还需要明确固定点数值舍入规则，防止逐通道显示数值相加后与最终 HP 实际损失产生误解。

### **2.2 明确暂时不需要修改的数值设计**

以下内容是当前已经接受的设计边界，不应为了所谓通用性而重新抽象：

- 攻击属性使用物攻或法攻二选一。
- 当前版本不支持混合物理与魔法攻击属性。
- 攻击属性贡献是额外贡献，不是整个面板的倍率缩放。
- 面板为 0 时，属性系数不产生伤害。
- 参数化服务于玩法变化，不需要把所有常数全部变成配置。
- DamagePacket 不负责目标选择、阵营、随机和攻击段数。

未来真的需要混合属性攻击时，再增加明确的属性贡献列表，不要现在就提前引入复杂系统。

## **三、角色个体、装备与技能安装关系**

相关区域：

- `AtbDuel.Characters/Domain`
- `AtbDuel.Authority/Preparation`
- `AtbDuel.Characters/Content`

当前独立个体模型已经有较好的基础。角色、武器、防具、技能都是独立个体，装配关系是组合关系，这个方向应继续保持。

### **3.1 必须完成的关系一致性检查**

P1–P2：重点验证

**INS-01：技能安装关系的完整生命周期。**

已有 `SkillInstallationRegistry` 等机制，需要继续确认：

| 操作        | 必须保证                 |
| --------- | -------------------- |
| 角色更换武器    | 旧武器的技能安装关系正确失效或保留在库存 |
| 角色切换      | 不把原角色技能错误注册给新角色      |
| 技能转移      | 旧位置解除，新位置注册，不能同时占用   |
| 武器删除      | 关联技能不会残留在战斗可用注册表     |
| 技能删除      | 所有装备关系和订单引用得到处理      |
| 战斗结束      | 不把战斗期间的临时状态错误写回库存    |
| 同模板不同武器个体 | 技能槽与安装关系仍然独立         |

特别要测试两个武器个体使用同一个武器模板的情况。

不能因为模板 ID 相同，就把两个武器个体的技能槽当成同一份数据。

**INS-02：角色与装备的快照时间点。**

需要明确：

- 准备阶段可以修改什么；
- 锁定阶段冻结什么；
- 编译战斗时复制什么；
- 战斗期间哪些数据允许变化；
- 战斗结束后哪些变化会回写库存。

尤其需要防止战斗中继续读取玩家库存的可变 Profile，造成同一场战斗的属性来源发生变化。

**INS-03：统一个体验证与上下文验证的边界。**

`CharacterInstance.Validate` 已经补充了数值范围、资源库存和集合防御复制，这是正确的。

后续应确保：

- 个体验证负责自身结构、标量范围、集合完整性；
- 内容上下文验证负责模板引用、类别、JAR 形状和规则；
- 存档迁移负责旧版本兼容；
- Host 入口不能绕过任何必要验证。

不能依赖“正常情况下只有某个创建入口会被调用”。

### **3.2 需要减少的重复验证代码**

**INS-04：武器与防具定义比较容易漏字段。**

`PreparationSession.WeaponDefinitionsEquivalent` 目前采用人工逐字段比较。

之前已经发生过新增加的目标模式字段没有纳入比较的问题。

建议：

- 给内容定义建立统一的结构等价判断；
- 或者提供稳定的定义指纹；
- 新增字段时有自动测试提醒；
- 不要让不同类各自手写一套不完整的等价判断。

**INS-05：技能等级校验存在重复维护风险。**

`ContentValidation` 和 `SkillPowerTierResolver.Validate` 都承担部分技能等级规则验证。

之前已经出现过一边使用旧 `TargetSide`，另一边使用新 `Affected` 的不一致问题。

建议把共同规则收敛到一个验证器，两个调用入口只传入不同上下文，不重复维护同一条玩法规则。

## **四、Host、持久化与事务一致性**

这一部分是当前项目除战斗规则以外，我认为最值得投入精力的区域。

相关代码：

- [LocalDuelService.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Host/LocalDuelService.cs?utm_source=chatgpt.com)
- [PlayerCharacterCollectionStore.cs](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/atb-demo/next/src/AtbDuel.Host/PlayerCharacterCollectionStore.cs?utm_source=chatgpt.com)
- `PlayerCharacterCollectionFileAdapter.cs`
- `PreparationSession.cs`
- `LocalDuelTranscriptReplayer.cs`

### **4.1 Store 资源生命周期**

P1：必须修复

**TX-01：PlayerCharacterCollectionStore 的释放责任不完整。**

`PlayerCharacterCollectionStore` 实现了 `IDisposable`，内部持有档案锁 `_archiveLock`。

但当前 `LocalDuelService.Dispose()` 只释放 `_session`，没有释放 `_characterCollection`。

同时存在一个特殊情况：

- `Reset` 候选会话与活动会话共享同一个 Store；
- `ImportTranscript` 会创建隔离候选；
- `AdoptSessionFrom` 会接管候选的 Store；
- 候选服务可能随后被 `Dispose`。

因此不能简单地在每次 `Dispose` 中释放 Store，否则会把活动服务正在使用的 Store 一起释放。

需要增加明确的所有权规则：

1. 谁创建 Store，谁默认拥有释放责任。
2. 共享只读 Store 的候选不拥有释放责任。
3. 候选接管后，所有权必须转移。
4. 旧 Store 只能在新 Store 接管成功后释放。
5. Reset、Import、Adopt、Dispose 的所有路径必须保证只释放一次。
6. 异常时不能提前释放仍在使用的 Store。

建议通过明确的所有权标记或引用租约解决，而不是依靠进程退出自动回收。

### **4.2 跨层持久化事务**

P1：必须完善

**TX-02：Authority 状态与库存档案的跨层提交还没有完全形成统一事务。**

当前已经有：

- 单文件原子替换；
- Store 内部失败回滚；
- `PreparationSession.Checkpoint`；
- `persist:false` 暂存；
- `SavePendingChanges`；
- Host 写操作的部分补偿逻辑。

但 Store 和 Authority 是两个独立的状态拥有者。

需要把每个写入用例都整理成统一流程：

```plaintext
读取当前状态
    ↓
创建候选状态 / Checkpoint
    ↓
执行候选业务操作
    ↓
验证 Authority 状态
    ↓
准备库存档案
    ↓
原子持久化
    ↓
提交 Revision / Transcript
    ↓
返回成功结果
```

任何一步失败，都必须保证：

- 库存没有部分残留；
- Authority 没有部分提交；
- Revision 没有错误增加；
- Transcript 没有记录未提交操作；
- 不会出现 UI 显示成功但档案未保存的情况。

需要重点审查角色创建、装备创建、装备删除、技能创建、技能转移、角色换装和准备阶段 `SetSlot`。

**TX-03：必须增加 Host 文件写入故障注入测试。**

当前已经有部分档案保护和回滚测试，但还缺少完整的文件写入失败测试。

建议模拟：

- 临时文件创建失败；
- 临时文件写入失败；
- 原子替换失败；
- 替换成功但后续状态提交失败；
- 多个库存变更中途失败；
- 候选会话接管失败。

重点不是证明 `File.Move` 可以工作，而是证明跨层状态不会分叉。

### **4.3 命令幂等性**

P2：可靠性专项

**TX-04：当前 Revision 不能代替 CommandId。**

这是一个尚未解决的可靠性设计问题。

例如：

1. 浏览器提交创建武器。
2. Host 已经完成创建并写入档案。
3. HTTP 响应在网络中丢失。
4. 浏览器不知道是否成功。
5. 用户再次提交创建请求。

Revision 可以阻止过期请求，但不能保证第二次请求返回第一次的结果。

建议未来增加：

- `CommandId`；
- 持久化命令收据；
- 命令执行结果快照；
- 与库存档案一致的提交机制；
- 重复命令返回原结果。

不建议仅使用内存 HashSet 做去重，因为 Host 重启后就会失效。

### **4.4 转录和回放**

**TX-05：建立回放类型和责任矩阵。**

当前项目中有多种记录系统：

| 系统                                    | 作用            |
| ------------------------------------- | ------------- |
| Kernel ReplayLog                      | 内核级确定性重建      |
| Authority ProjectedReplay             | 受观察者权限限制的只读回放 |
| HostTranscript                        | Host 已接受命令的转录 |
| ResourceWorld ExecutionEvent          | 资源世界执行过程事件    |
| ResourceWorld CommitEnvelope / Record | 有界提交记录        |
| ResourceWorld CommitFaultRecord       | 故障诊断          |

这些机制不是同一套日志。

尤其是 `HostTranscript` 当前主要是进程内命令历史，不能当作持久化审计日志，也不能承担崩溃恢复职责。

需要明确每种记录：

- 输入是什么；
- 是否持久化；
- 是否包含隐藏信息；
- 是否能重建完整状态；
- 是否兼容旧版本；
- 是否允许导入；
- 是否允许对外公开。

**TX-06：继续核对回放重建的状态覆盖范围。**

现在正向回放和逆向库存恢复已经分别集中到 `LocalDuelTranscriptReplayer` 与 `HostCollectionTranscriptRewinder`，旧的重复解释器已经收敛，这个方向应保留。

接下来需要验证：

- 所有库存变更是否都有逆向恢复规则；
- 新增命令是否同时实现正向和逆向解释；
- 角色、武器、防具、技能的 Profile 是否全部可还原；
- 内容版本变化后，旧转录是否能够正确拒绝或迁移；
- 摘要不匹配时，实时会话是否完全不受影响。

**TX-07：完善 ATB ResourceWorld 资源转移的故障记录。**

当前 ATB 自身的 `CharacterDomain.TransferResourcesTo` 明确采用允许部分提交的宏事件：

- `NotEligible`：双方不变；
- `Completed`：全部完成；
- `Faulted`：保留已完成的子步骤，冻结双方资源域。

这是可以接受的设计，但 `Faulted` 需要提供充分的结构化部分提交记录。

建议记录：

- 已完成的子步骤；
- 已转移的 JAR；
- 未完成的步骤；
- 失败原因；
- 转移前后资源版本；
- 是否需要人工恢复。

否则出现部分提交后，虽然系统被冻结，却难以解释具体发生了什么。

## **五、Web 前端与交互语义**

当前 `app.js` 已经从原先的单体结构收敛为组合根，这是实质性进步，不应该再把“拆分 app.js”当作未完成任务。

但目前功能模块仍然比较大。

P2：维护性工作

### **5.1 模块继续拆分**

当前最大的几个模块：

| 模块                      | 文件大小    |
| ----------------------- | ------- |
| preparation-editor.js   | 约 48 KB |
| character-collection.js | 约 46 KB |
| domain.js               | 约 46 KB |
| preparation.js          | 约 40 KB |
| battle.js               | 约 36 KB |

建议后续按变化原因拆分：

- 准备工作台：视图、控件状态、表单验证、命令提交；
- 角色库：角色编辑、装备编辑、技能库存；
- 战斗界面：战斗状态、目标选择、行动预览、事件展示；
- 领域信息：角色详情、资源域、装备属性；
- 回放：回放状态、事件筛选、只读视图。

不要只是把一个大文件切成十个文件，却让它们继续互相访问所有内部状态。

### **5.2 前后端语义一致性**

**WEB-01：新目标模式必须只有一份语义来源。**

Web 不能自行重算：

- 射程；
- 受影响阵营；
- 中心锚点；
- 射线阻挡；
- 随机候选；
- Group 覆盖范围；
- 空格施法规则。

应以 Host / Authority 投影为准。

尤其要确认：

- UI 不把随机候选集合显示成实际命中结果；
- UI 不把友军阻挡显示为可以穿透；
- UI 不把 Width 错误地当作 Reach；
- UI 不把中心锚点字段缺失误认为普通自由选取；
- 伤害详情使用结构化结果。

**WEB-02：增加新目标模式的端到端测试。**

应覆盖：

- 中心锚点点击；
- 空格施法；
- 友伤；
- 范围治疗；
- 前排阻挡；
- 尸体穿透；
- 多段攻击；
- Random 候选预览；
- 武器更换；
- 技能安装和卸载。

这些不能只测 JavaScript 函数，还要通过真实 Host DTO 和浏览器交互验证。

## **六、启动、CI 与工程验证**

P1：必须修复

**CI-01：修复 Windows Launcher Smoke 的 URI 拼接。**

当前 Workflow：

[atb-next-ci.yml](https://github.com/Lazyair150/space-game/blob/atb/code-review-hardening/.github/workflows/atb-next-ci.yml?utm_source=chatgpt.com)

失败位置在模块资源请求：

```powershell
"$uri$required?v=$($build.appModulesSha256)"
```

PowerShell 最终拼出了错误 URI：

```plaintext
http://127.0.0.1:5188=5a041111...
```

可以改成明确的字符串拼接：

```powershell
$moduleUri = '{0}{1}?v={2}' -f $uri, $required, $build.appModulesSha256
$moduleResponse = Invoke-WebRequest -UseBasicParsing $moduleUri
```

修复后重新执行 Windows Launcher Smoke，确认：

- 两次 `play.bat` 启动成功；
- 旧 Host 正确退出；
- 新 Host 正确启动；
- `/api/meta` 正常；
- `/api/build` 正常；
- `app.js` 哈希匹配；
- 每个 ES Module URL 都正确；
- 技能编辑器模块真实返回内容；
- Host 退出时清理进程。

**CI-02：处理 GitHub Actions 的 Node 20 弃用警告。**

当前日志显示部分 Actions 仍使用 Node 20 运行时，并出现 Node 24 强制兼容运行的警告。

应更新到支持当前运行时的 Actions 版本，避免未来 Runner 升级后突然失败。

**CI-03：建立清晰的质量门禁。**

当前已经有 10 个 .NET 测试项目、浏览器测试和性能测试。

建议把 CI 结果明确分成：

1. 编译；
2. 内容包校验；
3. 架构依赖检查；
4. 单元测试；
5. 集成测试；
6. 浏览器 E2E；
7. 性能预算；
8. Windows 启动与资源校验。

任何一项失败，都不能将整个项目标记为通过。

## **七、项目累积的重复代码、兼容层与历史垃圾清理**

这一部分是你特别提出的重点。

我认为项目目前最大的问题不再是简单的单体文件，而是**多代项目共存、兼容模型长期保留、设计文档不断追加、相同领域逻辑存在多个维护入口**。

下面按实际清理对象列出。

### **7.1 旧 ATB 原型与 Next 并存**

G1：需要处理

当前结构：

```plaintext
atb-demo/
├── src/              旧 ATB 原型
├── tests/            旧 ATB 测试
├── tools/            旧 ContentTool
├── AtbDuel.slnx
├── run.bat            旧启动入口，5180
│
└── next/
    ├── src/           当前 ATB Next
    ├── tests/         当前测试
    ├── tools/         当前 ContentTool
    ├── AtbDuel.Next.slnx
    └── content/
```

这里需要区分：

- `atb-demo/next` 是当前主线；
- `atb-demo/src` 是旧原型。

旧原型已经被标记为冻结的 M0–M5 版本，但仍然保留完整代码、测试、ContentTool 和启动脚本。

#### **清理任务**

- 明确 `atb-demo/next` 是唯一当前 ATB 主开发入口。
- 将旧原型移动到 `archive/atb-prototype-m0-m5`，或明确保留为只读历史项目。
- 旧项目使用独立的 `verify-legacy.bat`。
- 当前 `verify.bat` 默认只验证 ATB Next。
- 明确 `run.bat` 是旧原型入口。
- 明确 `play.bat` 是当前 ATB 入口。
- 在根 README 中只把 `play.bat` 作为当前游戏启动方式。
- 清理旧项目中已经不再被当前系统引用的脚本、配置和内容工具。

不建议立即删除旧原型。它可以作为历史参考，但不应该继续和当前主线混在一起。

### **7.2 新旧目标模式字段长期并存**

G2：需要处理

当前新旧模型同时存在：

| 旧字段或机制                        | 新字段或机制                   |
| ----------------------------- | ------------------------ |
| `TargetSide`                  | `Affected`               |
| `CanSelectTargetsBehindUnits` | `BlockerRule`            |
| 旧目标单位选择                       | `TargetPositionId` 中心格选择 |
| 旧式 `ActionTargeting`          | `TargetingResolver`      |
| 隐式旧模式判断                       | `PatternAnchorMode`      |
| 旧 `Effect` / `Value`          | `Effects`                |
| `DamagePerHit` 兼容摘要           | `DamagePanel`            |

部分字段确实需要为了旧内容、存档和回放而保留。

但需要为每一个兼容字段建立：

- 当前是否仍在写入；
- 是否只用于读取；
- 是否仍被新内容使用；
- 哪些版本需要支持；
- 什么时候可以删除。

#### **清理任务**

- 为旧内容建立迁移器。
- 让新内容只写新字段。
- 旧字段只在加载和兼容转换时出现。
- 统一转换成一个内部 `TargetingPattern`。
- 禁止业务代码直接同时读取新旧字段。
- 旧存档与转录通过迁移测试后，删除过期执行路径。
- 最终移除 `ActionTargeting` 中不再需要的旧规则实现。

尤其需要清理 `IsLegacyUnitTargeted` 这种通过多个属性组合来推断兼容模式的方式。最好使用明确的兼容状态，而不是让规则属性决定执行路径。

### **7.3 内容模型重复定义**

**G3：抽取通用目标模式定义。**

目前武器和技能分别拥有一组相似的目标模式字段。

建议在内容层抽取公共定义，例如：

```plaintext
TargetingPatternDefinition
├── Reach
├── Width
├── Affected
├── AllowSelf
├── Blocker
├── RequiresOccupant
└── Anchor
```

武器与技能各自保留自己的攻击数值、效果、段数和其他内容属性，但目标模式使用同一个结构。

这样未来增加：

- 新的受影响阵营；
- 新的阻挡类型；
- 新的锚点模式；
- 新的范围形状；

就不需要同时修改武器和技能两套定义。

### **7.4 兼容性方法和无效参数清理**

**G4：删除不再具有实际意义的兼容代码。**

例如 `PreparationSession` 中：

```csharp
private SkillLibrary GetOrCreateSkillLibrary(
    int seatIndex,
    string characterInstanceId)
    => _skillInventories[seatIndex];
```

这里 `characterInstanceId` 已经不再参与逻辑，仅仅保留兼容方法签名。

这类代码需要统一扫描：

- 不使用的参数；
- 只为旧命名保留的方法；
- 只做一层转发的包装方法；
- 旧字段的重复投影；
- 不再使用的 DTO 属性；
- 不再被调用的旧事件处理器。

清理原则：

**如果一个方法只为了维持已经迁移完成的旧调用方式存在，就应该在调用方迁移完成后删除。**

不能无限期保留所有历史接口。

### **7.5 大型 C# 文件拆分**

G5：维护性重构

当前 ATB Next 有约 236 个 C# 源文件。部分文件已经大到不适合继续承载多种职责。

主要对象：

| 文件                    | 大致大小  | 建议                     |
| --------------------- | ----- | ---------------------- |
| ContentPackV2.cs      | 93 KB | 按内容定义类型拆分              |
| ContentValidation.cs  | 67 KB | 按角色、装备、技能、规则拆分验证器      |
| PreparationSession.cs | 48 KB | 拆纯验证、解析、快照和编译协作者       |
| CharacterDomain.cs    | 44 KB | 分离纯转换、事件适配和配置构造        |
| AuthoritySession.cs   | 42 KB | 继续按明确用例拆分              |
| KernelMatch.cs        | 42 KB | 分离只读投影和辅助计算，保留核心状态所有权  |
| DamageSettlement.cs   | 27 KB | 拆 packet、结果、固定点运算和结算策略 |

这里有一个重要原则：

**不要为了减少行数，把一个领域聚合拆成多个可以各自修改同一状态的对象。**

尤其是：

- `PreparationSession` 必须保持单一写入口；
- `KernelMatch` 必须保持确定性状态拥有权；
- `CharacterDomain` 必须保持资源域事务边界；
- `AuthoritySession` 必须保持唯一权威状态。

拆分纯函数和职责协作者是好事，拆散状态所有权则可能制造更严重的问题。

### **7.6 前端模块过大**

**G6：前端功能模块继续细分。**

虽然 `app.js` 已经成功收敛为组合根，但 `preparation-editor.js`、`character-collection.js`、`domain.js`、`preparation.js`、`battle.js` 仍然很大。

需要检查是否存在：

- 同一个表单状态被多个模块分别维护；
- 同一个请求逻辑被不同页面复制；
- 同一个目标模式文案在不同模块独立计算；
- 多个模块分别处理相同的错误码；
- 一个模块直接修改另一个模块内部状态；
- 同一个渲染函数同时负责数据解析和 DOM 更新。

建议将每个模块按“状态、命令、视图”拆分，而不是按代码长度机械切割。

### **7.7 文档重复和过时记录**

G7：需要处理

当前 `docs` 下有 15 份 ATB 相关 Markdown 文档。

主要文档：

- `ATB全面代码复审与运行环境验证报告`
- `ATB当前架构总览与查漏补缺`
- `ATB攻防数值模型-代码审查问题总档案`
- `ATB攻防数值模型重构-差距分析与任务纲领`
- `ATB攻防数值模型重构-执行记录`
- `ATB架构重构行动方案与实施纲领`
- `ATB模块边界与架构重构设计`
- `ATB独立个体模型审计与迁移矩阵`
- `ATB独立个体目标领域模型与迁移方案`
- `ATB独立个体与组合系统任务指导纲领`
- `ATB阶段A-B与Web战斗语义交付记录`
- `ATB-配置自由与领域边界纠偏`
- `Web端设计纲领`
- `数值设计规格`
- `ATB临时战斗数值Demo表`

目前的问题：

1. 设计纲领、任务纲领、差距分析和执行记录有部分重复。
2. 架构总览仍然保留旧提交基线。
3. 部分报告仍然声称没有运行测试，但最新 CI 已经执行。
4. 文档中的代码规模统计与当前代码不一致。
5. 已经完成的阶段内容仍然在多个文档中重复出现。
6. 旧的单体 `app.js` 问题在历史文档中仍然被写成当前问题。

#### **建议的文档结构**

**保留为当前正式文档**

- 独立个体与组合系统任务指导纲领：领域原则。
- Web 端设计纲领：前端交互原则。
- 数值设计规格：数值规则。
- ATB 当前架构总览：当前代码事实。
- ATB 项目问题总台账：尚未解决的问题。
- ATB 执行记录：每轮修改和验证结果。

**归档为历史材料**

- 旧版全面代码复审报告。
- 旧版差距分析与任务纲领。
- 已经完成的阶段交付记录。
- 已经被新架构取代的旧迁移方案。
- 临时数值 Demo 表（明确标记为非正式平衡数据）。

不建议删除历史记录。应该把已经完成的过程记录移到 `docs/archive/`，当前问题台账只保留仍然有效的内容。

### **7.8 重复测试和测试辅助代码**

**G8：建立测试覆盖矩阵，不要盲目删测试。**

目前 Next 测试目录约有 186 个 C# 测试文件，分布在 10 个测试项目中。

测试数量多本身不是垃圾。

真正需要清理的是：

- 同一个规则被三个测试文件重复验证；
- 旧原型和新系统测试重复，但旧原型已经冻结；
- 多个测试项目各自维护相同的初始化 Fixture；
- 测试只验证字段存在，没有验证实际行为；
- 测试只检查方法返回值，没有检查事件、状态和回放；
- 过度依赖反射检查内部方法名，导致重命名也会破坏测试；
- 旧版本兼容测试没有明确版本范围。

建议建立：

```plaintext
测试类型
├── Domain 单元测试
├── Kernel 规则测试
├── Authority 事务测试
├── Host HTTP / 持久化测试
├── Integration 跨层测试
├── Browser E2E
└── Scale / Performance
```

每条核心规则应有一个明确的主测试入口。跨层测试则验证不同层之间的契约，而不是重复实现同样的单元断言。

### **7.9 注释和代码格式垃圾**

**G9：统一清理过时注释、重复 XML 文档和不准确术语。**

已经发现的例子：

- `ContentDefinitions.cs` 对 `CanSelectTargetsBehindUnits` 的说明仍然倾向于“目标阵营中第一个可选角色阻挡”，与现在 `FirstUnit` 的全阵营占位阻挡语义不一致。
- `ActionContext.cs` 的 `ApplyDamagePacket` 前面存在连续重复的 XML `<summary>`。
- 一些历史文档仍然使用旧的单体前端结构描述。
- 一些旧注释仍把 `SkillLibrary` 描述为角色级所有权，而当前已经是席位级库存。
- 一些兼容方法保留旧名字，但实际参数已不再使用。

清理要求：

- 所有公开类型、重要方法的 XML 注释准确；
- 关键玩法语义使用统一中文说明；
- 保留必要的英文类型、协议和字段标识；
- 不保留互相矛盾的注释；
- 不允许一个注释描述旧规则、实际代码执行新规则。

## **八、需要继续专项审查，但目前不能直接认定为 Bug 的项目**

下面这些是我认为不能漏掉的设计边界。它们值得检查，但在找到明确失败路径之前，不应该直接修改。

| 编号     | 审查内容    | 要验证什么                               |
| ------ | ------- | ----------------------------------- |
| AUD-01 | 预览分叉    | 预览是否会污染 RNG、缓存、事件和正式状态              |
| AUD-02 | 候选会话    | Reset、Import、Adopt 异常时旧会话是否完整保留     |
| AUD-03 | 隐私投影    | 热座交接、观战、回放是否泄露其他席位私有信息              |
| AUD-04 | 事实与兼容镜像 | Dead、Frozen、Lost 等事实是否始终保持一致        |
| AUD-05 | 战斗结束清理  | 死亡单位占位到回合末清理的生命周期是否一致               |
| AUD-06 | 订单编译    | 订单读数、技能定义和正式战斗绑定是否使用同一份冻结数据         |
| AUD-07 | 技能安装    | 角色、武器、技能个体的身份关系是否全生命周期一致            |
| AUD-08 | 概念替换    | 替换战场、时序、可见性和规则集时，是否重建全部派生状态         |
| AUD-09 | 内容版本    | 老存档、老转录和新内容包是否存在语义漂移                |
| AUD-10 | 资源世界    | 后端故障、部分提交、事件顺序和恢复信息是否完整             |
| AUD-11 | API 并发  | Revision 检查与 Host 串行队列是否覆盖所有写入口     |
| AUD-12 | 回放摘要    | Canonical Digest 是否覆盖所有会影响战斗结果的规则输入 |

还有一个已经明确的规则需要保留：`ActionPipeline` 目前先检查整个计划的结构，再逐步检查目标合法性。它会让后面步骤的结构冲突优先于前面步骤的目标错误。这是代码中明确写出的拒绝优先级契约，不是偶然错误。除非你决定改变玩家看到的拒绝顺序，否则不要改动它。

## **九、建议实际执行顺序**

上面的项目很多，不应该一次性全部重构。我建议按以下完整切片实施。

### **第一阶段：战斗规则正确性**

最高优先级

- 修复 Reach / Width 耦合。
- 统一 Free / Center 的真实执行语义。
- 修复 Single 中心格目标选择不明确的问题。
- 验证 Distance 矩阵。
- 分离 PatternOutOfReach 与 PatternOutOfBounds。
- 补齐射线、冻结、友军和死亡单位边界测试。
- 更新内容定义和 UI 语义说明。

**验收：** 所有目标选取模式由同一规则管道执行；旧模式和新模式的边界行为都有明确测试。

### **第二阶段：Host 事务与持久化**

最高优先级

- 修复 Store 档案锁的生命周期所有权。
- 逐个审查 Host 库存写操作。
- 完成 Authority / Store 跨层回滚。
- 增加文件写入故障注入测试。
- 补齐 ATB ResourceWorld 资源转移 Faulted 记录。
- 建立 Transcript / Replay 范围矩阵。

**验收：** 任意写入步骤失败，活动会话和库存档案均不留下不一致状态。

### **第三阶段：Windows 与 CI 收口**

- 修复 PowerShell 模块 URI 拼接。
- 重新执行 Windows Launcher Smoke。
- 更新 GitHub Actions 运行时版本。
- 重新验证 play.bat 启动、重启和资源哈希。
- 确认 Linux 与 Windows CI 同时通过。

**验收：** 所有质量门禁全绿，而不是只有 Linux 测试通过。

### **第四阶段：兼容代码与重复逻辑清理**

- 统一 TargetingPattern 内容定义。
- 清理旧 TargetSide / CanSelectTargetsBehindUnits 使用入口。
- 迁移完成后删除旧 Targeting 执行分支。
- 统一技能等级验证器。
- 统一定义结构比较机制。
- 删除已经无调用者的兼容包装方法和参数。
- 清理旧字段重复投影。

**验收：** 每条玩法规则只有一个正式实现入口；兼容逻辑有明确版本边界。

### **第五阶段：旧 ATB 原型隔离与历史代码治理**

- 隔离旧 ATB 原型。
- 将旧原型测试从默认质量门禁移出。
- 整理旧 ContentTool、启动脚本和内容文件。
- 检查旧原型是否仍有被当前主线误引用的配置、脚本或工具。
- 明确旧原型的归档位置、只读状态和独立验证入口。

**验收：** 开发者不会误启动旧游戏，也不会把已经冻结的旧原型误认为当前主线。

### **第六阶段：大文件和模块边界重构**

- 拆分 ContentPackV2 / ContentValidation。
- 整理 PreparationSession。
- 整理 CharacterDomain。
- 整理 AuthoritySession / KernelMatch。
- 整理 PlayerCharacterCollectionStore。
- 细分前端大型 Feature。
- 清理重复 Fixture 和过度依赖反射的测试。

**验收：** 不是单纯减少行数，而是每个模块具有明确职责和状态所有权。

### **第七阶段：文档与工程收尾**

- 更新当前架构总览的 HEAD 和验证状态。
- 整理当前问题总台账。
- 归档历史报告。
- 合并重复任务纲领。
- 清理过时注释和 XML 文档。
- 建立长期维护的架构不变量清单。

**验收：** 新成员只看当前正式文档，就能理解真实架构、剩余问题和正确启动方式。

## **十、当前已经完成的工作，不要重复推翻**

为了避免后续清理又把已经修复的内容重新做一遍，下面这些应当作为现有基线保留：

| 已有成果                         | 当前判断     |
| ---------------------------- | -------- |
| 友军与敌军的阻挡规则分离                 | 已修正      |
| 冻结单位阻挡、死亡单位不阻挡               | 已修正并有测试  |
| BattlefieldLayout 按显式邻接步进    | 已修正      |
| 分叉的一维拓扑拒绝                    | 已实现      |
| CharacterInstance 自身数值和库存验证  | 已补充      |
| DamagePacket 与结算器职责分离        | 已贯通      |
| 每段攻击刷新目标防御快照                 | 已有测试覆盖   |
| Random 多段攻击重新抽取合法目标          | 已实现      |
| 死亡单位回合末统一清理                  | 已有明确契约   |
| 前端 app.js 组合根                | 已完成第一轮收敛 |
| HostTranscript 正向回放解释器统一     | 已完成第一轮收敛 |
| Linux Debug / Release / 内容校验 | 最新 CI 通过 |
| 浏览器战斗与准备 E2E                 | 最新 CI 通过 |

最新 CI：[ATB Next CI #1532](https://github.com/Lazyair150/space-game/actions/runs/52529869803?utm_source=chatgpt.com)

**当前质量状态**

.NET 常规测试

1227 通过

性能测试

10 通过

Linux 构建与浏览器 E2E

通过

Windows Launcher Smoke

待修复

## **最终结论**

我认为现在项目最需要解决的，不是再增加更多抽象、更多接口或者更多配置项，而是三个更根本的问题：

1. **规则必须真正统一。** 目前目标模式的 Reach、Width、Anchor 还没有完全做到概念独立；这是实际战斗逻辑中最值得优先修复的部分。
2. **状态必须可靠提交。** Host、Authority、库存和 ATB 自身资源世界之间的状态提交与释放责任，需要形成明确的事务边界。
3. **历史代码必须有退出机制。** 旧原型、旧字段、兼容路径、旧文档都可以暂时存在，但必须知道为什么存在、由谁维护、什么时候删除。

还有一点需要特别强调：我不建议把这次任务变成一次“删文件竞赛”。真正应该清理的是重复规则、重复状态、重复执行入口和失效的兼容机制。历史项目和历史测试可以归档，必要的兼容层可以暂时保留。

**这份清单可以作为下一阶段的正式修复台账。** 执行时建议每个阶段形成一个完整功能切片，每个切片都包含代码修改、回归测试、实际构建结果、CI 结果和文档更新；不要只提交一堆拆文件或改命名的提交。</long_text_quote>给你新任务，按照它的指示做，做完为止再回复</user_query>