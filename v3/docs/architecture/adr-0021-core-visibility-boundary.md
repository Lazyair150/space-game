# ADR-0021：Core 公开面收紧（宿主只能经 Runtime 接入）

- 决策状态：**已批准**（2026-12-15 用户评审通过，采用方案 A）
- 实现状态：**已完成**（B1，2026-12-15；Debug/Release 640 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0008](adr-0008-projection-contract.md)、[ADR-0015](adr-0015-api-version-governance.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)、[ADR-0019](adr-0019-single-jar-identity-ownership.md)
- 替代登记：无（仅收紧程序集可见性，不改领域语义）
- 影响面：`JarSystem.V3.Core` 程序集可见性；**不改 Contracts DTO、不改 `V3WorldSession` 公开签名、不改 API 版本**
- 前置条件：用户确认“Core 不需要作为独立公开库交付”（见下“备选方案 B”）

## 问题（带证据）

- 公开面纪律只靠文档与项目约定：Core 目前导出 **94 个公开类型**（Phase 0 P-05 反射实测），而 Runtime 只导出 1 个 `V3WorldSession`。
- 宿主程序集（例如 Web）只要加上对 Core 的项目引用即可绕过 Runtime 直接写世界；现有 `V3PublicApiBoundaryTests` 只能检查项目引用与 Runtime 签名，不能阻止新增 Core 引用或 Core 内部类型被外部消费。
- 这使后续内部拆分（R6/World/Execution 协调者拆分）无法在编译期保证只影响 V3 内部；Core 公开面事实上成了未受 ADR-0015 治理的第二 API 面。
- 模块边界审计（`v3-module-boundary-audit-2026-12-15.md`）：去掉 Web/控制台/samples/tests 不影响 Core+Contracts+Runtime 运行；Web 只依赖 Contracts/Runtime；Core 零依赖且当前可独立运行。

## 决策（提案，推荐方案 A）

### 方案 A（默认）

1. `JarSystem.V3.Core` 所有顶层公开类型改为 `internal`（含 `public static class ModelPlanner`、`World`、`Zone`、`Workbench`、`Execution`、求解器/模型类型等）；成员可保持原声明，由类型可见性统一收口。
2. 保留既有 `InternalsVisibleTo`：`Core → Runtime / Tests`。Runtime 与测试继续可访问 Core；Contracts 与 Web 不获得 Core 访问权。
3. 新增编译期边界测试：反射断言 `JarSystem.V3.Core.GetExportedTypes()` 为空；`JarSystem.V3.Runtime` 仍只导出 `V3WorldSession`；`JarSystem.V3.Contracts` 52 类型快照不变。
4. 验收：Debug/Release 构建 0 警告 0 错误；全量测试（当前 639 用例）通过；`ApiPublicSurfaceTests` 不变；版本仍为 `1.0.0-preview.23`。

### 备选方案 B（若产品需要无 Runtime 的 Core 独立库）

不把 Core 全部 internal，而是把 Core 的对外子集显式治理（文档化 + 快照测试 + ADR-0015 版本规则），Runtime 继续作为推荐入口。代价：治理成本翻倍，Core 内部重构的编译期保护弱于方案 A。

## 非目标

- 不改任何领域语义、命令/快照/事件行为、提交顺序或线程约束。
- 不删除测试专用生产代码（`ModelFeasibilityMatcher`、`OrderLibrary`）；它们的去留/迁移在模块边界审计中单列，避免与纯可见性改动混批。
- 不改变 Web/示例作为外部宿主的接入方式（它们本来就只引用 Contracts/Runtime）。

## 实施影响与风险

- 主要影响测试工程中少数以 Core 公开类型作为公开成员/基类的辅助类型：`internal` 类型使这些辅助类型需降为 `internal`/`private`（tests 已获 IVT，不影响测试本身）；预计为编译错误驱动的机械修正。
- 若任何外部项目实际引用 Core，将在编译期失败——这正是要暴露的越界；当前 V3 仓库内只有 Runtime 与 Tests 引用 Core。
- 纯可见性变化，回退为单提交 revert。

## 验收标准（测试先行）

1. 新增失败测试：断言 Core 无导出类型（当前 94 → 失败），并断言 Runtime 仍只导出 `V3WorldSession`。
2. 改可见性后测试转绿；全量 639 用例通过；构建 0 警告 0 错误。
3. 公开面快照（Contracts/Runtime）无 diff。

## 实施结果（2026-12-15，B1）

- 测试先行：`V3PublicApiBoundaryTests.CoreAssemblyExportsNoPublicTypes` 先失败（当时导出 94 个类型），改可见性后通过。
- 变更：`JarSystem.V3.Core` 36 个文件共 94 处顶层 `public` 声明改为 `internal`；`InternalsVisibleTo` 保持 `Core → Runtime / Tests`。测试中 4 个 `[Theory]` 方法因参数使用内部枚举，改为 `int` 参数在方法体内转型（`InlineData` 数值与用例数不变）。
- 验证：Debug/Release 构建 0 警告 0 错误；测试 **Total 640 / Failed 0**（Debug 15.4s、Release 10.8s）；`ApiPublicSurfaceTests` 通过（Contracts 52 类型、Runtime 1 类型、版本 `1.0.0-preview.23` 未变）。
