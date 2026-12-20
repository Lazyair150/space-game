# 结合架构图/UML 的不当设计审视

> 状态：只读审视记录（2026-12-19）；不改代码/契约/ADR，不启动⑤⑥，不改 `v3/`。
> 性质：先看结构图（`diagrams/*.puml`）得出"实际长什么样"，再判断"哪里设计不当"。避免凭文档口号或历史结论下判断。
> 依据：`layers/contracts/kernel/characters/authority/resourceworld/v3integration-transport-host/submit-flow` 八张图 + 源码交叉核对；对照 `docs/39`（架构根基审查）、`docs/40`（体验对齐）、`docs/48`（接缝④现状）。

---

## 1. 方法：先看图，再判断

顺序是先从源码产出八张结构图（不预设结论），再拿图去问三件事：职责是否落对层、抽象是否泄漏、概念是否多源。下面每条都指到具体图与类型，不写泛泛的"设计不好"。

---

## 2. 结论：三类发现

### A. 真实的不当设计（应记为债，但不在本轮擅自改）

1. **玩法词汇跨层横切（P0，docs/39 已立）**
   - 图上表现：`contracts.puml` 的 `PlayerSide`(Player0/Player1)、`IntentKind`(4)、`ActionRejectCode`(26)、`ProjectedEventKind` 与 `kernel.puml` 的同名 internal 枚举成对出现；`authority.puml` 的 `ProcessIntent`/`BuildOwnerUnit` 按固定枚举分支；`characters.puml` 的 `ModuleKind` 只有三值、三个子类。
   - 不当点：抽象边界沿"这一版 ATB+v3 订单玩法"切，不沿"可替换规则部件"切。新增"护盾/连携/召唤"要同时改 Contracts、Kernel 状态+Canonical+Fact、Characters、Authority、V3Integration、Host 与测试。
   - 判定：这是"模块化单体"不是"扩展平台"。**在单机竖切阶段可接受，但不能当成已解决**；是否开放扩展面需用户立 ADR（docs/39 P0-A）。

2. **可逆依赖"默认无状态策略 + 内存闭包历史"，不是通用恢复契约（P0）**
   - 图上表现：`submit-flow.puml` 的"域级事务候选分叉"与 `authority.puml` 的 `_history` 分叉重放；`characters.puml` 的 `IOrderLifecyclePolicy`/`IForkable...` 与 `v3integration-transport-host.puml` 的 `V3DomainBackend.CreateFork/RetainAfterFork`。
   - 不当点：`ICharacterDomainBackend`（characters.puml）只有资源采样与命令，没有 Snapshot/Restore/Clone；`AuthoritySession._history` 是 `List<Action<AuthoritySession>>`，不可序列化、无检查点；`IOrderLifecyclePolicy` 可注入有状态对象，候选试探会污染它；v3 后端部分失败路径仍留已提交对象。
   - 判定：F1–F3 与接缝③的"根重建"在已验证范围内正确，但**不能外推为任意玩法都安全分支/恢复**（docs/39 P0-C）。越晚补越贵。

3. **实际 Host 与已接受的 Transport 是两条路径（P1）**
   - 图上表现：`layers.puml` 里 Host→Authority 是直连，Host 不连 Transport；`v3integration-transport-host.puml` 里 `LocalDuelService` 自定义一套 `HostDraftOperation/HostDraftRequest`，与 Transport 的 `DraftOperationKind/DraftRequest` 并存。
   - 不当点："可替换传输"的架构承诺与实际运行路径不一致，两套草稿枚举/DTO 长期漂移；想换真实网络不能只换适配器。
   - 判定：ADR-0006 白名单禁止 Host 依赖 Transport，直连是**已接受的取舍**；但重复协议是债，需统一入口或改边界后另案处理（docs/39 P1）。

### B. 不是不当设计，是"还没做"（不要误判为缺陷）

- **UI 与旧原型有明显差距**：`v3integration-transport-host.puml` 的 `wwwroot` 只有战斗/域/行动/草稿/事件；缺结果面板、回放导出导入、速度/暂停/单 tick、P1 视角切换。这不是设计错了，是接缝⑥"Host 全量表现"未启动，且验收下限已固化在 `交接文档/24` 与 `docs/40`。
- **内容概念在两套数据里长得不同**：旧 `pack.json`（角色/武器/技能/类别）与新 `base.v2.json`（角色+世界构造/生产器/工作台/订单）不是一一对应；这是**按新模型重建概念**（ADR-0019 已接受），不是照搬旧模块，见 `docs/40` §2.3。
- **Manager/AdminKill 等管理命令未进事务**：接缝③按用户指示保持现状并登记为以后，不是遗漏。

### C. 图中可见、值得盯住的"正确但脆弱"处

1. **公开/内核枚举成对维护**：`contracts.puml` 与 `kernel.puml` 的 `ActionLockSlot`/`ActionRejectCode`/`PreviewEffectKind`/`ActionReject`/`PlanPreview` 是镜像类型，靠镜像测试防漂移。这是为了"Kernel 无公开类型"的正确代价，但每加一个拒绝码要改两处 + 测试。
2. **订单技能摘要跨三处表示**：`characters.puml` 的 `SkillDefinition` → `kernel.puml` 的 `OrderSkillSpec` → `contracts.puml` 的 `ProjectedOrderSkill`。接缝④把它串成一条绑定链，合法性与效果只在 `Delivered` 生效；链条任一处漏改会退化为"订单不可执行"。这是已验证的脆弱点，改动时要三点同测。
3. **v3 公开门面很窄是好事但也是瓶颈**：`resourceworld.puml` 的 `V3WorldSession` 是唯一公开类型、无 Restore/Fork；所有可逆都压在 `V3DomainBackend` 的操作日志 replay + 退役热备上（接缝③）。若未来 v3 侧要更强恢复，得先扩门面契约。

---

## 3. 一句话判断

结构本身（单一权威、规则单一推演路径、v3 隔离在适配层、公开面收窄、事件自带语义）是**正确且值得保留**的；不当之处集中在"边界按当前玩法切死、可逆与内容未形成通用契约、传输入口两路并存"——这三处是**已知的架构债**，不是 UI/玩法层面的 bug，也不是"换个模型/加个按钮"能解决的。是否偿还、何时偿还，须由用户立 ADR 决定；本审视不擅自启动⑤⑥或改任何代码。

---

## 4. 与用户本次问题的关系

用户要的"UI 至少与原型相似 + 细节打磨"属于 B 类"还没做"，不是设计错误；把它写成接手必读的验收下限（`交接文档/24`）即可，不必因此重构架构。真正需要用户警惕的是 A 类三条：继续往固定 switch 和 Host 常量里堆新玩法，会让 UI 对齐的成本越来越高。
