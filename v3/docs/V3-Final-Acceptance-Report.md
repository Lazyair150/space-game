# V3 最终验收报告（V3 Final Acceptance Report）

- 日期：2026-12-05
- 分支：`v3/event-model-contract`
- 审计基线：`9c40a67`（"docs: update V3 architecture design"）
- 收尾提交：`0f4abf3`（R-01..R-04）→ `ed22c65`（R-05）→ `a53f7ad`（R-06）→ 本报告所在提交（R-07）
- 远端：`origin/v3/event-model-contract` 已推送至 `8e97d7b`（PR #1 Draft → main）
- 工作区：提交后干净

## 1. 结论摘要

**V3 在本轮定义的范围内可以交付**：设计文档描述的运行时提交契约、三个执行入口（Lock/Gate/Deliver）的 Check/Apply 分离、队列独立版本与提交边界、提交参与者、观察者事实与有界诊断，均已有代码与测试证据。跨模块正常闭环与失败路径已通过集成测试与 Web 手动闭环验证，并已在 GitHub Actions 上通过（SC-12）。

结论：**可在 `v3/event-model-contract` 分支封版**。

## 2. 范围

### 2.1 纳入本轮

- 运行时提交边界：`World.RunTransition`（提交身份、事实、故障门、零副作用守卫、观察）、`IntentLedger`、`CommitEnvelope`、`CommitContext`、`CommitInfo`、`CommitFaultRecord`/`FaultSite`。
- `Zone`/`Workbench`/`WorkbenchOperationQueue` 的 Check/Apply 拆分与局部契约；队列独立版本（`_version`）与 `ChangedQueues` 提交边界。
- `Execution` 三入口：Lock（`AssignExecutionId`/`ExecutionStamp`/`LiquidReserve`）、Gate（Preflight→Apply、容量截断、液体判定顺序）、Deliver（数量/需求匹配、三事实同提交）。
- 提交参与者（`ICommitParticipant`）：注册时序、事实种类唯一、Validate 只读可拒绝、Apply 不失败、故障边界。
- 观察层：Identity/Facts 传递、异常隔离、有界诊断、观察者重入拒绝、快照 `QueueVersion` 语义。
- Web 手动闭环与静态资源；`run.bat` 等价流程。

### 2.2 明确推迟（Deferred）

| 项 | 原因 |
|---|---|
| 订单生命周期接入 Core（OrderInstance/Attempt/Outcome） | 跨域业务域，超出本轮运行时契约范围 |
| 真实业务域提交参与者 | 当前只有测试参与者，无生产参与者 |
| 故障恢复协议（`RequiresRecovery` 流程） | 设计稿明确不承诺崩溃恢复 |
| Event Sourcing / 全局事件日志回放 | 非目标，未实现也不计划 |
| 多线程、跨进程、崩溃原子性 | 非目标；L2 只保证单进程逻辑原子可观察 |
| 自动重规划/自动重试 | 与确定性/可复现目标冲突 |
| 跨域事务级原子 | 参与者为单应用者注册表，非分布式事务 |

## 3. 证据

### 3.1 构建

```
dotnet build JarSystem.V3.slnx -c Release
→ 0 warning / 0 error
```

### 3.2 测试

- 全量：**Total 230 / Failed 0 / Skipped 0**（185 旧用例 + 45 新增）。
- 新增文件：
  - `CommitContractTests.cs`（25 个 `[Fact]/[Theory]`，含身份/信封/事实/故障/队列/参与者相关契约）
  - `CommitParticipantTests.cs`（9）
  - `IntegrationScenarioTests.cs`（8，跨模块整链）
- 运行方式（Windows 临时目录 ACL 规避）：

```
TMP/TEMP/TMPDIR=D:/game/space-game/v3/.tmp-tests \
  ./tests/JarSystem.V3.Tests/bin/Release/net10.0/JarSystem.V3.Tests.exe
```

### 3.3 Web 手动闭环（`run.bat` 等价）

- `dotnet run --project src/JarSystem.V3.Web/JarSystem.V3.Web.csproj -c Release --no-build` → `http://127.0.0.1:5080`。
- `GET /` 200（8370 B）、`/app.js` 200（38381 B）、`/styles.css` 200（18673 B）、`/api/catalog` 5 场景。
- `reset`（5 单，feasible `[0,1,2,4]`）→ `select/0` `ok=true` → `select/3`（不可行）`ok=false` → `tick`×6 → `Delivered`（stage「完成」）。
- CI（R-08）：push `9c40a67..8e97d7b` 后 PR #1 synchronize 触发 run 47495784344，`build-and-test` job success（Checkout/Setup .NET 10/Restore/Build/Test 全 success）。零测试运行会以非成功退出码结束，Test 步骤 success 说明用例实际执行。
- 事件链：Locked → GateOpened(资源区→主台 0 只) → GateOpened(主台→从台 1 只+1 液) → OperationApplied(Reshape→长) → GateOpened(从台→订单区 2 只) → Delivered(2 只)；`executionId=1`、`schemaVersion=2`。
- preset：保存/载入/删除均 200。

### 3.4 文档

