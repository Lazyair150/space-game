# ADR-0030：默认整备同时带空罐与散装液生产器

- 状态：已接受并落地（2026-12-21 用户确认“当然是默认一只空罐生产器 + 一只散装液生产器”；`docs/50` 实施边界内完成）
- 日期：2026-12-21
- 范围：`atb-demo/next` 的默认整备、内容库与准备界面；不改 ResourceWorld/V3 的既有规则、角色数值、工作台/订单/武器内容，不改 `v3/` 或旧原型。
- 关联：ADR-0021、ADR-0024、ADR-0029；`docs/43`、`docs/50`。
- 基线：实施前内容 `2.5.0`、API `0.1.0-preview.12`、next 919 条全绿；落地后内容 `2.6.0`、API `0.1.0-preview.13`。

## 1. 背景

默认生产器此前只有一种输出：周期生产一只**已装角色液体的罐**。用户确认，新角色默认应同时有一只**空罐生产器**和一只**散装液生产器**；这样才能把默认生产的空罐与散装液用于现有工作台填充、改形与订单链路，而不是开局就拿到预装液体罐。

“默认两项”不等于删除已有能力。显式预装液体罐仍必须可由内容定义、正常生产与测试；旧的自定义内容不能因新增默认而失效。仓库没有一个可直接改造成两种输出的旧数据消费者假设：`ProducerOutputKind` 只有 Liquid/Jar，内容库有 10 条生产器（5 形 × 2 液，全部 Jar），30 个角色的默认均仅引用其中一个。

## 2. 决策

### 2.1 输出类型与兼容

1. `ProducerOutputKind` 保留 `Liquid`（散装液）与 `Jar`（预装液体罐），新增 `EmptyJar`。
2. `EmptyJar` 产出形状由 `Shape` 指定、无液体：产出罐使用 V3 的空罐类型 `Empty`；`Liquid` 字段对该类型不参与运行时供液，规范内容写 `Empty`。`Jar` 与 `Liquid` 继续要求 Yin/Yang，并沿用角色液一致性检查。
3. 运行时已有 `V3JarType(shape, Empty)`、空罐移动/改形/Fill 与录制日志能力；不新增 Core 动作、TransitionKind 或 ResourceWorld 规则。Domain 对 EmptyJar 调用 `AddJar(shape, LiquidKind.Empty)`，交付事件如实带 `OutputKind=EmptyJar` 与形状。

### 2.2 基础内容与默认整备

1. 内容版本升至 `2.6.0`。现有 `prod.<shape>.jar.<yin|yang>` 的 ID、周期与缓冲不变，输出改为 `EmptyJar`，`shape` 为对应形，`liquid` 为 `Empty`（ID 中的 jar 表示产罐，不再表示已装液）。
2. 每种形与两种角色液各新增一个 `prod.<shape>.liquid.<yin|yang>`：`OutputKind=Liquid`、`Shape=null`、`Liquid=yin|yang`，与同形同液的产罐器共享周期/产量/缓冲。库共 20 条生产器。
3. 角色 `RoleConstructDefaults` 用非空有序 `ProducerIds` 取代单个 `ProducerId`：第一位是空罐生产器，第二位是散装液生产器，均属于该角色形与液。默认两份都可正常编辑、启停、换库或删除；空数组仍表示明确无默认生产的显式选择（自定义角色是否允许留待校验规则）。
4. `RoleWorldConstructDefinition.Producer` 继续作为旧单默认内嵌内容的兼容入口；库式内容以 `ProducerIds` 为默认真源。旧内容/测试若给出单个内嵌 Producer 仍按旧语义装载。
5. 准备默认只把 `ProducerIds` 展开为启用的 Producer 模块（稳定顺序/稳定身份规则沿用现有整备）；不会自动追加工作台/订单，不改目前三模块规则之外的内容。

### 2.3 校验与表现

- 库级校验：默认 producerIds 非空、每项在库中存在、无重复、数量与模块上限兼容。旧字段 `producerId` 继续可读，缺省时可从第一个 `producerIds` 兼容写到旧视图；规范写新字段。
- 模块校验：`EmptyJar` 必须有已登记形状，不要求等于角色单液；`Jar`/`Liquid` 仍需 Yin/Yang 且符合角色单液。`Liquid` 的 Shape 仍为空。准备保存逐项复用此规则。
- 平衡检查：空罐输出按形状参与生产/工作台兼容检查，不要求角色液被工作台接受；散装液生产器仍要求对应工作台接受该液。
- 准备界面从默认列表生成空罐 + 散装液两张可编辑卡，显示空罐形状/产量；显式预装罐仍可从库添加。主界面生产器标签与事件摘要应区分空罐、散装液、预装罐。
- 版本标识：API `preview.12` → `preview.13`（契约快照随增量更新）；内容 `2.6.0`。

## 3. 考虑的替代方案

