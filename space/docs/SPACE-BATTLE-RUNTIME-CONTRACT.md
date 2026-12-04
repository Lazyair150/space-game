# Space Battle Runtime 集成契约

状态：Runtime 总线已接通；不是完整 P6/P7/P8/P10 产品。

## 已接入

`src/battle/runtime.js` 是单一协调者，把八项能力接到同一条 BTU 时间线：

```text
BattleTimeline（BTU / 因果阶段 / 批次）
  ├─ BattlePulseDriver（K / RequestId / Inbox 屏障）
  ├─ BattleSim（技能 / 弹体 / EffectBatch / 终局）
  ├─ BattleAction（Planned→Locked→Admitted→Executing→Completed）
  ├─ ResourceBook（energy 容量预留 / commit）
  ├─ ShipAssembly（组件能力 → hull / shield / energy / weapon）
  ├─ MovementPlan（按 segment BTU 提交位置）
  └─ V3 adapter port（pre-resolved 决策队列）
```

## 规则

1. 只有 `BattleTimeline` 推进 BTU；Runtime 不维护第二套时钟。
2. `Pulse` 批次触发一次 `runPulse()`；资格来自该脉冲快照。
3. `accepted` 立即写入 Inbox，并在 `btu + 1` 的 `Impact` 阶段排程技能事件。
4. K 只由 `BattlePulseDriver` 扣减；Runtime 不直接改 K。
5. Accepted 请求创建 `BattleAction`，并在 `energy:<ship>` 池预留 1；Impact 后 complete + commit。
6. `rejected` 不消耗 K；`unknown` 保持屏障，由 adapter 决策队列补齐。
7. 技能释放走 `BattleSim` 的射程复检、Ready 消耗和 `resolveEffectBatch`。
8. 装配船的 hull / shield / energy / weapon 来自组件 capability；缺省能力使用显式默认值。
9. `Movement` 事件在对应 segment 结束的 BTU 提交；被占用时进入 blocked，不移动。
10. 多段路线按 `segmentBTU` 逐段结束提交。

## Adapter 边界

`createV3AdapterPort(adapter)` 把异步 adapter 的决策预处理成同步队列：

```js
const port = createV3AdapterPort(adapter);
await port.resolve(request);      // 真实 adapter.submit
port.submit(request);             // Runtime 同步消费已解析决策
```

Runtime **不会**在 tick 中 `await`。未预解析的请求返回 `unknown` 并保持屏障，这是安全行为，不是静默接受。

## 验收

`tests/battle-runtime.test.mjs` 9 facts：

- Pulse 接受后 K 归零并排程技能；
- 拒绝不扣 K；
- Pulse 与战斗共享同一 BTU；
- assembly 派生 hull=40 / shield=14 / energy=3 / weapon=6；
- connected port 参与决策；
- 单段移动在 segment BTU 提交；
- 多段移动逐段提交；
- 非法 assembly 拒绝；
- V3 adapter 决策可预解析、被消费且不重复。

全量 `npm test` 为 159 unit tests。

## 明确边界

- 武器当前已有 BattleSim/Runtime 的弹体生命周期：Launch 创建独立 Projectile，正飞行时间的弹体每个 BTU 在 Impact 阶段更新直线位置，到达发射时锁定的位置后命中；目标在途中移动或被摧毁则脱靶，发射者被摧毁不撤销已发射弹体。零 BTU 武器保持即时命中。Runtime 快照与阵营 Read Model 已投影在途弹体；只向发射方或在发射时看见发射者/目标的阵营披露相应身份，隐藏发射者的来袭弹体不泄露其身份。正式 Canvas 已绘制可见弹体当前位置与已知起点轨迹。场景 DTO 与 Legacy Runtime adapter 只传递显式配置的武器，不合成默认武器。正式 HUD 已接入可见目标选择（仅使用当前观察位置）、计划移动终点射程覆盖预览、地形 LOS 过滤和二次确认 LaunchWeapon 命令；不会读取敌方未来移动终点。Runtime 准入和 Launch 阶段均复检 LOS。基础弹体每 BTU 推进时会以 supercover 网格遍历检查本段经过或触及的格子（包含对角线恰好触及的侧邻格），越界或进入阻挡移动的地形格（如墙壁/货箱）即记录 projectile.blocked 并移除弹体；Runtime 通过当前 Grid 提供阻挡查询，因此飞行途中新增/变化的地形阻挡会在下一次推进时生效。被阻挡弹体不会进入 Impact 伤害结算。地形检查通过后，同一 supercover 路径会按从起点到终点的顺序检查当前 operational 敌方飞船；首个进入路径的敌方单位会被本弹命中并终止飞行，伤害进入该 BTU 的 EffectBatch。友军单位默认透明，不阻挡弹体；当前 Weapon schema 没有友军伤害字段，因此不会隐式开启友军伤害。原定目标仍在锁定终点时由正常 projectile.impact 结算。碰撞事实仅向发射方团队投影，Read Model 只提供碰撞位置，不暴露被撞单位 ID。曲线/制导、命中/脱靶特效、弹药/恢复阶段、多目标武器和主动防御拦截仍未接入。
- 武器行动槽与移动后发射约束已接入 Runtime；新增测试已编写，尚未执行。
- V3 adapter 的 `unknown` 跨进程恢复仍依赖外部对账端点；Runtime 只保证不跳过屏障。
- `battle.html` 仍是战斗垂直切片演示，不是完整游戏 UI。
- Movement 只处理位置与占用，不处理地形伤害/视野。

**结论**：八项能力已进入同一 Runtime 总线，P1–P8 的代码边界不再各自为政；不等于 P6/P7/P9/P10 完成。