- `docs/V3-SCOPE-CLOSURE.md`：范围、完成定义、SC 任务表与七条纪律。
- `docs/V3-DESIGN-CODE-AUDIT.md`：A01–A31 差异表（26 Verified、1 Implemented-Unverified 已用测试关闭、4 Deferred、0 Mismatch、0 Blocked）。
- `docs/V3-REMAINING-TASKS.md`：R-01..R-08 任务卡与依赖图。
- `docs/architecture/c-phase-implementation-log.md`：实现范围、差异/简化、C1-01..27 对照、验收结论。
- `docs/architecture/design-note-0002-commit-object-model.md`：对象模型设计稿（与实现的差异见 §4）。

## 4. 设计与实现的允许差异

| 设计稿 | 实现 | 说明 |
|---|---|---|
| `IntentLedger` 七态 + 意图/展开/事实草案 | 已实现，但 Check/Apply 在三个入口内联展开（`ExpansionResult` 由入口构造） | 行为级一致；未引入独立的「意图来源/展开器注册表」 |
| `BusinessIntent` 两层（业务意图→PrimitiveOp） | 每个入口注册一个业务意图，展开结果直接产 `PrimitiveOp` | 与设计稿的「域提供展开器」接口等价，简化为入口内联 |
| `CommitContext` 含当前意图/前序事实 | 只含身份切片（IncarnationId/CommitId/Phase/ChangedZones/ChangedQueues） | 设计稿要求的参与者上下文在 Phase 1 未引入 |
| `FaultLedger` 五维字段 | `CommitFaultRecord` 含意图/Primitive/事实/参与者进度与 `RequiresRecovery` 标记 | 恢复流程未实现（Deferred） |
| `OrderZone` Shadow（Set + DemandKeyByJar） | 未实现 | 订单域未接入 Core（Deferred） |
| 「一次提交 = 一个逻辑动作」 | Gate partial 为「GateOpened 部分放行 + Abort」两次提交 | 冻结语义；`LogicalActionId` 关联 |

## 5. 风险与边界

1. **`internal` 是信任边界而非编译期授权**：`InternalsVisibleTo` 对测试程序集开放，测试通过反射断言防止意外公开，但 Core 内部任何代码都可以绕过 `World` 直接调用 `Zone`/`Queue` 写方法。风险等级：中；已记录为工程约束。
2. **契约式原子性**：不保存旧值、不回滚；异常路径依赖「修改阶段不抛业务异常」的契约，违反时进入 `CommitFaulted` 而不是回滚。
3. **单进程单线程假设**：`RunTransition` 不可重入，观察者同步执行；多线程并发写未支持。
4. **故障后世界**：进入故障后拒绝普通写命令，恢复协议未实现（Deferred）。
5. **快照时点**：`WorldResourceSnapshot.QueueVersion` 是捕获时点版本，不等于提交时点；判断提交改了哪个队列应看 `ChangedQueues`。
6. **队列与资源版本独立**：队列状态有独立版本/提交边界，不与 `World.Version` 合并；跨资源-队列的「同一提交」只由 `CommitInfo` 关联表达。

## 6. 阶段门结论

| 阶段 | 状态 |
|---|---|
| 阶段 0 冻结基线 | 完成（`9c40a67`，干净工作区，构建/测试通过） |
| 阶段 1 只读审计 | 完成（`V3-DESIGN-CODE-AUDIT.md`，A01–A31） |
| 阶段 2 修缺口 | 完成（R-01..R-04；0 Mismatch、0 Blocked） |
| 阶段 3 集成验收 | 完成（R-05 集成测试 + R-06 Web 闭环） |
| 阶段 4 工程验证 | 完成：构建、全量测试、Web 闭环、GitHub Actions run 47495784344（`8e97d7b`）success |
| 阶段 5 文档封版 | 完成（本报告） |

## 7. 后续（非本报告承诺）

- R-08（已完成）：推送 `v3/event-model-contract` 至 `8e97d7b`；GitHub Actions run 47495784344 的 `build-and-test` job success（Test 步骤 success）。GitHub 日志接口对匿名访问返回 403，故 CI 内测试数量的直接日志未导出；230 用例数由本地同命令验证。
- Deferred 项按 `V3-REMAINING-TASKS.md` 的「明确推迟」处理，不纳入封版承诺。

## 8. 可复现命令清单

```
# 构建
dotnet build JarSystem.V3.slnx -c Release

# 全量测试
TMP=D:/game/space-game/v3/.tmp-tests TEMP=D:/game/space-game/v3/.tmp-tests \
TMPDIR=D:/game/space-game/v3/.tmp-tests \
  ./tests/JarSystem.V3.Tests/bin/Release/net10.0/JarSystem.V3.Tests.exe

# Web 启动（等价 run.bat 的启动段）
dotnet run --project src/JarSystem.V3.Web/JarSystem.V3.Web.csproj -c Release --no-build
```


## 当前分支补充说明（2026-12-06）

本报告保留 2026-12-05 的阶段验收结论。此后 `v3/event-model-contract` 增加 M23.2：公开 `World.ObserveCommits`、资源命令提交快照、QueueExecute 的 ExecutionId 关联、Web 逐提交只读观察，以及 FPS 对资源转移/Delivered 产物的展示。当前分支最近一次 Core CI 与 FPS World V3 Integration 均通过。此补充不把只读观察 API解释为持久化日志、Event Sourcing 或世界时间回滚。