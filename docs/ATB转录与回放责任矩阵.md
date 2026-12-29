# ATB 转录与回放责任矩阵（TX-05）

项目存在多种记录系统，职责不同，不能互相替代，也不能把它们当成同一种“日志”。

| 系统 | 输入 | 是否持久化 | 是否含隐藏信息 | 能否重建完整状态 | 兼容旧版本 | 允许导入 | 允许对外公开 |
|---|---|---|---|---|---|---|---|
| Kernel `ReplayLog` | 内核初始配置与已执行内核命令 | 否（进程内，随会话） | 是（含隐藏初始配置与私有种子） | 是（内核确定性重建） | 由 `KernelCanonical` 摘要版本边界约束 | 否 | 否 |
| Authority `ProjectedReplay` | 内核回放 + `ViewerScope` 过滤 | 否（随会话导出） | 否（按观察席位过滤） | 否（只读观察投影） | 随 Contracts 投影版本演进 | 否 | 是（只读观战/导出） |
| `HostTranscript` | Host 已接受的 HTTP 命令与关键状态快照 | 否（进程内命令历史；档案持久化独立由 Store 负责） | 是（含席位私有操作） | 仅用于隔离候选会话重建与 digest 验证，非崩溃恢复审计日志 | 通过转录结构版本与摘要校验约束 | 是（摘要匹配后方可导入到候选） | 否 |
| `ResourceWorld ExecutionEvent` | 资源世界单次执行观察流 | 随执行记录 | 视后端而定 | 否（观察事件流） | 由后端版本约束 | 否 | 受观察者权限限制 |
| `ResourceWorld CommitEnvelope / Record` | 有界成功提交账目 | 是 | 按边界脱敏 | 是（有界提交重放） | 由提交格式版本约束 | 否 | 是（只读摘要） |
| `ResourceWorld CommitFaultRecord` | 提交故障诊断 | 是 | 含故障上下文 | 否 | 由记录版本约束 | 否 | 受权限限制 |

## 单一解释器职责

- 正向转录解释：`UseCases/LocalDuelTranscriptReplayer.cs`，统一处理概念选择、库存变更、准备命令与交接/意图。
- 逆向库存恢复：`HostCollectionTranscriptRewinder.cs`，只在候选导入前把候选库存逆序还原到转录起点；不创建会话、不接触实时库存。
- 只读回放导出：`LocalDuelService.ExportReadOnlyReplay` → `HostReadOnlyReplayExporter` → `AuthoritySession.ExportProjectedReplay(viewer)`，不接触 Kernel 内部 ReplayLog 或 HostTranscript 私有载荷。

## 覆盖校验（TX-06）

- 所有库存变更命令必须同时具备正向解释与逆向恢复规则；新增命令时两侧同步补齐。
- 角色、武器、防具、技能 Profile 均具备可还原字段。
- 内容版本变化后，旧转录必须通过摘要/版本检查拒绝或迁移；摘要不匹配时实时会话必须完全不受影响。
- 主测试入口：`TranscriptReplayerTests.cs` 与 `docs/ATB测试覆盖矩阵.md`。
