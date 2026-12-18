# ADR-0018：提交观察快照的结构共享（B3，R1 优化）

- 决策状态：**已批准**（2026-12-15 用户指示推进 B3；在 200 Jar 包线已确认的前提下仍作为可选优化执行）
- 实现状态：**已完成**（B3，2026-12-15；Debug/Release 654 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0008](adr-0008-projection-contract.md)、[ADR-0010](adr-0010-observation-stream-contract.md)、[ADR-0015](adr-0015-api-version-governance.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)
- 替代登记：无（不改变公开 DTO 字段或可观察语义；仅改快照内部存储/投影方式）
- 影响面：`JarSystem.V3.Core.Domain`（新增 `WorldResourceSnapshotCache`，`WorldResourceSnapshotProjector.CaptureZone` 拆分）；`JarSystem.V3.Runtime`（新增 `V3CommitSnapshotCache`，`V3SnapshotProjector.CaptureCommitZone/CommitJar`，`V3WorldSession.OnCommitted`）；**公开契约与 API 版本不变**（仍为 `1.0.0-preview.23`）

## 问题与复评

- 原状：Core 每次成功提交捕获完整 `WorldResourceSnapshot`，Runtime 在 `OnCommitted` 中把所有区投影为新 DTO，并在 `_commits` 保留最近 256 条完整快照对象图。200 Jar 包线实测旧实现每条约 54 KB，256 条约 13.7 MB/会话；规模更大时线性放大（P-01）。
- Gate 0 曾以包线内可接受为由降级；用户后续要求继续推进 B3。本次选择**不改变可观察语义的结构共享**，而非删减快照字段或提前淘汰历史。

## 决策

1. **Core 快照按区分片共享**：`WorldResourceSnapshotCache` 按 `(ZoneIndex, ZoneVersion, Generation, WorkbenchId, QueueVersion)` 缓存上一次的不可变 `ZoneResourceSnapshot`；未变化区直接复用引用，变化区重新捕获。队列版本纳入键，避免纯队列提交读到旧队列。
2. **Runtime 提交投影按层共享**：
   - `V3CommitSnapshotCache` 复用未变化的 `V3ZoneSnapshot`（键：区版本、工作台身份、装配代次）；
   - 工作台快照按队列版本/队列数/待消费结果/液体与 jar 计数等投影输入复用；
   - `V3JarSnapshot` 按 `(JarId, Shape, Liquid, ExecutionId)` 在区内复用，缓存按当前区内容裁剪，仅保留当前 jar 集合，不无限增长。
3. **语义保持**：`V3CommitRecord.Zones` / `Workbenches` 仍为点-时不可变 DTO；旧记录引用的共享实例不会被后续提交修改（DTO 全为不可变 record + 只读集合）；`GetCommits` 仍返回最近 256 条完整记录，`SnapshotCaptureFailed` 与 `ObserverErrors` 语义不变（ADR-0020）。
4. **未做的两项及原因**：
   - **延迟投影**：当前 B4 依赖提交回调时即捕获投影异常并写入 `ObserverErrors`/降级记录；把投影推迟到 `GetCommits` 会改变故障报告时点。保留 eager 投影，改以结构共享降内存。
   - **字节预算淘汰**：在 256 条之外提前淘汰或让 `Zones` 变为可选/缺失，会改变 `GetCommits` 可观察契约，需走 ADR-0015 Minor 决策；本 ADR 不越权改变契约。

## 验收标准（测试先行）

1. 新增 `CommitSnapshotSharingTests`（4 项），实现前先红灯：
   - 未变化区与未变化工作台在相邻提交中复用同一 DTO 实例；变化区产生新实例；
   - 后续提交不改变旧记录的点-时视图，且同区未变化 jar 的 `V3JarSnapshot` 复用；
   - 队列变化（入队/执行/取走结果）生成新的工作台快照，不出现旧队列；
   - Core 层 `CaptureResourceSnapshot` 复用未变化区，并按队列版本使含工作台区失效。
2. 全量测试 Debug/Release 通过；构建 0 警告 0 错误；golden trace 逐字节一致（`GoldenTraceTests`）。
3. 公开面与 API 版本不变。

## 实施结果（2026-12-15）

- 测试先行：`CommitSnapshotSharingTests` 4 项先失败（对象不共享/核心缓存未复用），实现后通过；全量测试 654 项 Debug/Release 全绿。
- Core：`WorldResourceSnapshotProjector.CaptureZone` 抽出单区捕获；`WorldResourceSnapshotCache` 按版本/工作台队列键复用区分片。
- Runtime：`V3CommitSnapshotCache` 复用区/工作台/jar 级 DTO；`V3SnapshotProjector` 提供 `CaptureCommitJar` 与 `SlotGeneration`。
- 内存复测（临时探针，不入库）：200 Jar 起始 + 256 次 AddJar，`GetCommits` 保留 256 条约 **1.1 MB**（约 3.8 KB/条，含不断增长的 jar 数组引用）；旧实现同量级未共享投影约 54 KB/条，优化显著。未变化区比例越高收益越大；单区全量重投影时收益主要来自 jar 级共享。
- 未做延迟投影与字节预算淘汰（原因见决策 4）。