- **只改 JSON 为 Liquid**：无法满足同时产空罐；用户明确要两类默认。
- **新增 20 条并保留旧 Jar 库**：兼容但库有 30 条、相近 ID 语义重复，用户看到的默认库仍混入旧预装罐生产器。选择改现有 10 条为 EmptyJar、新增 10 条 Liquid；显式 Jar 能力保留给自定义内容。
- **把空罐液性塞进 Yin/Yang**：空罐是 `Empty` 既有无液体；按角色液伪造会错误供液和阻塞工作台。选择独立 EmptyJar 输出形状语义。
- **默认数组允许重复/空**：会造成不稳定或“默认两只却少一只”。校验重复并拒绝未知；默认空仅通过自定义留空整备取得，不写入角色出厂默认。

## 4. 后果与验证

- 积极：新局直接体验空罐/散装液与工作台/改形/订单真实配合；不删预装罐、不碰底层规则。
- 代价：内容版本、API 版本、快照与读取旧 `producerId` 的测试需更新；旧内容通过迁移兼容读取。基础库与默认角色测试从 10/单默认改为 20/双默认。
- 验收：内容校验与 pack roundtrip、CharacterDomain 生产事件与 V3 存储状态、准备默认/自定义覆盖、Host API/UI 默认两卡与实际 tick 产出（空罐 Empty、散装液入账本）、旧 Jar 生产仍绿，最后运行 `atb-demo/verify.bat --no-pause`。
- 不在范围：改产出周期/总量/其他数值、新增工作台/订单、改变生产器容量或队列、做通用输出物系统。

## 5. 迁移与实施落点

- 内容：`content/base.v2.json`；读取/写出 `ContentPackV2.cs`、`ContentDefinitions.cs`、`ContentValidation.cs`、`ContentBalance.cs`。
- 运行：`CharacterDomain.cs` 的产罐分支、`AtbDuel.Characters` 的事件载荷；Host `LocalDuelService.cs` 的 legacy 默认 producer 分支；准备 `AtbDuel.Authority/Preparation/PreparationSession.cs` 的默认展开与保存校验；`AtbDuel.Host/wwwroot/app.js` 默认回退与生产器显示。
- 测试：先更新/新增失败断言，再实现；不改弱旧预装罐测试，只让期望默认行为随新契约更新。

## 6. 实施与验证记录

- 内容与兼容：`content/base.v2.json`、API 与页面版本升至 `2.6.0` / `preview.13`；旧 10 条产罐器保留 ID/周期/产量/缓冲并升级为 `EmptyJar`（形不变、液 `Empty`），新增 10 条 `prod.<形>.liquid.<yin|yang>` 散装液生产器；30 个角色默认写双 `producerIds`，同时保留首个 `producerId` 兼容。旧单默认内嵌生产器与显式 `Jar` 内容仍能读取、产生。
- 规则与运行时：`ContentDefinitions` / `ContentPackV2` / `ContentValidation` / `ContentBalance` 支持 `EmptyJar` 与新默认数组；`PreparationSession` 从默认列表展开两个启用的 Producer；`CharacterDomain` 用 `AddJar(shape, Empty)` 产出空罐并如实发交付事件，散装液走既有入账路径；Host 旧单人夹具也改为默认空罐 + 散装液两只生产器。未改 ResourceWorld/V3 规则、角色数值、工作台、订单或武器内容。
- 页面：准备编辑器默认显示并保存两张可编辑生产器卡（空罐带形、散装液固定角色液），仍可添加旧预装罐；主界面和模块/资源投影区分空罐、散装液、预装罐。
- 测试：`ContentV26DefaultProducersTests`（库 20 条/30 角色双默认、旧字段兼容、非法内容拒绝、Domain 真实事件区分）、准备/角色/宿主/契约/Authority 相关断言同步；保留显式预装罐测试。全量 `atb-demo/verify.bat --no-pause` exit 0，治理门 OK，next **923×2**、旧原型 **79×2**（各项目双次）。
- 真浏览器：preview.13 热座 Host（5188）与无头 Edge 中，选 c01 即显示 2 张默认生产器（空罐/散装液）并可保存；同局 c01 与 c08 开局后推进至首回合 tick 13，P0 私有投影实际出现 3 只“木·空罐（无液）”与 3 点阴液散装库存，生产器 elapsedTicks=1、buffered=0；此前 tick8 的 P1 私有投影也看到 1 只土·空罐与 1 点阳液散装库存。证据图：[默认两卡](../assets/host-s9-default-loadout.png)、[实际产出](../assets/host-s9-p0-mixed-production.png)。
- 边界/未尽：未做自动填充、自动订单或额外生产规则；工作树含本轮之前既有脏改动，本轮未 commit。API `preview.13` 之后不再增加新字段；后续若扩展其他输出物类型，应另立 ADR，不复用 `EmptyJar` 语义。
