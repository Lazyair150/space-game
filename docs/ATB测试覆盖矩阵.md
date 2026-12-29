# ATB 测试覆盖矩阵（G8）

本矩阵定义每条核心规则的**唯一主测试入口**，以及跨层契约、浏览器与性能门禁。目的不是删减测试，而是避免同一规则在多个项目重复实现断言、并保证新增规则能找到明确归属。

## 1. 测试分层

| 层次 | 项目 / 脚本 | 职责 | 是否重复单元断言 |
|---|---|---|---|
| Domain 单元 | `AtbDuel.Characters.Tests` | 内容定义、校验、目标模式兼容、角色资源域、技能/装备个体 | 否 |
| Kernel 规则 | `AtbDuel.Kernel.Tests` | 目标选取、阻挡、拓扑、伤害/治疗、回合与事件、黄金回放 | 否 |
| Authority 事务 | `AtbDuel.Authority.Tests` | 权威状态、准备会话、投影、ResourceWorld 资源转移故障 | 否 |
| Host HTTP / 持久化 | `AtbDuel.Host.Tests` | 档案锁、写入故障注入、跨层回滚、转录正逆向、HTTP 与隐私投影 | 否 |
| 跨层集成 | `AtbDuel.Integration.Tests` | 内容→权威→内核→Host 贯通 | 否 |
| 契约与架构 | `AtbDuel.Contracts.Tests`、`AtbDuel.Architecture.Tests`、`AtbDuel.V3Compatibility.Tests` | 公开 API 快照、依赖方向不变量、V3 兼容边界 | 否 |
| ResourceWorld | `AtbDuel.ResourceWorld.Tests` | 求解、提交、故障与快照 | 否 |
| Browser E2E | `tests/browser/HostBrowserSmoke.mjs`、`HostPreparationBrowserSmoke.mjs` | 真实 Host DTO + headless Chromium 交互 | 否 |
| Browser 单元 | `tests/browser/*.test.mjs` | 共享展示格式化与前端纯函数 | 否 |
| Scale / Performance | `AtbDuel.Scale.Tests` | 性能预算（独立运行，避免与单元测试争抢 CPU） | 否 |

## 2. 核心规则主测试入口

| 规则 / 编号 | 主测试入口 | 覆盖要点 |
|---|---|---|
| TGT-01 Reach / Width 解耦 | `TargetingPatternTests.cs`、`ContentToolV2Tests.cs` | `Reach` 只裁决锚点；`Width` 由拓扑步进展开；`PatternOutOfBounds` 独立 |
| TGT-02 Free / Center 语义 | `TargetingPatternTests.cs` | `Free` 不展开中心格形式；`Center` 显式锚定 |
| TGT-03 Single 明确目标 | `TargetingPatternTests.cs`、`AuthorityActionCandidates.cs` 相关测试 | 中心格 Single 必须带 `TargetUnitId` |
| TGT-04 FirstUnit 射线边界 | `TargetingPatternTests.cs` | 友军/冻结阻挡、尸体不挡、同格锚点豁免、首个不受影响则停止 |
| TGT-05 新旧兼容入口 | `TargetPatternCompatibilityTests.cs`、`ContentPatternMigrationTests.cs` | 新内容只写新字段；旧内容一次性固化 `LegacyUnitSelection` |
| TGT-06 Distance 公理 | `EnvironmentBattlefieldTests.cs` | 非负、自身 0、对称、三角不等式、相邻距离为正 |
| TGT-07 一维拓扑限制 | `EnvironmentBattlefieldTests.cs` | 拒绝同向分叉；`Step/Ray/TraceLine` 严格走声明邻接 |
| DMG 伤害与治疗 | `DamageSettlementTests.cs`、`ActionPipelineTests.cs` | 属性系数 `D=B+A×C/10000`、通道顺序、结构化 `Outcomes`、`healingTarget` |
| INS 个体与装备 | `SkillEquipmentTests.cs`、`WeaponIndividualIsolationTests.cs`、`ContentDefinitionFingerprintTests.cs` | 同模板不同个体隔离、定义结构指纹、安装归属 |
| INS-05 技能等级规则统一 | `SkillEquipmentTests.cs`、`ContentModelTests.cs` | `SkillPowerTierRules` 两个入口结论一致 |
| TX-01 Store 所有权 | `CharacterCollectionArchiveLockTests.cs`、`HostPreparationHttpTests.cs` | 共享进程锁引用计数、所有权转移、释放一次 |
| TX-02/03 跨层事务与故障注入 | `HostWriteFaultInjectionTests.cs`、`CharacterCreationArchiveFailureTests.cs` | 任意写步骤失败不留分叉状态、临时文件清理、Revision/Transcript 回滚 |
| TX-04 CommandId 幂等性 | 规划中（P2 可靠性专项，尚未实现） | 持久化命令收据与重复提交返回原结果 |
| TX-05/06 回放与逆向恢复 | `TranscriptReplayerTests.cs`、`LocalDuelTranscriptReplayer` 相关测试 | 正向解释与逆向库存恢复全覆盖；摘要不匹配不污染实时会话 |
| TX-07 ResourceWorld 故障记录 | `ResourceTransferAuthorityTests.cs` | 部分提交 JAR 明细、版本、未转移数量、人工恢复标记 |
| WEB-01/02 前后端语义一致 | `HostBrowserSmoke.mjs`、`Format.test.mjs` | 真实 Host 目录投影验证 4 条迁移定义；UI 只读投影不重算规则 |
| AUD-01~12 专项边界 | 分散在对应层测试与 `Architecture.Tests` | 保持各层主入口；新增审查发现时补入对应主入口而非复制测试 |

## 3. 反射使用边界

反射仅用于以下两类**不变量**测试，不作为业务规则的常规验证手段：

1. 公开 API 快照：`PublicSurfaceTests.cs`、`ApiPublicSurfaceTests.cs`、`FutureResource*ContractTests.cs`。
2. 架构/反回归约束：`Architecture.Tests`、`JarIdentityOwnershipTests.cs`、`CommitContractTests.cs`、`AuthorityDeathFactTests.cs`、`TranscriptReplayerTests.cs`。

其他测试应通过公开命令、投影或事件断言实际行为。禁止为内部方法名反射添加新的脆弱断言；如确需测试内部协作，应优先暴露只读投影或把纯函数拆为可测协作者。

## 4. 主入口命令

```bash
cd atb-demo/next
dotnet build AtbDuel.Next.slnx -c Debug
for p in AtbDuel.Architecture.Tests AtbDuel.Authority.Tests AtbDuel.Characters.Tests \
         AtbDuel.Contracts.Tests AtbDuel.Host.Tests AtbDuel.Integration.Tests \
         AtbDuel.Kernel.Tests AtbDuel.ResourceWorld.Tests AtbDuel.V3Compatibility.Tests \
         AtbDuel.Scale.Tests; do dotnet "tests/$p/bin/Debug/net10.0/$p.dll"; done
node --test tests/browser/*.test.mjs
```
