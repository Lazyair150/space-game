import assert from 'node:assert/strict';
import test from 'node:test';
import {
  COMPONENT_STATE,
  SHIP_ASSEMBLY_REASON,
  SHIP_SLOT_KIND,
  ShipAssemblyError,
  assembleShip,
  createComponentDefinition,
  createComponentInstance,
  createShipBlueprint,
} from '../src/battle/ship-assembly.js';

const assertCode = (fn, code) => {
  assert.throws(fn, (error) => error instanceof ShipAssemblyError && error.code === code);
};

function fixture() {
  const blueprint = createShipBlueprint({
    id: 'ship-1',
    driverLiquid: 'yang',
    slots: [
      { slotId: 'w1', kind: SHIP_SLOT_KIND.WORKBENCH },
      { slotId: 'r1', kind: SHIP_SLOT_KIND.REACTOR },
      { slotId: 'p1', kind: SHIP_SLOT_KIND.PROPULSION },
    ],
    baseCapabilities: [{ capability: 'life-support' }],
  });
  const definitions = [
    createComponentDefinition({
      id: 'bench-a',
      slotKind: SHIP_SLOT_KIND.WORKBENCH,
      capabilities: [{ capability: 'fabrication', parameters: { tier: 1 } }],
    }),
    createComponentDefinition({
      id: 'reactor-a',
      slotKind: SHIP_SLOT_KIND.REACTOR,
      capabilities: [{ capability: 'power', parameters: { output: 3 } }],
    }),
    createComponentDefinition({
      id: 'thruster-a',
      slotKind: SHIP_SLOT_KIND.PROPULSION,
      capabilities: [{ capability: 'mobility', parameters: { speed: 2 } }],
    }),
  ];
  return { blueprint, definitions };
}

test('按槽位安装组件并派生能力', () => {
  const { blueprint, definitions } = fixture();
  const ship = assembleShip({
    blueprint,
    definitions,
    installations: [
      { instanceId: 'c1', definitionId: 'bench-a', slotId: 'w1' },
      { instanceId: 'c2', definitionId: 'reactor-a', slotId: 'r1' },
      { instanceId: 'c3', definitionId: 'thruster-a', slotId: 'p1' },
    ],
  });
  const caps = ship.capabilities();
  assert.deepEqual(
    caps.map((cap) => cap.capability),
    ['fabrication', 'life-support', 'mobility', 'power'],
  );
  assert.equal(caps.find((cap) => cap.capability === 'power').status, 'available');
  assert.equal(caps.find((cap) => cap.capability === 'power').providers[0].parameters.output, 3);
});

test('槽位类型不匹配被拒绝', () => {
  const { blueprint, definitions } = fixture();
  assertCode(
    () =>
      assembleShip({
        blueprint,
        definitions,
        installations: [{ instanceId: 'c1', definitionId: 'reactor-a', slotId: 'w1' }],
      }),
    SHIP_ASSEMBLY_REASON.SLOT_MISMATCH,
  );
});

test('同一槽位不能重复安装', () => {
  const { blueprint, definitions } = fixture();
  assertCode(
    () =>
      assembleShip({
        blueprint,
        definitions,
        installations: [
          { instanceId: 'c1', definitionId: 'bench-a', slotId: 'w1' },
          { instanceId: 'c2', definitionId: 'bench-a', slotId: 'w1' },
        ],
      }),
    SHIP_ASSEMBLY_REASON.SLOT_OCCUPIED,
  );
});

test('未知组件定义与未知槽位被拒绝', () => {
  const { blueprint, definitions } = fixture();
  assertCode(
    () => assembleShip({ blueprint, definitions, installations: [{ instanceId: 'c1', definitionId: 'nope', slotId: 'w1' }] }),
    SHIP_ASSEMBLY_REASON.UNKNOWN_COMPONENT,
  );
  assertCode(
    () => assembleShip({ blueprint, definitions, installations: [{ instanceId: 'c1', definitionId: 'bench-a', slotId: 'nope' }] }),
    SHIP_ASSEMBLY_REASON.UNKNOWN_SLOT,
  );
});

