# Space Battle 审计整改记录

状态：第一批（确定性 / 同刻结算 / 门禁）已修复；Runtime 八项能力已接入；真实 V3 跨进程恢复仍依赖外部对账。

## 已修复

| 问题 | 修复 | 证据 |
| --- | --- | --- |
| 同 BTU 因果阶段可倒退 | `BattleTimeline` 记录 `_lastPhaseIndex`，退回阶段抛 `PHASE_IN_PAST` | `battle-time.test.mjs` |
| `nextBatch` 异常丢批次 | 新增 `peekBatch`；`runNextBatch` 仅在处理器成功后提交 | `battle-time.test.mjs` |
| 弹体与技能不共享同刻快照 | Impact 批次统一收集 effect，调用一次 `resolveEffectBatch` | `battle-sim-runtime.test.mjs` |
| 技能射程 999 失效 | 排程写入 `range`，释放时复检 | `battle-sim-runtime.test.mjs` |
| Ready 可重复释放 | 排程成功后从 `readySkills` 删除 | `battle-sim-runtime.test.mjs` |
| Unknown→Unknown 解除屏障 | `resolveRequest` 只在非 unknown 时移除 | `battle-pulse.test.mjs` |
| 最后一脉冲提前换回合 | `awaitingRoundAdvance`，下一次 `runPulse` 才进入新回合 | `battle-pulse.test.mjs` |
| 脉冲可落 RoundStart | 配置要求 `0 < btu < roundLength` | `battle-pulse.test.mjs` |
| 区间容量错误求和 | 改为峰值并发扫描 | `battle-resources.test.mjs` |
| Adapter 丢失响应正文 / RequestId | 保存 `body`，HTTP 传 `X-Request-Id` | `battle-v3-adapter.test.mjs` |
| 门禁缺失/旧路径 | 恢复 `tools/*`、`build:check`、CI；smoke 仓库相对路径；新增 battle smoke | `npm run check` |

## 验证

```text
npm test          159 / 0
npm run arch      40 modules, 8053 lines
npm run content   8 skills / 3 enemy / 20 codex / 7 seeds
npm run build:check
npm run smoke
npm run smoke:battle
```

## 仍未完成

- `BattleRuntime` 已把 Timeline、Pulse/K、Combat、Action、Resources、ShipAssembly、Movement、V3 adapter port 接到同一 BTU 时钟（`src/battle/runtime.js`，9 facts）。
- 真实 V3 幂等恢复：V3 没有 RequestId 查询端点，`reconcile` 仍不能证明跨进程恢复。
- `battle-sim` 仍是独立垂直切片，没有接入现有 `index.html` 的完整战斗流程。
- UI 不是完整战斗操作界面。
