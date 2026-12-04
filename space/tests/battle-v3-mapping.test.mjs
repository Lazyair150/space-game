import assert from 'node:assert/strict';
import test from 'node:test';
import {
  V3_MAPPING_REASON,
  V3MappingError,
  createV3SemanticMapping,
  describeShipSemantics,
  driverForLiquid,
  elementForShape,
  shapeForElement,
  toV3OrderConfig,
} from '../src/battle/v3-mapping.js';
import { createShipBlueprint, SHIP_SLOT_KIND } from '../src/battle/ship-assembly.js';

const mapping = () =>
  createV3SemanticMapping({
    shapeElements: { 圆: '火', 方: '雷', 长: '冰', 三角: '风' },
    liquidDrivers: { yin: '阴性介质', yang: '阳性介质' },
  });

const assertCode = (fn, code) => {
  assert.throws(fn, (error) => error instanceof V3MappingError && error.code === code);
};

test('形状映射到元素，液性映射到驱动介质', () => {
  const m = mapping();
  assert.equal(elementForShape(m, '圆'), '火');
  assert.equal(shapeForElement(m, '雷'), '方');
  assert.equal(driverForLiquid(m, 'yang'), '阳性介质');
});

test('必须提供四形状与双液性的完整映射', () => {
  assertCode(
    () => createV3SemanticMapping({ shapeElements: { 圆: '火' }, liquidDrivers: { yin: '阴', yang: '阳' } }),
    V3_MAPPING_REASON.INVALID_MAPPING,
  );
  assertCode(
    () =>
      createV3SemanticMapping({
        shapeElements: { 圆: '火', 方: '雷', 长: '冰', 三角: '风' },
        liquidDrivers: { yin: '阴' },
      }),
    V3_MAPPING_REASON.INVALID_MAPPING,
  );
});

test('未知元素与重复元素映射被拒绝', () => {
  const m = mapping();
  assertCode(() => shapeForElement(m, '水'), V3_MAPPING_REASON.UNKNOWN_ELEMENT);
  assertCode(
    () =>
      createV3SemanticMapping({
        shapeElements: { 圆: '火', 方: '火', 长: '冰', 三角: '风' },
        liquidDrivers: { yin: '阴', yang: '阳' },
      }),
    V3_MAPPING_REASON.DUPLICATE_SHAPE,
  );
});

test('技能需求映射为 V3 订单配置', () => {
  const config = toV3OrderConfig({
    type: 'A',
    driverLiquid: 'yang',
    mapping: mapping(),
    requirements: [
      { element: '火', count: 2 },
      { element: '雷', count: 1 },
    ],
  });
  assert.deepEqual(config, {
    type: 'A',
    demand: [
      { shape: '圆', liquid: '阳', count: 2 },
      { shape: '方', liquid: '阳', count: 1 },
    ],
  });
});

test('需求重复、空需求与非法数量被拒绝', () => {
  const m = mapping();
  assertCode(
    () =>
      toV3OrderConfig({
        type: 'A',
        driverLiquid: 'yang',
        mapping: m,
        requirements: [{ element: '火', count: 1 }, { element: '火', count: 2 }],
      }),
    V3_MAPPING_REASON.INVALID_ORDER,
  );
  assertCode(() => toV3OrderConfig({ type: 'A', driverLiquid: 'yang', mapping: m, requirements: [] }), V3_MAPPING_REASON.INVALID_ORDER);
  assertCode(
    () => toV3OrderConfig({ type: 'A', driverLiquid: 'yang', mapping: m, requirements: [{ element: '火', count: 0 }] }),
    V3_MAPPING_REASON.INVALID_ORDER,
  );
});

test('飞船语义描述保留驱动介质与槽位', () => {
  const ship = createShipBlueprint({
    id: 'ship-1',
    driverLiquid: 'yin',
    slots: [{ slotId: 'w1', kind: SHIP_SLOT_KIND.WORKBENCH }],
  });
  const description = describeShipSemantics({ blueprint: ship, mapping: mapping() });
  assert.equal(description.driverMedium, '阴性介质');
  assert.deepEqual(description.slots, [{ slotId: 'w1', kind: 'workbench', accepts: ['workbench'] }]);
});

test('映射快照冻结且不可修改', () => {
  const m = mapping();
  assert.equal(Object.isFrozen(m), true);
  assert.equal(Object.isFrozen(m.shapeElements), true);
  assert.throws(() => {
    m.shapeElements.圆 = '水';
  }, TypeError);
});
