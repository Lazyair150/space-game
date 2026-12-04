# Space 战前装配与 V3 语义映射

状态：**骨架已实现，不代表战前装配/语义层完成，也不代表 Gate 通过。**  
日期：2026-12-04

## 1. 两个独立维度

V3 的液性与形状不能被解释成同一维度：

| V3 概念 | Space 语义 | 约束 |
|---|---|---|
| 液性 `yin` / `yang` | 阴性/阳性驱动介质 | 互斥身份与兼容约束；不是正负、善恶、元素克制 |
| Jar 形状 `圆/方/长/三角` | 元素能量种类（火/雷/冰/风等） | 形状是资源类型，不是技能类别 |
| World | 飞船内部资源转化世界 | 运行时状态归 V3 |
| Workbench/Slot | 飞船可装配的内部组件/位置 | 构筑层声明配置；运行层由 V3 管理 |
| Order | 技能的资源交付需求 | 订单完成不等于技能已释放 |
| Order Result | 可被 Space 消费的交付/失败结果 | 通过 Inbox 幂等结算 |

代码中的稳定键使用 `yin`/`yang`，到 V3 Web 请求时转换为 `阴`/`阳`。

## 2. 战前装配模型

代码：`space/src/battle/ship-assembly.js`  
测试：`space/tests/battle-ship-assembly.test.mjs`（9 个用例）

实现：

- `createShipBlueprint`：飞船身份、版本、驱动介质、槽位、基础能力；
- `createComponentDefinition`：组件定义、槽位类型、能力提供项；
- `createComponentInstance`：组件实例、槽位、状态；
- `assembleShip` / `ShipAssembly`：
  - 槽位类型匹配；
  - 一个槽位最多一个组件实例；
  - 未知槽位/组件拒绝；
  - 重复槽位/组件定义/实例拒绝；
  - 派生能力 Profile（available/degraded/unavailable）；
  - 快照冻结。

边界：

- 这是**战前配置**，不是战斗中的损伤权威；
- 组件状态当前是静态枚举，尚未接入运行时损伤/改装；
- 能力 Profile 只按“有完整/受损/摧毁提供者”计算，尚未实现参数级降级、依赖图增量重算、备用提供者选择；
- 还没有接入 V3 World 初始化或真实 Workbench 配置。

## 3. V3 语义映射

代码：`space/src/battle/v3-mapping.js`  
测试：`space/tests/battle-v3-mapping.test.mjs`（7 个用例）

实现：

- `createV3SemanticMapping({ shapeElements, liquidDrivers })`：
  - 四个 V3 形状必须全部映射；
  - 阴/阳两个驱动介质必须全部映射；
  - 元素不得重复映射到多个形状（避免反向查询歧义）。
- `shapeForElement` / `elementForShape` / `driverForLiquid`；
- `toV3OrderConfig({ type, requirements, driverLiquid, mapping })`：
  - 把 Space 技能的元素需求映射为 V3 `OrderConfigDto`；
  - 统一使用飞船驱动介质作为 demand 的液体；
  - 重复 `(shape, liquid)` 拒绝；
  - 不做隐式 cost 数字换算。
- `describeShipSemantics({ blueprint, mapping })`：输出飞船驱动介质与槽位语义。

示例：

```js
toV3OrderConfig({
  type: 'A',
  driverLiquid: 'yang',
  mapping,
  requirements: [
    { element: '火', count: 2 },
    { element: '雷', count: 1 },
  ],
});
// => { type:'A', demand:[
//   { shape:'圆', liquid:'阳', count:2 },
//   { shape:'方', liquid:'阳', count:1 }
// ] }
```

## 4. 尚未实现

- 战前装配 UI / 技能库选择 / A-B 区配置；
- 组件参数级能力降级、依赖图、备用提供者切换；
- 飞船型号、槽位兼容性、内容版本迁移；
- 技能定义 → `OrderRequirement` 的完整内容模型；
- 战前装配 → V3 WorldConfig 的完整构建（工作台/资源区/初始 Jar/容量）；
- 技能释放行动、目标验证、效果结算；
- 与 `V3Adapter` 的战斗循环接线；
- P6 武器/弹体、P7 防御、P9 存档/回放、P10 UI。

## 5. 下一步

1. 用装配配置生成 V3 `WorldConfigDto`（含工作台、初始资源、容量）；
2. 把技能定义拆成 `orderRequirement + tacticalEffect + contentMeta`；
3. 用 `toV3OrderConfig` 接入 Adapter 的 `order.create`；
4. 再接 P6/P7 与技能释放；
5. 最后做存档/回放与 UI。

本文件只记录当前代码与测试证据，不宣称完成。
