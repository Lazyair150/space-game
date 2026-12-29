# ATB 执行记录（2026-12-29 ~ 2026-12-30）

## 范围

依据 `docs/archive/ATB项目修复与清理总清单-基线.md` 七阶段执行，分支 `atb/code-review-hardening`。原则：从根因和底层语义出发，规则单一入口、状态可靠提交、历史代码有明确退出机制，不做“删文件竞赛”。

## 阶段一：战斗规则正确性（TGT-01~07）

- `TargetingPattern`：`Reach` 只裁决中心锚点；`Width` 沿拓扑邻接展开；新增 `PatternOutOfBounds = 29` 与 `PatternOutOfReach = 28` 分离；`Free` 不展开中心形式，`Center + Single` 必须显式目标单位；`FirstUnit` 射线契约明确友军/冻结阻挡、尸体不挡、同格锚点豁免。
- `BattlefieldLayout`：`Step/Ray/TraceLine` 严格走声明邻接，拒绝同向分叉；自定义 `Distance` 校验非负、自身 0、对称、相邻为正、三角不等式。
- 内容包 `2.13.0` 迁移 4 条真实语义：`w17 铁胎弓`、`sk_sig_c08 落日`、`sk_sig_c03 裂地`、`sk_role_hidden 金针渡厄`。
- 回归：`TargetingPatternTests.cs`、`EnvironmentBattlefieldTests.cs`、`ContentToolV2Tests.cs`。

## 阶段二：Host 事务与持久化（TX-01~07、DMG、INS）

- `CharacterCollectionArchiveLock`：修复引用计数 >0 时提前 `_disposed` 导致误判“另一进程持锁”的根因；`PlayerCharacterCollectionStore.Dispose` 用原子交换幂等释放。
- `LocalDuelService`：新增 `_ownsCharacterCollection`，Reset 候选共享 Store 不拥有，Adopt 成功后转移所有权。
- `UpdateCharacterProfile`：Authority 先、库存档案后，任一步失败回滚另一侧。
- 新增 `HostWriteFaultInjectionTests.cs` 覆盖临时文件创建、原子替换、多次库存写入与候选接管失败。
- `ResourceTransferFaultedDomainEvent` 与投影结构化字段：`TransferredJarIds`、`UntransferredJarCount`、`RequiresManualRecovery` 等，附专项断言。
- `ContentDefinitionFingerprint`、`SkillPowerTierRules`、`WeaponIndividualIsolationTests`。

## 阶段三：Windows 与 CI 收口（CI-01~03）

- PowerShell 模块 URI 拼接改为 `'{0}{1}?v={2}' -f ...`。
- Actions 升级 `checkout@v5`、`setup-dotnet@v5`、`setup-node@v6`。
- xUnit v3 可执行项目改为直接执行测试 DLL，避免 VSTest 桥接 0 用例假绿；门禁拆分为架构、集成、单元/Host/ResourceWorld 与 Scale。
- 本地 Windows Launcher Smoke 通过（两次 `play.bat` 启动、旧 Host 退出、资源哈希匹配）。

## 阶段四：兼容代码与重复逻辑清理（G2/G3/G4/INS-04/05）

- 新增 `TargetPatternDefinition`（`FromWeapon`/`FromSkillTier`），`AuthoritySkillCatalog.ToPattern` 成为唯一编译入口；新增内容枚举 `PatternBlockerRule`。
- `ContentPackV2` 读写支持新字段 `blocker` 与“仅 `affected`”的新式技能等级；旧 `targetSide`/`canSelectTargetsBehindUnits` 仅兼容读取；`SkillPowerTierRules` 统一两处技能等级校验；`ContentDefinitionFingerprint` 统一定义等价。
- 删除 `PreparationSession.GetSkillInventory(seat, characterInstanceId)` 等无意义兼容参数与单层转发包装；统一 `ContentValidation` / `SkillPowerTierRules` 规则。
- 新增 `TargetPatternCompatibilityTests.cs` 与 `Content_and_runtime_tier_validation_share_one_rule_set`。
- 更新 G9 过时注释：`ContentDefinitions.cs` 阻挡语义、`ActionContext.cs` 重复 XML 摘要。

## 阶段五：旧 ATB 原型隔离（G1）

- 使用 `git mv` 将旧原型整体归档至 `archive/atb-prototype-m0-m5`（保留历史追踪）。
- 归档内提供 `verify-legacy.bat`；`atb-demo/verify.bat` 收敛为仅验证 ATB Next。
- 新增根 `README.md` 与归档 `README.md`，明确 `play.bat` 是当前唯一启动方式，`run.bat` 是旧原型入口。
- 归档旧原型独立构建与测试通过（78/78）。

## 阶段六：模块边界与测试治理（G5/G6/G8）

- C# 按职责拆分：`ContentPackV2.cs` → `ContentPackV2.Writer.cs` / `ContentPackV2.Reader.cs`；`ContentValidation.cs` → `ContentValidation.Components.cs` / `ContentValidation.Pack.cs`；`PreparationSession.cs` → `.Inventory.cs` / `.Lookup.cs`；`CharacterDomain.cs` → `.Setup.cs`。状态所有权保持不变。
- 前端语义收敛：`combat-semantics.js` 新增 `describePatternSummary`，`battle.js` 与 `preparation-editor.js` 不再各自拼装目标模式文案。
- 新增 `docs/ATB测试覆盖矩阵.md`；`HostBrowserSmoke.mjs` 增加真实 Host 目录目标模式 E2E 断言。

## 阶段七：文档与工程收尾（G7/G9/AUD）

- 历史报告、差距分析、旧执行记录与迁移方案移入 `docs/archive/`；临时 `.checklist.tmp.md` 转为 `docs/archive/ATB项目修复与清理总清单-基线.md` 并注明历史状态。
- 更新 `docs/ATB当前架构总览与查漏补缺.md`，新增 `docs/ATB项目问题总台账.md`、`docs/ATB转录与回放责任矩阵.md`、`docs/ATB架构不变量清单.md`、`docs/ATB测试覆盖矩阵.md`。

## 最终验证

| 验证项 | 结果 |
|---|---|
| Debug 全解决方案构建 | 0 警告 0 错误 |
| Release 全解决方案构建 | 0 警告 0 错误 |
| 10 个 .NET 测试项目 | 1255 通过，0 失败 |
| ContentTool validate | OK（contentVersion 2.12.0 / version 2.13.0） |
| Node 脚本语法 + 单元测试 | 42/42 通过 |
| Host 战斗浏览器 E2E | 通过（含目录目标模式断言） |
| Preparation 浏览器 E2E | 通过 |
| 归档旧原型构建 + 测试 | 0 警告 0 错误，78/78 通过 |

未实现项：TX-04（CommandId 持久化收据，P2 可靠性专项），已在 `ATB项目问题总台账.md` 列明。
