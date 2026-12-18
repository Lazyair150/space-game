# ADR-0019：单一 Jar 身份所有权与查询边界

- 决策状态：**已批准**（2026-12-15 用户批准进入测试先行实施）
- 实现状态：**已完成**（B2，2026-12-15；Debug/Release 测试 639 全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0005](adr-0005-jar-stable-identity-in-core.md)、[ADR-0008](adr-0008-projection-contract.md)、[ADR-0015](adr-0015-api-version-governance.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)
- 替代登记：无（ADR-0005 已确立 Core 稳定 Jar 身份；本 ADR 退役 Runtime 的补偿实现，不改旧结论）
- 影响面：Core 内部索引与查询、Runtime 内部注册表；**不改 Contracts 公开类型或 `V3WorldSession` 公开签名**；版本仍为 `1.0.0-preview.23`
- 前置条件：本 ADR 获批；Phase 0 求证（见 `v3-risk-verification-2026-12-15.md` CP-02）

## 问题（带证据）

1. **身份所有权与查询权错位**：Core 的 `Jar.Id` 已是稳定身份（ADR-0005），但 Core 不提供按 `JarId` 的统一查询；Runtime 只能自建镜像：
   - `V3SessionIdentityRegistry.cs:10-14` 维护 `_jars` / `_jarIds` 双向字典（引用相等比较器）；
   - `V3WorldSession.cs:595-642` 的添加路径在 Core 提交前先写 Runtime 索引，异常回滚也由 Runtime 补偿；
   - 交付在 Core 内部移除 Jar，不经过 `RemoveJar`，于是 `V3WorldSession.cs:536-544` 靠 `record.Facts.Contains("ExecutionDelivered")` 触发 `ReconcileActiveJarIndexes()`，`V3WorldSession.cs:583-588` 扫描四区全部 Jar 做集合对账。
   - 该前提来自 `design-note-0005` 的旧结论（Jar 无 Core 稳定 ID），已被 ADR-0005 取代；Phase 0 P-04 实测 `RemoveJar` 后再用同一 Identity 添加可成功，说明正常路径无残留，但结构上任何新增 Jar 退出路径都必须记得同步 Runtime 镜像，否则会触发 `Runtime Jar 身份索引残留`。
2. **执行查找线性扫描**：`V3SessionIdentityRegistry.cs:102-107` 的 `FindExecutionHandle(int? executionId)` 对 `_executions.Values` 线性 `FirstOrDefault`；`V3SnapshotProjector.cs:55,224` 对每只 Jar 调一次，投影复杂度退化为 Jar 数 × 执行数。

## 决策

### D1 Core 自己拥有 Jar 身份查询

- `World` 提供内部查询 `TryGetJar(JarId, out Jar)`（或等价 `WorldJarIndex`），按 Jar 所在存储者（`Zone` 或 `Workbench`）的 `JarId → Jar` 字典做 O(1) 查询，四区总查找为常数次字典命中。
- 索引只由持有 `Jars` 列表的同一类型在添加/移除的同一方法内更新（`Zone` 与 `Workbench` 各自的 Add/Remove 核心路径），不引入第二个生命周期入口，也不依赖提交后扫描。
- 启动装配、`AddJar`、`RemoveJar`、跨区转移、工作台操作、交付移除、Abort/Failed/Faulted 清理都必须走各自现有的添加/移除核心方法；实现时逐一审计改造点。

### D2 Runtime 去镜像

- 删除 `V3SessionIdentityRegistry` 的 `_jars` / `_jarIds`（以及 `RegisterJar` / `UnregisterJar` / `ReconcileActiveJars` / `ReconcileActiveJarIndexes`）。
- `V3WorldSession` 所有按 `V3JarId` 的查询改为 `V3JarId(Guid)` → Core `JarId(Guid)` → Core 查询；`V3JarId` 继续由 Core `Jar.Id` 派生，暴露面不变。
- `OnCommitted` 不再解析 `Facts` 字符串维护索引；`OnCommitted` 只做投影记录。
- 添加 Jar 时仍可保留“提交前构造对象、失败不改世界”的语义，但不再需要预写/回滚 Runtime 身份表；重复 `JarId` 的拒绝由 Core 的添加检查统一给出。

