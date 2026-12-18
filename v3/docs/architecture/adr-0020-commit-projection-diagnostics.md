# ADR-0020：提交观察投影失败的宿主可见性

- 决策状态：**已批准**（2026-12-15 用户指示继续推进 B4；采用不新增公开成员的方案 A）
- 实现状态：**已完成**（B4，2026-12-15；Debug/Release 641 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0008](adr-0008-projection-contract.md)、[ADR-0010](adr-0010-observation-stream-contract.md)、[ADR-0015](adr-0015-api-version-governance.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)
- 替代登记：无（修复实现缺陷，不改公开契约）
- 影响面：`JarSystem.V3.Runtime.V3WorldSession.OnCommitted`；**不新增公开类型或成员**，不升 API 版本（仍为 `1.0.0-preview.23`）
- 前置条件：无（Phase 0 CP-03 已确认静态风险，本 ADR 补齐故障注入证据）

## 问题（带故障注入证据）

- `V3WorldSession.OnCommitted` 在 Runtime 侧把 Core 的 `WorldResourceSnapshot` 投影为 `V3ZoneSnapshot` / `V3WorkbenchSnapshot` 时没有异常边界。
- 投影一旦抛异常，异常穿过 Runtime 回调，被 Core `WorldCommitObserverRegistry.NotifyCommitted` 捕获并写入内部 `World.CommitObserverErrors`（`World.cs` internal 属性，Runtime 未读取）；该提交不会进入 Runtime 的 `_commits` 缓冲。
- 结果：世界已经提交（版本前进），但宿主 `GetCommits` 永远看不到这条提交，`ObserverErrors` 也为空，属于静默丢失。
- 故障注入（`CommitProjectionDiagnosticsTests`）：在 Core 世界资源区注入形状 ID 999 的 Jar（Core 接受，但 Runtime 形状目录未注册），投影 `V3ContractMapper.ToApi` 抛「未注册的形状 ID」。修复前测试断言 `GetCommits` 应有一条记录而失败（集合为空）。

## 决策（方案 A：复用既有公开语义，不扩公开面）

1. 在 `OnCommitted` 的区/工作台快照投影外捕获异常：
   - 不改变提交结果，不向 Core 回滚；
   - 仍创建并写入 `V3CommitRecord`（保留 `CommitId`、转移、事实、移动登记等可用字段）；
   - `Zones` / `Workbenches` 置 `null`，`SnapshotCaptureFailed = true` 标明该条记录无快照；
   - 错误文本经 `AddObserverError` 写入既有 `ObserverErrors`（有界 32 条），格式包含提交编号、异常类型与消息。
2. 若 Core 侧已标记 `SnapshotCaptureFailed`（快照捕获失败），同样追加一条诊断文本；记录照常进入缓冲。
3. 后续提交继续正常记录（故障点存在时每条受影响提交都以降级记录出现，不再静默消失）。
4. 不新增公开成员、不改变 `V3CommitRecord` / `ObserverErrors` 字段形状，因此无需走 ADR-0015 Minor 版本。

### 未采用：结构化诊断 DTO（方案 B）

新增 `V3CommitDiagnostics` 或独立提交诊断成员可提供计数/结构化错误，但需要新增公开类型或成员并按 ADR-0015 升 Minor 版本；在 200 Jar 包线与单宿主场景下，既有 `SnapshotCaptureFailed` + `ObserverErrors` 已足以让宿主发现并定位问题。若未来宿主需要程序化分级诊断，再单独提案。

## 非目标

- 不改变提交成功/失败的语义，不把投影异常变成世界故障，不改变 `CommitId` 分配或事件顺序。
- 不吞掉非投影路径的异常；不改 Core 的观察者隔离机制。
- 不暴露 Core 内部 `CommitObserverErrors` 的结构化明细（其他内部观察者的失败不在本次范围）。

## 验收标准（测试先行）

1. `CommitProjectionDiagnosticsTests.CommitProjectionFailureKeepsCommitRecordAndReportsObserverError`：修复前失败、修复后通过；断言提交记录存在、`SnapshotCaptureFailed=true`、`Zones/Workbenches=null`、`LastCommitId` 对齐、`ObserverErrors` 含「投影失败」与形状 ID；第二次提交仍被记录。
2. 全量测试通过（Debug/Release）；构建 0 警告 0 错误。
3. `ApiPublicSurfaceTests` 不变；API 版本仍 `1.0.0-preview.23`。

## 实施结果（2026-12-15，B4）

- 测试先行：新增 `CommitProjectionDiagnosticsTests`，修复前 1 项失败（`GetCommits` 为空）。
- 实现：`V3WorldSession.OnCommitted` 投影异常降级保留记录并写入 `ObserverErrors`；新增私有 `AddObserverError` 统一 32 条上限，`NotifyStateChanged` 复用。
- 验证：Debug 641 用例全通过（15.7 s），Release 641 用例全通过（11.0 s），构建 0 警告 0 错误；公开面无变化。
