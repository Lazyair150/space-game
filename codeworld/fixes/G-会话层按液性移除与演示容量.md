# 批次 G — 清理战役中发现的语义缺口（2026-12-10）

**状态**：完成。测试 591 → 597 全绿（`dotnet build` 0 警告 0 错误）。

本批不是从隐患登记表来的，而是在"全面系统清理"（文档 / 注释 / API / 流畅性）中实测发现的。
判据与 A–F 一致：先写能复现的测试并确认失败，再改实现。

---

## G-1 会话层缺按液性移除的重载（API 缺口）

**现象**：`V3WorldSession.RemoveLiquid` 只有 `RemoveLiquid(V3ResourceAddress, int)`。
Core 已有 `World.TryRemoveLiquid(zone, type, count)`，会话层没透出——宿主无法从多液性的 `Resource` 区移除指定液性。
这正是 `supersession-register` SUP-007 记录的"多液性资源区用单液种 API 判断"在会话层的残留。

**先失败**：`SessionLiquidRemovalTests` 4 处 `CS1501`（`RemoveLiquid` 没有 3 参数重载）。

**改后**：新增 `RemoveLiquid(V3ResourceAddress, V3Liquid, int)`；无液种重载补上"多液性区会被拒绝"的说明。
公开面快照与 `V3ApiVersion` 同步推进到 `1.0.0-preview.21`（新增成员 = Minor 级）。

**顺带修正**：`V3ApiVersion.Patch` 原为 10，与 `Version = "1.0.0-preview.N"` 的前三段不一致；改为 0。

---

## G-2 Core 带液性移除缺 Check 阶段（真实缺陷）

**现象**：`World.RemoveLiquid(zone, type, count)` 直接进 `zone.RemoveLiquidOfType` → `ApplyRemoveLiquidOfType`，
在 Apply 阶段复核；库存不足时抛 `InvalidOperationException` 并**穿透 `Try*` 入口**。
无液种路径 `World.RemoveLiquid(zone, count)` 却是先 `count > zone.AvailableLiquidCount` 复核再返回结构化拒绝。
同一语义条件，两条路径处理方式不同——违反物理层 Check/Apply 分离。

**先失败**：`TypedRemovalRejectsMoreThanTheZoneHolds` 抛异常而不是拿到拒绝。

**改后**：带液性路径先 `zone.CheckRemoveLiquidOfType(type, count)`，不通过则返回 `Capacity` 拒绝。
数值语义不变，只把"抛异常"改成"结构化拒绝"。

---

## G-3 演示世界资源区无界导致控制台退化（流畅性）

**现象**：`V3SessionDispatcher.CreateDemoOptions()` 没有设置 `ResourceJarCapacity` / `ResourceLiquidCapacity`，
默认 `int.MaxValue`。实测连续 10 000 个仿真周期（无人消费）：

| | 修复前 | 修复后 |
|---|---|---|
| 工作集 | 825 → 1793 MB | 722 → 730 MB |
| 每 1000 周期 | 332 → 2355 ms | 约 45 ms，稳定 |
| `GET /api/commits?maxCount=256` | 344 MB | 1.0 MB |

**这不是泄漏**：库存单调增长 → 每次提交捕获全量区快照 → 提交观察保留最近 256 条 → 保留量 = `256 × 世界规模`。

**改后**：演示配置改为 64 / 64 并显式声明接受液性（与控制台「世界启动配置」表单默认值一致），
满仓后供给进入背压——这正是 V3 要展示的容量语义。控制台 `loadCommits` 的 `maxCount` 由 256 改为 64。
`docs/05` 与 `docs/07` 写明提交观察的保留成本与实测基线。

---

## 本批未做

- 未改 `V3WorldSession` 的提交缓冲上限（256）：它由 ADR-0010 定义，改动属于契约变更。
- 未改执行事件流的保留策略：H-11 已判定"宿主需要看到终态执行"，本轮实测（60 单 +21 MB）后仍维持原判。
