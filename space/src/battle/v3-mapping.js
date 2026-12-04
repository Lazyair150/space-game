/**
 * Space ↔ V3 semantic mapping.
 *
 * V3 Core only knows Jar shapes and liquid marks. Space content owns the
 * names: 圆/方/长/三角 → elements, 阴/阳 → drive mediums. This module is the
 * only translation table; it does not change V3 rules.
 */

export const V3_SHAPES = Object.freeze(['圆', '方', '长', '三角']);
export const V3_LIQUIDS = Object.freeze(['yin', 'yang']);
export const V3_LIQUID_MARKS = Object.freeze({ yin: '阴', yang: '阳' });

export const V3_MAPPING_REASON = Object.freeze({
  INVALID_MAPPING: 'INVALID_MAPPING',
  DUPLICATE_SHAPE: 'DUPLICATE_SHAPE',
  UNKNOWN_SHAPE: 'UNKNOWN_SHAPE',
  UNKNOWN_ELEMENT: 'UNKNOWN_ELEMENT',
  INVALID_ORDER: 'INVALID_ORDER',
});

export class V3MappingError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = 'V3MappingError';
    this.code = code;
    this.details = details;
  }
}

function isPlainObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function deepFreeze(value) {
  if (Array.isArray(value)) {
    for (const item of value) deepFreeze(item);
    return Object.freeze(value);
  }
  if (value && typeof value === 'object') {
    for (const key of Object.keys(value)) deepFreeze(value[key]);
    return Object.freeze(value);
  }
  return value;
}

function requireText(value, field) {
  if (typeof value !== 'string' || value.trim() === '') {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_MAPPING, `${field} 必须是非空字符串。`, { field });
  }
  return value;
}

export function createV3SemanticMapping({ shapeElements = {}, liquidDrivers = {} } = {}) {
  if (!isPlainObject(shapeElements) || !isPlainObject(liquidDrivers)) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_MAPPING, 'shapeElements 与 liquidDrivers 必须是对象。');
  }
  const normalizedShapes = {};
  const elementToShape = new Map();
  for (const [shape, element] of Object.entries(shapeElements)) {
    if (!V3_SHAPES.includes(shape)) {
      throw new V3MappingError(V3_MAPPING_REASON.UNKNOWN_SHAPE, `未知 V3 形状：${shape}`, { shape });
    }
    requireText(element, `shapeElements.${shape}`);
    if (elementToShape.has(element)) {
      throw new V3MappingError(V3_MAPPING_REASON.DUPLICATE_SHAPE, `元素 ${element} 被映射到多个形状。`, {
        element,
        shape,
        previous: elementToShape.get(element),
      });
    }
    elementToShape.set(element, shape);
    normalizedShapes[shape] = element;
  }
  if (Object.keys(normalizedShapes).length !== V3_SHAPES.length) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_MAPPING, '必须为四个 V3 形状全部提供元素映射。');
  }

  const normalizedDrivers = {};
  for (const [liquid, driver] of Object.entries(liquidDrivers)) {
    if (!V3_LIQUIDS.includes(liquid)) {
      throw new V3MappingError(V3_MAPPING_REASON.INVALID_MAPPING, `未知 V3 液性：${liquid}`, { liquid });
    }
    requireText(driver, `liquidDrivers.${liquid}`);
    normalizedDrivers[liquid] = driver;
  }
  if (Object.keys(normalizedDrivers).length !== V3_LIQUIDS.length) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_MAPPING, '必须同时提供阴/阳驱动介质名称。');
  }

  return deepFreeze({
    shapeElements: normalizedShapes,
    liquidDrivers: normalizedDrivers,
  });
}

export function shapeForElement(mapping, element) {
  requireText(element, 'element');
  for (const [shape, mappedElement] of Object.entries(mapping.shapeElements)) {
    if (mappedElement === element) return shape;
  }
  throw new V3MappingError(V3_MAPPING_REASON.UNKNOWN_ELEMENT, `元素 ${element} 没有映射到 V3 形状。`, { element });
}

export function elementForShape(mapping, shape) {
  const element = mapping.shapeElements[shape];
  if (!element) {
    throw new V3MappingError(V3_MAPPING_REASON.UNKNOWN_SHAPE, `形状 ${shape} 没有元素映射。`, { shape });
  }
  return element;
}

export function driverForLiquid(mapping, liquid) {
  const driver = mapping.liquidDrivers[liquid];
  if (!driver) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, `液性 ${liquid} 没有驱动介质映射。`, { liquid });
  }
  return driver;
}

/**
 * Convert Space skill requirements to a V3 order config.
 * Requirements use element names and counts; the ship's driver liquid supplies
 * the liquid mark. No implicit cost conversion is performed.
 */
export function toV3OrderConfig({ type, requirements, driverLiquid, mapping } = {}) {
  if (type !== 'A' && type !== 'B') {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, '订单 type 必须是 A 或 B。', { type });
  }
  if (!V3_LIQUIDS.includes(driverLiquid)) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, 'driverLiquid 必须是 yin 或 yang。', { driverLiquid });
  }
  const liquidMark = V3_LIQUID_MARKS[driverLiquid];
  if (!Array.isArray(requirements) || requirements.length === 0) {
    throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, 'requirements 不能为空。');
  }
  const seen = new Set();
  const demand = requirements.map((requirement) => {
    if (!isPlainObject(requirement)) {
      throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, 'requirement 必须是对象。');
    }
    const shape = requirement.shape ?? shapeForElement(mapping, requirement.element);
    if (!V3_SHAPES.includes(shape)) {
      throw new V3MappingError(V3_MAPPING_REASON.UNKNOWN_SHAPE, `未知 V3 形状：${shape}`, { shape });
    }
    if (!Number.isInteger(requirement.count) || requirement.count <= 0) {
      throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, 'count 必须是正整数。', { shape });
    }
    const key = `${shape}/${liquidMark}`;
    if (seen.has(key)) {
      throw new V3MappingError(V3_MAPPING_REASON.INVALID_ORDER, `订单需求重复：${key}`, { shape, liquid: liquidMark });
    }
    seen.add(key);
    return { shape, liquid: liquidMark, count: requirement.count };
  });
  return deepFreeze({ type, demand });
}

export function describeShipSemantics({ blueprint, mapping } = {}) {
  return deepFreeze({
    shipId: blueprint.id,
    driverLiquid: blueprint.driverLiquid,
    driverMedium: driverForLiquid(mapping, blueprint.driverLiquid),
    slots: blueprint.slots.map((slot) => ({
      slotId: slot.slotId,
      kind: slot.kind,
      accepts: [...slot.accepts],
    })),
  });
}
