# atb-demo/next 架构图与类型 UML（PlantUML）

> 状态：只读源码梳理产出（2026-12-19）；不改生产代码/契约/版本，不启动⑤⑥，不改 `v3/`。
> 性质：以当前源码为事实源的架构/UML 图集合，接手 AI 用它建立 next 主干的结构地图。
> 依据：`next/src/*/*.csproj`（依赖方向）、公开门面签名、`docs/39`（架构审查）、`docs/48`（接缝④现状）。图是结构快照，不替代源码；有冲突以源码为准。

## 索引

| 图 | 回答什么 |
|---|---|
| [layers.puml](layers.puml) | 10 个程序集的分层与依赖方向；哪些是零引用工程；Host 为何不消费线协议 |
| [contracts.puml](contracts.puml) | 公开契约层类型：意图/投影/事件/订单技能摘要/回放 |
| [kernel.puml](kernel.puml) | 规则内核类型：KernelMatch、单一推演管线、时间轴策略、不可变推演会话、事实语义 |
| [characters.puml](characters.puml) | 角色域类型：模块实例层次、后端端口、内容模型 2.6.0、角色自带世界构造 |
| [authority.puml](authority.puml) | 唯一权威类型：草稿、准备会话、事务、控制器、投影、进程内网关 |
| [resourceworld.puml](resourceworld.puml) | 搬入的 v3 核心三层：Contracts / Core(Domain+Solving) / Runtime 门面 |
| [v3integration-transport-host.puml](v3integration-transport-host.puml) | V3Integration 适配、Transport 消息、Host 与浏览器表现 |
| [submit-flow.puml](submit-flow.puml) | 一次意图/草稿确认从宿主到公开投影的调用链（顺序图） |
| [design-review.md](design-review.md) | 看完结构图后审视"哪里有不当设计"：真实的架构债 / 只是还没做 / 正确但脆弱处，三条分类结论 |

## 怎么渲染

任一 PlantUML 渲染器即可，例如 `java -jar plantuml.jar diagrams/*.puml`，或用 VS Code / IntelliJ 的 PlantUML 插件预览。图内 `skinparam defaultFontName "Microsoft YaHei"` 以适配中文。

## 接手时先看清的三条事实

1. **依赖是单向的**：Contracts / Kernel / Characters / ResourceWorld.Core / ResourceWorld.Contracts 零项目引用；Authority 才把 Kernel、Characters、V3Integration、Transport 汇到一起；Host 只依赖 Contracts / Authority / Characters。
2. **规则只有一份推演路径**：`ActionPipeline.Simulate` 被提交、预览、执行共用；v3 订单的可逆在角色域后端分叉层，不在 Kernel。
3. **UI 是投影，不是第二真相**：草稿确认前公开面不变；下一轮 UI 对齐的验收下限见根 `交接文档/24` 与 `docs/40`。
