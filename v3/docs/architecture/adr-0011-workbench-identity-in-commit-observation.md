# ADR-0011：提交观察快照中的 Workbench 身份

- 状态：已实施；本 ADR 作为兼容契约依据保留
- 日期：2026-12-06

> **两轴注记（2026-12-15，按 [ADR-0017](adr-0017-decision-and-implementation-status.md)）**：决策状态：**已批准**（沿用原标签「已实施」）；实现状态：**已完成**（作为兼容契约依据保留）。本注记只作口径索引，不改原状态与历史结论。
- 关联：[ADR-0012](adr-0012-fixed-four-zone-model.md)

## 背景

P0/P1 之后，Workbench 已经拥有稳定身份（`WorkbenchId`），World 注册表、资源地址（`ResourceRef`）、计划边界身份校验和 Monitor 路线读出都已身份化。但统一提交机制的观察面仍以 Zone 为主：

- `ZoneCommitInfo` 通过 `ZoneIndex` 与 `ZoneName` 描述变化；
- `QueueVersionInfo` 使用 Main/Secondary 等槽位名；
- `WorkbenchResourceSnapshot` 不携带 `WorkbenchId`；
- 资源快照仍是固定四区的快照。

## 决策

1. **WorkbenchId 必须进入提交观察契约**：`WorkbenchResourceSnapshot` 增加 `WorkbenchId` 字段；`QueueVersionInfo` 与 `ZoneCommitInfo` 在事件载荷中补充能定位工作台的身份信息（槽位名保留，新增 `WorkbenchId` 可空字段）。
2. **观察契约向后兼容**：`ZoneIndex`/槽位名不删除。固定四位置是当前世界拓扑的一部分（见 [ADR-0012](adr-0012-fixed-four-zone-model.md)），宿主仍可用槽位定位；`WorkbenchId` 是附加身份，不是替换。
3. **已落地**：`ZoneCommitInfo` 携带 `WorkbenchId` / `SlotGeneration`；`QueueVersionInfo` 与 `WorkbenchResourceSnapshot` 携带 `WorkbenchId`。
4. **不做**：不把提交观察改成任意 Zone 网络的动态地址；不为观察单独建立第二套身份系统。

## 理由

- 观察者靠槽位名推断工作台身份，卸载/重装后容易产生歧义；身份化观察可以消除这层推断。
- 提交观察是唯一能完整看到世界变化过程的出口，身份必须与 World 注册表一致，否则会出现"Monitor 有身份、观察无身份"的两套标准。
- 与 P2 模型节点化合并实施，可以一次定义"节点化的观察视图"，降低返工。

## 后果

- 正面：观察契约与身份模型统一；卸载/重装期间的可观察性无歧义。
- 负面：固定四区快照仍保留 `ZoneIndex` / 槽位投影。若将来节点化，只改变投影视图，不删除兼容字段。
- 兼容承诺：`WorkbenchId` 字段新增为可空/可选；旧宿主代码不需要修改。

## 验收

- 观察快照含 `WorkbenchId` 的投影测试；卸载期间观察事件的身份字段语义测试。
