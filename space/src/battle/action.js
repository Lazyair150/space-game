/* ==========================================================================
   Battle Runtime P3：行动生命周期内核

   本模块只实现“行动状态机 + 类型化阶段”，不实现移动、武器、技能、资源
   预留、冲突仲裁或 V3 Tick。行动不拥有全局时间，只向 Runtime 暴露阶段
   与阶段事件描述；何时调度由上层决定。

   刻意不做的事：
   - 不提供默认阶段名或默认时长；
   - 不自动推进 BTU；
   - 不把 Blocked 塞进行动状态（Blocked 属于 P4 的资源/依赖协议）；
   - 不把“阶段完成”自动等同于“行动完成”。
   ========================================================================== */

export class BattleActionError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'BattleActionError';
    this.code = code;
  }
}

export const ACTION_STATE = Object.freeze({
  Planned: 'Planned',
  Locked: 'Locked',
  Admitted: 'Admitted',
  Executing: 'Executing',
  Completed: 'Completed',
  Interrupted: 'Interrupted',
  Failed: 'Failed',
  Cancelled: 'Cancelled'
});

export const PHASE_STATE = Object.freeze({
  Pending: 'Pending',
  Active: 'Active',
  Completed: 'Completed'
});

const TERMINAL_STATES = new Set([
  ACTION_STATE.Completed,
  ACTION_STATE.Interrupted,
  ACTION_STATE.Failed,
  ACTION_STATE.Cancelled
]);

function cloneValue(value) {
  if (Array.isArray(value)) return value.map(cloneValue);
  if (value && typeof value === 'object') {
    const out = {};
    for (const key of Object.keys(value)) out[key] = cloneValue(value[key]);
    return out;
  }
  return value;
}

function freezeValue(value) {
  if (Array.isArray(value)) {
    for (const item of value) freezeValue(item);
    return Object.freeze(value);
  }
  if (value && typeof value === 'object') {
    for (const key of Object.keys(value)) freezeValue(value[key]);
    return Object.freeze(value);
  }
  return value;
}

/**
 * 创建行动定义。阶段必须显式给出；没有默认阶段。
 *
 * @param {{
 *   id: string,
 *   ownerId: string,
 *   type: string,
 *   phases: Array<{ name: string, payload?: unknown }>
 * }} input
 */
export function createActionDefinition(input) {
  if (!input || typeof input !== 'object') {
    throw new BattleActionError('INVALID_DEFINITION', '行动定义必须是对象。');
  }

  const { id, ownerId, type, phases } = input;
  if (typeof id !== 'string' || id.length === 0) {
    throw new BattleActionError('INVALID_DEFINITION', '行动 id 必须是非空字符串。');
  }
  if (typeof ownerId !== 'string' || ownerId.length === 0) {
    throw new BattleActionError('INVALID_DEFINITION', 'ownerId 必须是非空字符串。');
  }
  if (typeof type !== 'string' || type.length === 0) {
    throw new BattleActionError('INVALID_DEFINITION', '行动 type 必须是非空字符串。');
  }
  if (!Array.isArray(phases) || phases.length === 0) {
    throw new BattleActionError('INVALID_DEFINITION', 'phases 必须是非空数组。');
  }

  const normalizedPhases = [];
  const names = new Set();
  for (const phase of phases) {
    if (!phase || typeof phase !== 'object') {
      throw new BattleActionError('INVALID_DEFINITION', '每个阶段必须是对象。');
    }
    const { name, payload = null } = phase;
    if (typeof name !== 'string' || name.length === 0) {
      throw new BattleActionError('INVALID_DEFINITION', '阶段 name 必须是非空字符串。');
    }
    if (names.has(name)) {
      throw new BattleActionError('INVALID_DEFINITION', `阶段重复：${name}`);
    }
    names.add(name);
    normalizedPhases.push(
      Object.freeze({
        name,
        payload: freezeValue(cloneValue(payload))
      })
    );
  }

  return Object.freeze({
    id,
    ownerId,
    type,
    phases: Object.freeze(normalizedPhases)
  });
}

export class BattleAction {
  constructor(definition) {
    this.definition = definition;
    this._state = ACTION_STATE.Planned;
    this._phaseIndex = 0;
    this._phaseStates = definition.phases.map(() => PHASE_STATE.Pending);
    this._reason = null;
    this._started = false;
  }

  get id() {
    return this.definition.id;
  }

  get ownerId() {
    return this.definition.ownerId;
  }

  get type() {
    return this.definition.type;
  }

  get state() {
    return this._state;
  }

  get phaseIndex() {
    return this._phaseIndex;
  }

  get reason() {
    return this._reason;
  }

  get finished() {
    return TERMINAL_STATES.has(this._state);
  }

  phaseState(index) {
    if (!Number.isInteger(index) || index < 0 || index >= this._phaseStates.length) {
      throw new BattleActionError('INVALID_PHASE_INDEX', `阶段索引越界：${index}`);
    }
    return this._phaseStates[index];
  }

  lock() {
    this._requireState(ACTION_STATE.Planned, 'lock');
    this._state = ACTION_STATE.Locked;
    return this;
  }

  admit() {
    this._requireState(ACTION_STATE.Locked, 'admit');
    this._state = ACTION_STATE.Admitted;
    return this;
  }

  begin() {
    this._requireState(ACTION_STATE.Admitted, 'begin');
    this._state = ACTION_STATE.Executing;
    this._started = true;
    this._phaseStates[this._phaseIndex] = PHASE_STATE.Active;
    return this;
  }

