# ATB 当前架构总览与查漏补缺

> 当前基线：分支 `atb/code-review-hardening`，当前工作区编码状态（2026-12-30）。
> 本文只描述已落地、已验证的代码事实；历史审查过程与阶段记录见 `docs/archive/`。

## 1. 主开发入口与目录边界

- **唯一当前 ATB 开发入口**：`atb-demo/next`（`AtbDuel.Next.slnx`）。
- **当前游戏启动**：`atb-demo/play.bat`（端口 5188，双人热座）。
- **默认质量门禁**：`atb-demo/verify.bat --no-pause`，仅验证 Next。
- **冻结历史原型**：`archive/atb-prototype-m0-m5`，只读归档；启动 `run.bat`（端口 5180），独立验证 `verify-legacy.bat --no-pause`。不参与当前 CI 与默认门禁。
- **V3 工作线**：`v3/`，独立项目。

## 2. 程序集依赖与职责

```text
Browser (ES Modules, js/core + js/features)
        | HTTP
       Host  ----> V3Integration ----> ResourceWorld.Runtime
      /   |   \                           |
 Contracts Authority Characters      ResourceWorld.Core/Contracts
             /   |   \
        Kernel  Characters  Transport
```

- **Kernel**：确定性战斗内核。状态所有权归 `KernelMatch`；目标选取统一由 `TargetingPattern` + `TargetingResolver` 执行；`BattlefieldLayout` 只走显式邻接并校验自定义距离公理。
- **Characters**：内容定义与角色/装备/技能个体、角色资源域。新内容目标模式收敛到 `TargetPatternDefinition`；技能等级表唯一校验入口是 `SkillPowerTierRules`；定义结构等价由 `ContentDefinitionFingerprint` 统一判定。
- **Authority**：准备会话与权威战斗状态。`PreparationSession` 保持单一写入口，按文件拆分为主文件、`.Inventory.cs`、`.Views.cs`、`.Checkpoints.cs`、`.Lookup.cs`；目标模式编译单点 `AuthoritySkillCatalog.ToPattern(TargetPatternDefinition)`。
- **Host**：HTTP、会话协调、角色集合档案、事务与回放。`app.js` 是组合根，业务在 `js/features/*`；`js/core/combat-semantics.js` 是唯一的展示语义来源。
- **Contracts / Architecture.Tests**：公开投影快照与依赖不变量的守门人。

## 3. 关键底层语义（已裁定并实现）

| 语义 | 实现要点 |
|---|---|
| `die` 占位但不挡刀 | `die` 保留占位，回合末 `DefeatCleanup` 统一清理；尸体不参与 `FirstUnit` 射线阻挡 |
| `CanAct` | `Exists && !Dead && !Frozen && !Lost`，与 `StateFactReadout` 对齐 |
| `Reach` vs `Width` | `Reach` 只裁决中心锚点放置；`Width` 沿拓扑邻接展开覆盖格，不被 `Reach` 截断；越界返回独立 `PatternOutOfBounds` |
| `Anchor` | `PatternAnchorMode.Free/Center` 显式声明，`IsCenterAnchored` 不再由属性组合推断 |
| `Blocker` | `PatternBlockerRule.FirstUnit` 首个活着的占位单位截断射线，友军与冻结亦阻挡，尸体不挡，同格锚点豁免；与 `Affected` 正交 |
| 内容兼容 | 新内容只写 `affected/blocker/centerAnchored/patternWidth/requiresOccupant`；旧 `targetSide`/`canSelectTargetsBehindUnits` 仅在加载与兼容投影读取；编译期一次性固化 `LegacyUnitSelection` |
| 伤害 | `D = B + A×C/10000`；结构化 `Outcomes` 是正式协议，`Detail` 仅摘要；`healingTarget` 显式表达治疗对象 |

## 4. 当前验证状态

| 项目 | 结果 |
|---|---|
| Debug / Release 全解决方案构建 | 0 警告 0 错误 |
| 10 个 .NET 测试项目 | 1255 项通过，0 失败 |
| ContentTool validate | OK（contentVersion 2.12.0 / version 2.13.0） |
| Node 脚本语法与单元测试 | 42/42 通过 |
| Host 浏览器 E2E（含真实 Host 目录目标模式断言） | 通过 |
| Preparation 浏览器 E2E | 通过 |
| 归档旧原型独立构建与测试 | 0 警告 0 错误，78/78 通过 |

CI 工作流 `.github/workflows/atb-next-ci.yml` 已覆盖 Debug/Release、内容校验、Node 语法、两组浏览器 E2E、架构/集成/单元/Scale 门禁与 Windows Launcher Smoke；xUnit v3 测试项目直接执行 DLL，避免 `dotnet test` 发现 0 用例的假绿。

## 5. 仍待推进的事项

详见 `docs/ATB项目问题总台账.md`。概括：CommandId 持久化收据（TX-04，P2 可靠性专项）、完整大文件继续拆分与前端 Feature 细分、AUD-01~12 持续专项审查与长期维护。
