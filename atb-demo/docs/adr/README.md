# ADR 索引

状态说明：**已接受**可作为当前决策依据；**待评审**不得视为已批准；**已替代**保留历史决策链，但当前实现以替代 ADR 为准。

新 ADR 使用 `template.md`，编号四位递增且不复用。每次状态变化应同步更新本表和 `../09-决策台账.md`。

| ADR | 决策 | 状态 |
|---|---|---|
| [ADR-0001](ADR-0001-unified-world-tick-and-dual-clocks.md) | 统一全局世界 tick 与双时钟 | 已接受 |
| [ADR-0002](ADR-0002-roles-domains-modules-assembly-ownership.md) | 角色核心、角色域、模块实例与装配关系的所有权 | 已接受 |
| [ADR-0003](ADR-0003-assembly-change-is-config-not-action.md) | 装配关系变化是配置变更事实，不是行动 | 已接受 |
| [ADR-0004](ADR-0004-fact-taxonomy-and-anti-hardcoding.md) | 事实四分类与反硬编码红线 | 已接受 |
| [ADR-0005](ADR-0005-contract-versioning-and-prototype-freeze.md) | 契约版本治理与原型冻结 | 已接受 |
| [ADR-0006](ADR-0006-engineering-boundaries-and-dependency-direction.md) | 重建工程边界与依赖方向 | 已接受 |
| [ADR-0007](ADR-0007-v3-world-ownership-and-order-execution.md) | v3 世界归属与订单执行语义 | 已接受 |
| [ADR-0008](ADR-0008-unified-action-simulation.md) | 动作推演单一来源 | 已接受 |
| [ADR-0009](ADR-0009-interactive-simulation-kernel-base.md) | 交互推演内核底座 | 已接受 |
| [ADR-0010](ADR-0010-fact-carried-semantics.md) | 事实自带语义底座 | 已接受 |
| [ADR-0011](ADR-0011-authority-private-reversible-action-draft.md) | 行动内可回退草稿的权威私有边界 | 已接受 |
| [ADR-0012](ADR-0012-f2-confirmed-root-rebuild-probe-selection.md) | F1 范围内采用确认根重建 | 已接受 |
| [ADR-0013](ADR-0013-f3-wire-action-draft-surface.md) | 行动草稿的进程内线协议公开面 | 已接受 |
| [ADR-0014](ADR-0014-host-local-action-draft-candidate.md) | Host 本地行动草稿表现层适配 | 已接受 |
| [ADR-0015](ADR-0015-random-draft-root-prefix-determinism.md) | 随机草稿根与前缀确定性 | 已接受 |
| [ADR-0016](ADR-0016-q18-draft-two-layer-clock-boundary.md) | 草稿边界中的两层时钟 | 已接受 |
| [ADR-0017](ADR-0017-q19-production-supply-ownership-boundary.md) | 角色域生产与 v3 转化职责边界 | 已接受 |
| [ADR-0018](ADR-0018-host-3v3-local-pve-fixture.md) | Host 本地 3v3 PVE 夹具 | 待评审 |
| [ADR-0019](ADR-0019-next-model-experience-reconstruction-direction.md) | 以 next 模型为基底重建原型体验 | 已接受 |
| [ADR-0020](ADR-0020-next-content-v2.1-role-weapon-skill-catalog.md) | next 内容模型的角色、武器与技能目录 | 已接受 |
| [ADR-0021](ADR-0021-s1c-content-driven-roster-and-authoritative-preparation.md) | 内容驱动编成与权威准备/交接 | 已接受 |
| [ADR-0022](ADR-0022-transactional-order-and-tick-event-boundary.md) | 订单执行与 tick 末事件的权威事务边界 | 已接受 |
| [ADR-0023](ADR-0023-order-as-skill-content-bound-effect-and-role-granted-authority.md) | 订单绑定技能的早期模型 | 已替代（ADR-0031） |
| [ADR-0024](ADR-0024-arbitrary-roster-size-and-library-loadout-in-preparation.md) | 任意上场人数与编成期库式整备 | 已接受 |
| [ADR-0025](ADR-0025-authoritative-action-candidate-projection.md) | 权威行动候选投影 | 已接受 |
| [ADR-0026](ADR-0026-owner-full-projection-manual-time-readonly-replay-and-fault-quarantine.md) | 拥有者投影、手动单步、只读回放与故障隔离 | 已接受 |
| [ADR-0027](ADR-0027-state-facts-battle-registry-and-source-registration.md) | 状态事实、战斗登记簿与来源注册 | 已接受 |
| [ADR-0028](ADR-0028-authoritative-boundary-and-cross-domain-commit.md) | 权威边界与跨领域提交语义 | 已接受 |
| [ADR-0029](ADR-0029-resource-transfer-attached-to-prep-swap.md) | 合法换位的附随资源转移 | 已接受 |
| [ADR-0030](ADR-0030-default-empty-jar-and-loose-liquid-production.md) | 默认空罐与散装液生产器 | 已接受 |
| [ADR-0031](ADR-0031-skill-instance-owned-order-plans-and-unified-skill-execution.md) | 技能实例拥有订单方案与统一技能执行 | 已接受 |
| [ADR-0032](ADR-0032-unified-domain-semantics-and-extension-boundaries.md) | 领域语义统一契约与扩展边界 | 已接受 |
| [ADR-0033](ADR-0033-intent-root-operation-correlation.md) | 多步骤 Intent 根 OperationId 与事件因果关联 | 已接受 |
| [ADR-0034](ADR-0034-public-skill-inventory-and-order-bound-effect-profiles.md) | 公共技能实例库存与订单绑定效果档案 | 待评审 |
| [ADR-0035](ADR-0035-independent-battle-positions-and-occupancy.md) | 独立战场位置与占用关系 | 已接受 |