  completePhase() {
    this._requireState(ACTION_STATE.Executing, 'completePhase');
    if (this._phaseStates[this._phaseIndex] !== PHASE_STATE.Active) {
      throw new BattleActionError('PHASE_NOT_ACTIVE', '当前阶段尚未开始。');
    }
    this._phaseStates[this._phaseIndex] = PHASE_STATE.Completed;
    return this;
  }

  nextPhase() {
    this._requireState(ACTION_STATE.Executing, 'nextPhase');
    if (this._phaseStates[this._phaseIndex] !== PHASE_STATE.Completed) {
      throw new BattleActionError('PHASE_NOT_COMPLETED', '当前阶段尚未完成，不能进入下一阶段。');
    }
    if (this._phaseIndex >= this._phaseStates.length - 1) {
      throw new BattleActionError('NO_MORE_PHASES', '没有下一阶段；请调用 complete()。');
    }
    this._phaseIndex += 1;
    this._phaseStates[this._phaseIndex] = PHASE_STATE.Active;
    return this;
  }

  complete() {
    this._requireState(ACTION_STATE.Executing, 'complete');
    if (this._phaseStates.some(state => state !== PHASE_STATE.Completed)) {
      throw new BattleActionError('PHASES_INCOMPLETE', '仍有阶段未完成，不能完成行动。');
    }
    this._state = ACTION_STATE.Completed;
    return this;
  }

  interrupt(reason) {
    this._requireNotFinished('interrupt');
    if (this._state === ACTION_STATE.Planned) {
      throw new BattleActionError('INVALID_TRANSITION', 'Planned 行动不能直接 Interrupted；请 Cancelled。');
    }
    const normalizedReason = normalizeReason(reason);
    this._state = ACTION_STATE.Interrupted;
    this._reason = normalizedReason;
    return this;
  }

  fail(reason) {
    this._requireNotFinished('fail');
    if (this._state === ACTION_STATE.Planned) {
      throw new BattleActionError('INVALID_TRANSITION', 'Planned 行动不能直接 Failed；请 Cancelled。');
    }
    const normalizedReason = normalizeReason(reason);
    this._state = ACTION_STATE.Failed;
    this._reason = normalizedReason;
    return this;
  }

  cancel(reason) {
    if (this._state !== ACTION_STATE.Planned && this._state !== ACTION_STATE.Locked) {
      throw new BattleActionError(
        'ACTION_ALREADY_STARTED',
        `行动 ${this.id} 已进入 ${this._state}，不能免费取消。`
      );
    }
    const normalizedReason = normalizeReason(reason);
    this._state = ACTION_STATE.Cancelled;
    this._reason = normalizedReason;
    return this;
  }

  /**
   * 返回当前阶段的确定性事件描述；不调度、不推进时间。
   * 上层可用 stableKey 把它写入 P1 时间线。
   */
  phaseEventDescriptor(kind) {
    if (kind !== 'started' && kind !== 'completed') {
      throw new BattleActionError('INVALID_EVENT_KIND', '阶段事件只能是 started/completed。');
    }
    if (this._state !== ACTION_STATE.Executing) {
      throw new BattleActionError('ACTION_NOT_EXECUTING', '只有 Executing 行动能产生阶段事件。');
    }
    const phase = this.definition.phases[this._phaseIndex];
    return Object.freeze({
      type: 'ACTION_PHASE',
      actionId: this.id,
      ownerId: this.ownerId,
      phaseIndex: this._phaseIndex,
      phaseName: phase.name,
      event: kind,
      stableKey: `${this.id}:phase:${this._phaseIndex}:${kind}`,
      payload: phase.payload
    });
  }

  snapshot() {
    return freezeValue({
      id: this.id,
      ownerId: this.ownerId,
      type: this.type,
      state: this._state,
      phaseIndex: this._phaseIndex,
      phaseStates: [...this._phaseStates],
      phaseNames: this.definition.phases.map(phase => phase.name),
      reason: this._reason
    });
  }

  _requireState(expected, operation) {
    if (this._state !== expected) {
      throw new BattleActionError(
        'INVALID_TRANSITION',
        `${operation} 需要 ${expected}，当前是 ${this._state}。`
      );
    }
  }

  _requireNotFinished(operation) {
    if (TERMINAL_STATES.has(this._state)) {
      throw new BattleActionError(
        'ACTION_FINISHED',
        `${operation} 不能在终态 ${this._state} 上执行。`
      );
    }
  }
}

export class BattleActionRegistry {
  constructor() {
    this._actions = new Map();
  }

  create(definitionInput) {
    const definition = createActionDefinition(definitionInput);
    if (this._actions.has(definition.id)) {
      throw new BattleActionError('ACTION_DUPLICATE', `行动 id 重复：${definition.id}`);
    }
    const action = new BattleAction(definition);
    this._actions.set(definition.id, action);
    return action;
  }

  get(id) {
    const action = this._actions.get(id);
    if (!action) throw new BattleActionError('UNKNOWN_ACTION', `未知行动：${id}`);
    return action;
  }

  has(id) {
    return this._actions.has(id);
  }

  get size() {
    return this._actions.size;
  }

  snapshot() {
    return freezeValue([...this._actions.values()].map(action => action.snapshot()));
  }
}

function normalizeReason(reason) {
  if (reason === undefined || reason === null) return null;
  if (typeof reason !== 'string' || reason.length === 0) {
    throw new BattleActionError('INVALID_REASON', 'reason 必须是非空字符串或省略。');
  }
  return reason;
}
