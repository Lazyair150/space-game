# Design Note 0006：Web 投影跟进身份模型

- 状态：已实施。Web 现在只引用 `Contracts` + `Runtime`，不再引用 `Core`（由 `V3PublicApiBoundaryTests.ProjectReferencesFollowTheV3LayerDirection` 强制）。
- 日期：2026-12-06
- 关联：[ADR-0011](adr-0011-workbench-identity-in-commit-observation.md)、[ADR-0012](adr-0012-fixed-four-zone-model.md)

## 背景

决策时 Web 检视台通过 Main/Secondary 字段编辑工作台、以固定四区 DTO 展示世界，未完整投影"空槽 / 已装配工作台 + `WorkbenchId`"的对象列表。Core 已具备动态装配与身份，Web 投影滞后。

## 决策

1. **Web 必须重构为 V3 公开 API 的普通宿主**：只调用 `JarSystem.V3.Runtime`（理想路径是 `Contracts`+`Runtime` 公开面），删除任何直接引用 Core 的路径。这与 HostSample 的接入方式一致，让 Web 同时成为"第二个宿主示例"。
2. **投影规则**：
   - 世界视图 = `CaptureSnapshot()`：四区列表（含每区 WorkbenchId）+ 全部工作台对象列表（Id、InstalledAt 槽位、容量、存量液）+ 执行列表；
   - 编辑操作 = 公开命令（CreateWorkbench/AttachWorkbench/DetachWorkbench/TransferJar/...），不再直接操作 World；
   - 空槽与已装配身份在 DTO 中显式区分（`InstalledAt: null` = 已卸载）。
3. **时机**：与 [ADR-0011](adr-0011-workbench-identity-in-commit-observation.md)（观察契约身份化）合并实施——两者都要求"身份进入投影层"，一次改造完成，避免两次破坏 Web DTO。
4. **已完成**：Web 的项目引用已收敛到 `Contracts` + `Runtime`，不再有直接引用 Core 的路径。

## 理由

- Web 的价值是人工检视台；它的权威来源必须是公开 API，否则会退化为绕过 Runtime 的第二套接入（纪律：不留绕过 Core 的第二套业务逻辑）。
- 节点化（[ADR-0012](adr-0012-fixed-four-zone-model.md)）会再次改变模型视图，提前重写 Web DTO 会返工两次。

## 后果

- 正面：Web 成为免费的双宿主验证场；身份化投影与观察契约一次到位。
- 验收（已满足）：Web 无 Core 直接引用（`V3PublicApiBoundaryTests` 已覆盖 Web）；快照投影含空槽与工作台对象列表；`WebProjectionTests` 全绿。
