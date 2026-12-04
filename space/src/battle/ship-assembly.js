/**
 * Pre-battle ship assembly.
 *
 * This module owns only the stable configuration: hull slots, component
 * definitions, installed component instances and derived capability
 * provisions. It does not own V3 runtime state or battle-time damage.
 */

export const SHIP_SLOT_KIND = Object.freeze({
  WORKBENCH: 'workbench',
  REACTOR: 'reactor',
  PROPULSION: 'propulsion',
  SENSOR: 'sensor',
  WEAPON: 'weapon',
  UTILITY: 'utility',
});

export const COMPONENT_STATE = Object.freeze({
  INTACT: 'intact',
  DAMAGED: 'damaged',
  DESTROYED: 'destroyed',
});

export const SHIP_ASSEMBLY_REASON = Object.freeze({
  INVALID_BLUEPRINT: 'INVALID_BLUEPRINT',
  INVALID_COMPONENT: 'INVALID_COMPONENT',
  INVALID_INSTALLATION: 'INVALID_INSTALLATION',
  UNKNOWN_SLOT: 'UNKNOWN_SLOT',
  UNKNOWN_COMPONENT: 'UNKNOWN_COMPONENT',
  SLOT_MISMATCH: 'SLOT_MISMATCH',
  SLOT_OCCUPIED: 'SLOT_OCCUPIED',
  DUPLICATE_INSTANCE: 'DUPLICATE_INSTANCE',
  DUPLICATE_SLOT: 'DUPLICATE_SLOT',
  DUPLICATE_COMPONENT: 'DUPLICATE_COMPONENT',
  INVALID_STATE: 'INVALID_STATE',
});

export class ShipAssemblyError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = 'ShipAssemblyError';
    this.code = code;
    this.details = details;
  }
}

function requireId(value, field) {
  if (typeof value !== 'string' || value.trim() === '') {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `${field} 必须是非空字符串。`, { field });
  }
  return value;
}

function clone(value) {
  return value === undefined ? undefined : structuredClone(value);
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

function isPlainObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

export function createComponentDefinition({
  id,
  revision = 1,
  slotKind,
  capabilities = [],
  tags = [],
} = {}) {
  requireId(id, 'component id');
  requireId(slotKind, 'slotKind');
  if (!Number.isInteger(revision) || revision <= 0) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'revision 必须是正整数。', { id });
  }
  if (!Object.values(SHIP_SLOT_KIND).includes(slotKind)) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, `未知槽位类型：${slotKind}`, { id });
  }
  if (!Array.isArray(capabilities)) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'capabilities 必须是数组。', { id });
  }
  const seen = new Set();
  const normalizedCapabilities = capabilities.map((provision) => {
    if (!isPlainObject(provision)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, '能力提供项必须是对象。', { id });
    }
    requireId(provision.capability, 'capability');
    if (seen.has(provision.capability)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_COMPONENT, `组件 ${id} 重复提供能力 ${provision.capability}。`, {
        id,
        capability: provision.capability,
      });
    }
    seen.add(provision.capability);
    return deepFreeze({ capability: provision.capability, parameters: clone(provision.parameters ?? {}) });
  });
  return deepFreeze({
    id,
    revision,
    slotKind,
    capabilities: normalizedCapabilities,
    tags: [...tags],
  });
}

export function createShipBlueprint({
  id,
  revision = 1,
  driverLiquid,
  slots = [],
  baseCapabilities = [],
} = {}) {
  requireId(id, 'blueprint id');
  if (!['yin', 'yang'].includes(driverLiquid)) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'driverLiquid 必须是 yin 或 yang。', { id });
  }
  if (!Number.isInteger(revision) || revision <= 0) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'revision 必须是正整数。', { id });
  }
  const slotIds = new Set();
  const normalizedSlots = slots.map((slot) => {
    if (!isPlainObject(slot)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'slot 必须是对象。', { id });
    }
    requireId(slot.slotId, 'slotId');
    if (slotIds.has(slot.slotId)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_SLOT, `槽位重复：${slot.slotId}`, { slotId: slot.slotId });
    }
    slotIds.add(slot.slotId);
    if (!Object.values(SHIP_SLOT_KIND).includes(slot.kind)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `未知槽位类型：${slot.kind}`, { slotId: slot.slotId });
    }
    const accepts = slot.accepts ?? [slot.kind];
    if (!Array.isArray(accepts) || accepts.length === 0 || !accepts.every((kind) => Object.values(SHIP_SLOT_KIND).includes(kind))) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `槽位 ${slot.slotId} 的 accepts 非法。`, { slotId: slot.slotId });
    }
    return deepFreeze({ slotId: slot.slotId, kind: slot.kind, accepts });
  });
  return deepFreeze({
    id,
    revision,
    driverLiquid,
    slots: normalizedSlots,
    baseCapabilities: baseCapabilities.map((provision) => {
      requireId(provision.capability, 'capability');
      return deepFreeze({ capability: provision.capability, parameters: clone(provision.parameters ?? {}) });
    }),
  });
}

