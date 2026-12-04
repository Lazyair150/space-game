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

- 武器当前已有 BattleSim/Runtime 的弹体生命周期：Launch 创建独立 Projectile，正飞行时间的弹体每个 BTU 在 Impact 阶段更新直线位置，到达发射时锁定的位置后命中；目标在途中移动或被摧毁则脱靶，发射者被摧毁不撤销已发射弹体。零 BTU 武器保持即时命中。Runtime 快照与阵营 Read Model 已投影在途弹体；只向发射方或在发射时看见发射者/目标的阵营披露相应身份，隐藏发射者的来袭弹体不泄露其身份。正式 Canvas 已绘制可见弹体当前位置与已知起点轨迹。场景 DTO 与 Legacy Runtime adapter 只传递显式配置的武器，不合成默认武器。正式 HUD 已接入可见目标选择（仅使用当前观察位置）、计划移动终点射程覆盖预览、地形 LOS 过滤和二次确认 LaunchWeapon 命令；不会读取敌方未来移动终点。Runtime 准入和 Launch 阶段均复检 LOS。基础弹体每 BTU 推进时会以 supercover 网格遍历检查本段经过或触及的格子（包含对角线恰好触及的侧邻格），越界或进入阻挡移动的地形格（如墙壁/货箱）即记录 projectile.blocked 并移除弹体；Runtime 通过当前 Grid 提供阻挡查询，因此飞行途中新增/变化的地形阻挡会在下一次推进时生效。被阻挡弹体不会进入 Impact 伤害结算。地形检查通过后，同一 supercover 路径会按从起点到终点的顺序检查当前 operational 敌方飞船；首个进入路径的敌方单位会被本弹命中并终止飞行，伤害进入该 BTU 的 EffectBatch。友军单位默认透明，不阻挡弹体；当前 Weapon schema 没有友军伤害字段，因此不会隐式开启友军伤害。原定目标仍在锁定终点时由正常 projectile.impact 结算。碰撞事实仅向发射方团队投影，Read Model 只提供碰撞位置，不暴露被撞单位 ID。直射与首版制导弹体已接入；命中/脱靶特效、弹药/恢复阶段和多目标武器仍未接入。
- 武器行动槽与移动后发射约束已接入 Runtime；新增测试已编写，尚未执行。
- V3 adapter 的 `unknown` 跨进程恢复仍依赖外部对账端点；Runtime 只保证不跳过屏障。
- `battle.html` 仍是战斗垂直切片演示，不是完整游戏 UI。
- Movement 只处理位置与占用，不处理地形伤害/视野。

**结论**：八项能力已进入同一 Runtime 总线，P1–P8 的代码边界不再各自为政；不等于 P6/P7/P9/P10 完成。


## 主动弹体防御（首版已接入）

- Runtime 仅接收显式 `interceptionProviders` 配置并转交 BattleSim；不从飞船或 GuardShip 自动合成 Provider。
- Provider 必须声明稳定身份、宿主飞船、范围、正整数 responseBTU、charge 和每窗口容量；可声明是否要求 LOS 与优先级。
- 同一 Impact 批次的弹体推进完成后才收集威胁。合格威胁必须是敌方、仍在飞行、未到 Impact deadline，并处于 Provider 半径/LOS 包络内。
- 反应作为独立 `interception.resolve` 事件排程。完成时重新验证 Provider 激活状态、宿主飞船状态、弹体存活、敌对关系、deadline、范围与 LOS。只有成功移除弹体时才扣 charge；完成时间等于或晚于 Impact BTU 时不拦截。
- 多 Provider 按 priority 降序、providerId 升序预留不同威胁；Provider 响应失败不会将其预留威胁静默转交低优先级 Provider。单 Provider 内按 impactBTU 升序、damage+shieldDamage 降序、projectileId 升序仲裁；每 Provider 同时最多一个待处理窗口。
- `projectile.intercepted` 与 `interception.unavailable` 只投影给 Provider 所属团队，Read Model 不包含 hostile ownerId 或 projectileId。该反应是终端叶节点，不会递归触发新的反应。
- 已添加无威胁不扣费、多威胁容量、同刻输入顺序不变、Provider 失效不替补、响应超时和阵营日志脱敏测试；尚未执行。
- 当前限制：不支持手动暂停/选择，不声明隐式能量或弹药成本，不包含随机拦截率。


## 制导弹体（首版已接入）

- Weapon schema 增加显式 `guidanceMode`：`direct`（默认）或 `homing`；可设置非负 `guidanceRange`，缺省使用武器射程。未知模式和负制导范围拒绝。
- 制导弹发射时锁定目标身份，按初始距离与既定 `projectileBTU` 计算每 BTU 飞行速度；飞行中每个 Impact 推进前读取 Movement 阶段已提交的目标当前位置，并在范围与 LOS 允许时调整速度方向。
- 目标被摧毁、超出制导范围或失去 LOS 时，弹体只记录一次 `projectile.lock-lost`，转为终端失锁状态；保留最后已知方向和位置，之后不自动重获目标锁定，继续按原速度飞行。
- 失锁后若仍恰好抵达最后锁定位置且目标仍在那里，仍可命中；否则按目标移动/目标摧毁/弹体未抵达的原因脱靶。制导弹不会因锁定失败而被自动删除。
- 直射弹沿用原有固定端点插值，不受制导字段影响。主动防御仍在同一 BTU 弹体推进批次后收集威胁，因此会观察到该 BTU 最新制导位置。
- 当前首版不支持重新捕获、变更目标、曲线自定义参数、不同加速度模型或动态延长 Impact deadline；弹体速度与 Impact BTU 在发射时固定。