test('损坏组件使能力降级，摧毁组件使能力不可用', () => {
  const { blueprint, definitions } = fixture();
  const ship = assembleShip({
    blueprint,
    definitions,
    installations: [
      { instanceId: 'c1', definitionId: 'reactor-a', slotId: 'r1', state: COMPONENT_STATE.DAMAGED },
    ],
  });
  assert.equal(ship.capability('power').status, 'degraded');

  const broken = assembleShip({
    blueprint,
    definitions,
    installations: [
      { instanceId: 'c1', definitionId: 'reactor-a', slotId: 'r1', state: COMPONENT_STATE.DESTROYED },
    ],
  });
  assert.equal(broken.capability('power').status, 'unavailable');
});

test('多个提供者可组合，冗余提供者保留来源', () => {
  const blueprint = createShipBlueprint({
    id: 'ship-2',
    driverLiquid: 'yin',
    slots: [
      { slotId: 'r1', kind: SHIP_SLOT_KIND.REACTOR },
      { slotId: 'r2', kind: SHIP_SLOT_KIND.REACTOR },
    ],
  });
  const definitions = [
    createComponentDefinition({ id: 'r1', slotKind: SHIP_SLOT_KIND.REACTOR, capabilities: [{ capability: 'power' }] }),
    createComponentDefinition({ id: 'r2', slotKind: SHIP_SLOT_KIND.REACTOR, capabilities: [{ capability: 'power' }] }),
  ];
  const ship = assembleShip({
    blueprint,
    definitions,
    installations: [
      { instanceId: 'a', definitionId: 'r1', slotId: 'r1' },
      { instanceId: 'b', definitionId: 'r2', slotId: 'r2' },
    ],
  });
  assert.equal(ship.capabilities().find((cap) => cap.capability === 'power').providers.length, 2);
});

test('重复组件定义与重复实例被拒绝', () => {
  const { blueprint, definitions } = fixture();
  assertCode(
    () =>
      assembleShip({
        blueprint,
        definitions: [...definitions, definitions[0]],
        installations: [],
      }),
    SHIP_ASSEMBLY_REASON.DUPLICATE_COMPONENT,
  );
  assertCode(
    () =>
      assembleShip({
        blueprint,
        definitions,
        installations: [
          { instanceId: 'c1', definitionId: 'bench-a', slotId: 'w1' },
          { instanceId: 'c1', definitionId: 'reactor-a', slotId: 'r1' },
        ],
      }),
    SHIP_ASSEMBLY_REASON.DUPLICATE_INSTANCE,
  );
});

test('快照冻结且包含配置与能力', () => {
  const { blueprint, definitions } = fixture();
  const ship = assembleShip({
    blueprint,
    definitions,
    installations: [{ instanceId: 'c1', definitionId: 'bench-a', slotId: 'w1' }],
  });
  const snapshot = ship.snapshot();
  assert.equal(Object.isFrozen(snapshot), true);
  assert.equal(Object.isFrozen(snapshot.instances), true);
  assert.equal(snapshot.blueprintId, 'ship-1');
  assert.throws(() => snapshot.instances.push({}), TypeError);
});

test('组件定义与蓝图校验显式配置', () => {
  assertCode(
    () => createShipBlueprint({ id: 'x', driverLiquid: 'neutral', slots: [] }),
    SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT,
  );
  assertCode(
    () => createComponentDefinition({ id: 'x', slotKind: 'invalid', capabilities: [] }),
    SHIP_ASSEMBLY_REASON.INVALID_COMPONENT,
  );
  assertCode(
    () => createComponentInstance({ instanceId: 'i', definitionId: 'd', slotId: 's', state: 'broken' }),
    SHIP_ASSEMBLY_REASON.INVALID_STATE,
  );
});