export function createComponentInstance({ instanceId, definitionId, slotId, state = COMPONENT_STATE.INTACT } = {}) {
  requireId(instanceId, 'instanceId');
  requireId(definitionId, 'definitionId');
  requireId(slotId, 'slotId');
  if (!Object.values(COMPONENT_STATE).includes(state)) {
    throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_STATE, `未知组件状态：${state}`, { instanceId });
  }
  return deepFreeze({ instanceId, definitionId, slotId, state });
}

export class ShipAssembly {
  constructor({ blueprint, definitions, installations = [] }) {
    this.blueprint = blueprint;
    if (!Array.isArray(definitions) || definitions.length === 0) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'definitions 不能为空。');
    }
    this.definitions = new Map();
    for (const definition of definitions) {
      if (this.definitions.has(definition.id)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_COMPONENT, `组件定义重复：${definition.id}`, {
          definitionId: definition.id,
        });
      }
      this.definitions.set(definition.id, definition);
    }

    this.slots = new Map(blueprint.slots.map((slot) => [slot.slotId, slot]));
    this.instances = new Map();
    this.bySlot = new Map();
    for (const installation of installations) {
      this._install(installation);
    }
  }

  _install(installation) {
    const instance = createComponentInstance(installation);
    if (this.instances.has(instance.instanceId)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_INSTANCE, `组件实例重复：${instance.instanceId}`, {
        instanceId: instance.instanceId,
      });
    }
    const slot = this.slots.get(instance.slotId);
    if (!slot) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.UNKNOWN_SLOT, `未知槽位：${instance.slotId}`, { slotId: instance.slotId });
    }
    const definition = this.definitions.get(instance.definitionId);
    if (!definition) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.UNKNOWN_COMPONENT, `未知组件定义：${instance.definitionId}`, {
        definitionId: instance.definitionId,
      });
    }
    if (!slot.accepts.includes(definition.slotKind)) {
      throw new ShipAssemblyError(
        SHIP_ASSEMBLY_REASON.SLOT_MISMATCH,
        `组件 ${definition.id} 不能安装到槽位 ${slot.slotId}（需要 ${slot.accepts.join('/')}，实际 ${definition.slotKind}）。`,
        { slotId: slot.slotId, definitionId: definition.id },
      );
    }
    if (this.bySlot.has(slot.slotId)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.SLOT_OCCUPIED, `槽位 ${slot.slotId} 已被占用。`, {
        slotId: slot.slotId,
      });
    }
    this.instances.set(instance.instanceId, { ...instance, definition });
    this.bySlot.set(slot.slotId, instance.instanceId);
  }

  capabilities() {
    const providers = new Map();
    const add = (capability, parameters, source, state) => {
      if (!providers.has(capability)) providers.set(capability, []);
      providers.get(capability).push({ parameters: clone(parameters), source, state });
    };

    for (const provision of this.blueprint.baseCapabilities) {
      add(provision.capability, provision.parameters, { kind: 'ship', id: this.blueprint.id }, 'intact');
    }
    for (const instance of this.instances.values()) {
      for (const provision of instance.definition.capabilities) {
        add(provision.capability, provision.parameters, { kind: 'component', id: instance.instanceId, definitionId: instance.definitionId }, instance.state);
      }
    }

    const result = [];
    for (const [capability, entries] of providers) {
      const intact = entries.filter((entry) => entry.state === COMPONENT_STATE.INTACT);
      const damaged = entries.filter((entry) => entry.state === COMPONENT_STATE.DAMAGED);
      const status = intact.length > 0 ? 'available' : damaged.length > 0 ? 'degraded' : 'unavailable';
      result.push(
        deepFreeze({
          capability,
          status,
          providers: entries.map((entry) => ({
            source: entry.source,
            state: entry.state,
            parameters: entry.parameters,
          })),
        }),
      );
    }
    result.sort((left, right) => left.capability.localeCompare(right.capability));
    return deepFreeze(result);
  }

  capability(name) {
    return this.capabilities().find((profile) => profile.capability === name);
  }

  snapshot() {
    return deepFreeze({
      blueprintId: this.blueprint.id,
      blueprintRevision: this.blueprint.revision,
      driverLiquid: this.blueprint.driverLiquid,
      slots: this.blueprint.slots.map((slot) => ({ ...slot })),
      instances: Array.from(this.instances.values(), (instance) => ({
        instanceId: instance.instanceId,
        definitionId: instance.definitionId,
        slotId: instance.slotId,
        state: instance.state,
      })),
      capabilities: this.capabilities(),
    });
  }
}

export function assembleShip({ blueprint, definitions, installations = [] } = {}) {
  return new ShipAssembly({ blueprint, definitions, installations });
}
