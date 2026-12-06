# 44 — 设计说明：Web 投影跟进身份模型（WEB-001）

- 状态：已决策（P2，本轮不实施；当前 Web 仍直接引用 Core，不代表已成为公开 API 宿主）
- 日期：2026-12-06
- 关联：docs/30/WB-10、docs/31（P2 待办）、docs/39（观察身份 ADR）、docs/33 WEB-001

## 背景

Web 检视台（src/JarSystem.V3.Web）当前仍通过 Main/Secondary 字段编辑工作台、以固定四区 DTO 展示世界，未完整投影"空槽/已装配工作台 + WorkbenchId"的对象列表。P1c 后 Core 已具备动态装配与身份，Web 投影滞后（WB-10 未完成）。

## 决策

1. **Web 必须重构为 V3 公开 API 的普通宿主**：只调用 `JarSystem.V3.Runtime`（理想路径是 `Contracts`+`Runtime` 公开面），删除任何直接引用 Core 的路径。这与 HostSample 的接入方式一致，让 Web 同时成为"第二个宿主示例"。
2. **投影规则**：
   - 世界视图 = `CaptureSnapshot()`：四区列表（含每区 WorkbenchId）+ 全部工作台对象列表（Id、InstalledAt 槽位、容量、存量液）+ 执行列表；
   - 编辑操作 = 公开命令（CreateWorkbench/AttachWorkbench/DetachWorkbench/TransferJar/...），不再直接操作 World；
   - 空槽与已装配身份在 DTO 中显式区分（`InstalledAt: null` = 已卸载）。
3. **时机**：与 docs/39（观察契约身份化）合并到 P2 实施——两者都要求"身份进入投影层"，一次改造完成，避免两次破坏 Web DTO。
4. **本轮完成的边界**：Web 在当前形态下继续作为 Core 直连演示宿主运行；本轮不迁移项目引用、不宣称公开 API 接入。WEB-001 的公开 API 迁移仅为 P2 决策。

## 理由

- Web 的价值是人工检视台；它的权威来源必须是公开 API，否则会退化为绕过 Runtime 的第二套接入（docs/32 纪律：不留绕过 Core 的第二套业务逻辑）。
- P2 节点化（docs/40）会再次改变模型视图，提前重写 Web DTO 会返工两次。

## 后果

- 正面：Web 成为免费的双宿主验证场；身份化投影与 P2 观察契约一次到位。
- 负面：游戏接入期间（阶段 5）Web 界面暂不显示卸载态工作台的完整对象视图（功能可用性不变）。
- 验收（P2 实施时）：Web 无 Core 直接引用（程序集边界测试扩展到 Web）；快照投影含空槽与工作台对象列表；既有 WebProjectionTests 全绿或同步更新。
