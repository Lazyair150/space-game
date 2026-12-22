# ADR-0033 — 公共技能实例库存与订单绑定效果档案

- 状态：Accepted for implementation（功能分支验收中，尚未合并）
- 日期：2026-12-23
- 相关分支：feature/character-weapon-skill-domain
- 相关 ADR：ADR-0031、ADR-0032

## 背景

原有实现将技能实例主要建模为角色/武器 owner-scoped 集合，并在准备编译时根据模板默认授权生成实例。角色、武器和技能因此缺少一个独立的、可被准备阶段选择的库存与装备关系。订单方案的 Difficulty 还容易与技能效果档位混淆，效果参数也缺少实例方案级覆盖能力。

产品语义已由用户明确：
1. 技能库存是独立公共库存。
2. 安装时槽位引用库存中的原技能实例，不复制实例。
3. 角色技能与武器技能是不同安装类别。
4. 订单成功 Delivered 后才触发技能；资源需求越高可以选择越强的效果档案，但具体门槛和效果由内容数据配置。

## 决策

### 1. 技能定义与技能实例分离

- SkillDefinition 是共享内容定义，描述技能类型、基础效果和可选效果档位。
- SkillInstance 是独立的运行时个体，拥有稳定 SkillInstanceId、SkillDefinition 引用、技能类别、实例级 Level 和自己的订单方案组。
- 技能类别至少包含 Character 与 Weapon。类别由权威内容定义验证，不由 UI 自行推断。

### 2. 公共库存与安装槽位分离

- 每个准备座位拥有独立 SkillLibrary，保存该座位可用的 SkillInstance 实例。
- RoleInstance 拥有角色技能槽；每个 WeaponInstance 拥有武器技能槽。
- 槽位只保存 SkillInstanceId 引用。安装、卸载、替换不创建、不销毁 SkillInstance。
- 同一个 SkillInstance 在同一套整备中只能安装到一个槽位；卸载释放安装登记，使原实例可重新安装。
- 角色槽只接受 Character 技能；武器槽只接受 Weapon 技能。
- 槽位容量由 RoleDefinition / WeaponDefinition 的 SkillSlotCapacity 提供，并在 Authority 中再次校验。

### 3. 当前武器和备用武器是装备关系，不是新实例

- RoleInstance 持有稳定的当前武器与备用武器 WeaponInstance。
- WeaponInstance 持有自己的武器属性和武器技能槽。
- 切换当前/备用武器只切换角色装备关系，不重建武器或技能实例。
- 当前武器槽中的武器技能可进入当前战斗能力集合；备用武器技能保留但不可用。

### 4. 订单难度与技能效果档位分离

- OrderDefinition.Difficulty 描述订单模板本身的难度。
- SkillPowerTierDefinition.Difficulty 是技能效果档位的稳定键；它不是订单模板难度。
- SkillOrderPlanGrantDefinition 中的 Difficulty 对应订单模板难度。
- 准备编译和战斗执行根据订单完整 Jar 需求解析 SkillPowerTier。内容校验不再要求订单难度与技能效果档位数值相等。
- 当前门槛选择使用内容数据中的 MinimumTotalJars；订单需求中空 Jar 与已装液 Jar 的数量都计入总需求。2、5、7 等具体门槛只是内容示例，不是内核常量。
- 当订单实际需求不能达到某个技能效果档位门槛时，该方案不得解锁该档位。

### 5. 订单方案可以覆盖效果档案

每个 SkillInstance 的 SkillOrderPlan 可以携带可选 EffectProfile 覆盖。可配置字段包括：
- 效果类型：攻击/回复
- 目标侧：敌方/己方
- 目标模式：单体/群体/随机
- 效果倍率或显式数值
- 作用距离
- 最大目标数
- 是否允许以自身为目标

运行时按字段合并顺序为：
1. SkillOrderPlan 实例级覆盖
2. SkillPowerTierDefinition 的默认效果档案
3. SkillDefinition 的基础效果属性

显式 Value 优先于 EffectMultiplier。倍率计算由现有确定性整数解析规则完成；离散参数如距离和目标数量应使用显式配置，不应未经定义直接做浮点缩放。

### 6. 权威边界

- Host/UI 负责编辑和展示，不拥有合法性判定权。
- PreparationSession 负责验证库存实例、类别、容量、重复安装、订单方案和实例级参数，并以版本化准备命令保存。
- Authority 编译稳定实例身份、安装关系和库存快照。
- Kernel ActionPipeline 仍是候选、目标合法性、执行和效果应用的唯一战斗权威。
- ResourceWorld / CharacterDomain 仍拥有资源与订单生命周期；只有 Delivered 才进入技能效果解析。
- Owner/Public/Spectator 投影继续按现有权限边界输出，不向旁观者泄露私有库存和准备配置。

## 运行链

```text
Content Catalog
  SkillDefinition / RoleDefinition / WeaponDefinition / OrderDefinition
       |
       v
Seat SkillLibrary
  SkillInstance (stable ID, level, order plans)
       |
       +---- RoleInstance.CharacterSkillSlots -> SkillInstanceId
       |
       +---- WeaponInstance.WeaponSkillSlots -> SkillInstanceId
                                      |
                                      v
Preparation validation and compile
                                      |
                                      v
Authority / Kernel installed capability set
                                      |
ResourceWorld order delivery -> Delivered
                                      |
                                      v
Resolve order Jar demand -> SkillPowerTier
                                      |
                                      v
Merge tier EffectProfile + instance plan override
                                      |
                                      v
Kernel ActionPipeline applies effect
                                      |
                                      v
Facts / Events / Owner-Public-Spectator projections
```

## 验证要求

- 安装后库存仍包含同一个实例；槽位解析出的实例必须与库存对象身份一致。
- 重复安装、跨类别安装、超容量安装必须由 Authority 拒绝。
- 卸载后原实例仍在库存且可重新安装。
- 当前/备用武器切换不能改变 WeaponInstanceId 或 SkillInstanceId。
- 低 Jar 需求不得解锁更高档位；更高 Jar 需求应按内容阈值选择更强档位。
- 混合空 Jar / 满 Jar 的订单按完整订单需求计数，而不是只按某一种 Jar 状态计数。
- 订单方案的效果覆盖必须实际影响运行时 OrderSkillSpec 和最终投影/战斗结果，而不只是写入 UI DTO。
- 真实 Host 浏览器流程必须能编辑、保存并回读实例级别与效果档案。

## 尚未裁决

- SkillInstance.Level 对基础数值、方案解锁、槽位占用或成长系统的确切作用。
- 若未来需要资源稀缺度、Jar 形状权重或特定空/满组合门槛，应扩展为明确的资源需求策略，而不是继续堆叠总数量特判。
- 战斗开始后是否允许除当前/备用武器切换外的任何装配修改。
- 技能库存是否需要跨玩家共享或跨战斗持久化；当前决策是每个准备座位独立库存。

## 后果

- 准备 UI 可以真正操作独立技能实例库存和槽位引用，而不是只编辑模板 ID。
- 同一技能模板可以生成多个不同实例；每个实例可有不同级别、安装位置和订单方案效果覆盖。
- 运行时需要在编译和战斗执行两处进行资源门槛校验，防止客户端提交不一致数据。
- 旧 owner-scoped SkillInstance 和旧默认授权路径需要保留迁移兼容，直到旧测试/内容迁移完成。