### D3 执行查找 O(1)

- Runtime 已持有 `Execution ↔ V3ExecutionHandle` 注册表；新增 `Dictionary<int, V3ExecutionHandle>`（`ExecutionId → handle`）随注册/注销维护，`FindExecutionHandle(int?)` 改为 O(1) 命中。
- 执行句柄到执行对象的映射仍归 Runtime（它是公开句柄的翻译层）；Core 拥有执行编号的分配（`World.PeekNextExecutionId/CommitExecutionId`），不新增公开 API。

### D4 退出事实结构化（内部）

- Core 的内部 `ICommitFact` 已有类型化事实（如 `ExecutionDeliveredFact`）；如新增或使用 Jar 退出相关事实用于测试/诊断，保持为 Core 内部事实，不改变 `WorldCommitRecord.Facts` 仍是 `string` Kind 列表的公开观察契约。
- 本 ADR 的成功判据不依赖新增公开字段；Runtime 不再需要按事实 Kind 做身份维护。

## 非目标

- 不改 `V3CommitRecord` / `V3WorldSession` 公开面，不升 API 版本（若实现中发现必须新增公开成员，停止并另开 ADR 走 ADR-0015）。
- 不解决提交快照内存（R1，另属 ADR-0018）、不拆 World/Execution 巨类（R6）、不改工作台/通道语义。
- 不删除已作历史依据的 ADR-0005/design-note-0005。

## 验收标准（测试先行）

1. **Core 索引一致性**（新增内部测试）：在启动装配、Resource 添加、Resource 移除、跨区转移、工作台操作、交付移除、Abort、Failed/Faulted 清理后，`World` 索引与四区实际 Jar 集合逐一相等，无残留、无重复；重复 `JarId` 添加被拒绝后索引不变。
2. **Runtime 无镜像**（结构测试或代码断言）：Runtime 不再存在按 `V3JarId` 的 Jar 字典或 `ReconcileActiveJars` 路径；`OnCommitted` 不读取 `ExecutionDelivered` 字符串。
3. **行为等价**：交付后同 Identity 的处理、移除后同 Identity 重建、重复身份拒绝、`GetCommits` 快照与事件顺序与当前测试一致；`ReplayDeterminismTests`、`ApiPublicSurfaceTests`、公开面不变。
4. **查找复杂度**：`FindExecutionHandle` 不再遍历集合（结构检查/查询次数验证）；可保留无阈值的基准观测记录。
5. **全量回归**：Debug/Release 构建 0 警告 0 错误；测试程序集 Debug/Release 全部通过（当前基线 636 用例）。

## 实施批次与回退

- 批次 B2，可独立合并与回退；建议顺序：Core 索引 + 不变量测试 → Runtime 去镜像 → 执行 O(1) 注册表 → 文档同步。
- 测试先行：先写 Core 索引一致性失败测试与 Runtime 去镜像结构断言，再改实现。
- 回退：整批 revert；不保留双实现（不保留旧 Runtime 镜像作为生产兜底，也不留下“运行期开关”）。
- 任一步导致公开面快照变化或行为测试不等价即停止，登记到台账并回到评审。

## 实施结果（2026-12-15，B2）

- 测试先行：新增 `JarIdentityOwnershipTests` 先构建失败（`World.TryGetJar` 不存在），实现后 3 项通过；旧测试中对 Runtime `_jars` / `_jarIds` 的断言已替换为 Core 索引查询与非镜像结构断言，未删弱测试。
- Core：`World.TryGetJar` + `Zone` / `Workbench` 本地 `JarId → Jar` 索引，全部添加/移除/交付/转移路径在同一方法更新。
- Runtime：`V3SessionIdentityRegistry` 删除 Jar 镜像与 `RegisterJar/UnregisterJar/TryGetJar/ReconcileActiveJars`；保留 Workbench/Execution 句柄翻译并新增 `ExecutionId → V3ExecutionHandle` 字典；`OnCommitted` 不再按 `ExecutionDelivered` 字符串对账。
- 验证：Debug 639 用例全通过（11.0s），Release 639 用例全通过（11.6s），构建 0 警告 0 错误；公开面未变化（`1.0.0-preview.23`）。
