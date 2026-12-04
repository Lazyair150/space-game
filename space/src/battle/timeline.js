/* ==========================================================================
   Battle Runtime P1：逻辑时间内核

   本模块只实现“可重复的时间与事件调度”，不实现移动、武器、技能、V3 Tick
   或任何战术效果。它刻意不提供默认回合长度、因果阶段表或脉冲参数：这些
   首版规则尚未冻结，必须由配置显式传入，不能在代码里猜。

   边界：
   - 只有整数 BTU，不读墙钟时间，不依赖 setTimeout / Date.now / 帧率。
   - 同一 BTU、同一 CausalPhase 的事件组成一个 ResolutionBatch。
   - 批次内按 stableKey 排序；stableKey 在待处理事件中必须唯一。
   - 事件身份（id）全局唯一，重复投递被拒绝。
   - close() 是终局屏障：关闭后不再接受新事件，但已接受事件仍可 drain。
   ========================================================================== */

export class BattleTimelineError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'BattleTimelineError';
    this.code = code;
  }
}

/**
 * 创建显式的时间配置。没有默认值，调用方必须给出首版规则。
 *
 * @param {{ roundLength: number, causalPhases: string[] }} input
 */
export function createBattleConfig(input) {
  if (!input || typeof input !== 'object') {
    throw new BattleTimelineError('INVALID_CONFIG', '时间配置必须是对象。');
  }

  const { roundLength, causalPhases } = input;

  if (!Number.isInteger(roundLength) || roundLength <= 0) {
    throw new BattleTimelineError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
  }

  if (!Array.isArray(causalPhases) || causalPhases.length === 0) {
    throw new BattleTimelineError('INVALID_CONFIG', 'causalPhases 必须是非空数组。');
  }

  const seen = new Set();
  for (const phase of causalPhases) {
    if (typeof phase !== 'string' || phase.length === 0) {
      throw new BattleTimelineError('INVALID_CONFIG', 'causalPhase 必须是非空字符串。');
    }
    if (seen.has(phase)) {
      throw new BattleTimelineError('INVALID_CONFIG', `causalPhase 重复：${phase}`);
    }
    seen.add(phase);
  }

  return Object.freeze({
    roundLength,
    causalPhases: Object.freeze([...causalPhases])
  });
}

/**
 * 创建一个待调度事件。事件在进入队列时会被复制并冻结，调用方之后修改
 * payload 不会改变已调度事件。
 *
 * @param {{
 *   id: string,
 *   btu: number,
 *   phase: string,
 *   type: string,
 *   stableKey?: string,
 *   payload?: unknown
 * }} input
 */
export function createScheduledEvent(input) {
  if (!input || typeof input !== 'object') {
    throw new BattleTimelineError('INVALID_EVENT', '事件必须是对象。');
  }

  const { id, btu, phase, type, stableKey, payload = null } = input;

  if (typeof id !== 'string' || id.length === 0) {
    throw new BattleTimelineError('INVALID_EVENT', '事件 id 必须是非空字符串。');
  }
  if (!Number.isInteger(btu) || btu < 0) {
    throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 btu 必须是非负整数。`);
  }
  if (typeof phase !== 'string' || phase.length === 0) {
    throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 phase 必须是非空字符串。`);
  }
  if (typeof type !== 'string' || type.length === 0) {
    throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 type 必须是非空字符串。`);
  }

  const key = stableKey === undefined ? id : stableKey;
  if (typeof key !== 'string' || key.length === 0) {
    throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 stableKey 必须是非空字符串。`);
  }

  return Object.freeze({
    id,
    btu,
    phase,
    type,
    stableKey: key,
    payload: freezeValue(cloneValue(payload))
  });
}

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

export class BattleTimeline {
  /**
   * @param {{ roundLength: number, causalPhases: string[] }} config
   */
  constructor(config) {
    this.config = config;
    this._phaseIndex = new Map(config.causalPhases.map((phase, index) => [phase, index]));
    this._btu = 0;
    this._lastPhaseIndex = -1;
    this._sequence = 0;
    this._events = [];
    this._ids = new Set();
    this._pendingKeys = new Set();
    this._closed = false;
  }

  get currentBTU() {
    return this._btu;
  }

  get roundIndex() {
    return Math.floor(this._btu / this.config.roundLength);
  }

  get roundStartBTU() {
    return this.roundIndex * this.config.roundLength;
  }

  get roundEndBTU() {
    return this.roundStartBTU + this.config.roundLength;
  }

  get closed() {
    return this._closed;
  }

  get pendingCount() {
    return this._events.length;
  }

  /**
   * 关闭终局屏障：不再接受新事件，但已接受事件仍可被 drain。
   */
  close() {
    this._closed = true;
  }

  /**
   * 调度单个事件。失败零副作用。
   */
  schedule(input) {
    this.scheduleBatch([input]);
  }

  /**
   * 原子调度一批事件：任何一个失败，全部不进入队列。
   */
  scheduleBatch(inputs) {
    if (!Array.isArray(inputs) || inputs.length === 0) {
      throw new BattleTimelineError('INVALID_EVENT', 'scheduleBatch 需要至少一个事件。');
    }
    if (this._closed) {
      throw new BattleTimelineError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能调度新事件。');
    }

    const prepared = [];
    const newIds = new Set();
    const newKeys = new Set();

    for (const input of inputs) {
      const event = createScheduledEvent(input);

      if (this._phaseIndex.get(event.phase) === undefined) {
        throw new BattleTimelineError(
          'UNKNOWN_PHASE',
          `事件 ${event.id} 使用未知因果阶段：${event.phase}`
        );
      }
      if (event.btu < this._btu) {
        throw new BattleTimelineError(
          'BTU_IN_PAST',
          `事件 ${event.id} 的 BTU ${event.btu} 早于当前 BTU ${this._btu}。`
        );
      }
      const phaseIndex = this._phaseIndex.get(event.phase);
      if (event.btu === this._btu && phaseIndex <= this._lastPhaseIndex) {
        throw new BattleTimelineError(
          'PHASE_IN_PAST',
          `事件 ${event.id} 的因果阶段 ${event.phase} 已早于或等于当前阶段。`
        );
      }
      if (this._ids.has(event.id) || newIds.has(event.id)) {
        throw new BattleTimelineError('DUPLICATE_EVENT_ID', `事件 id 重复：${event.id}`);
      }
      if (this._pendingKeys.has(event.stableKey) || newKeys.has(event.stableKey)) {
        throw new BattleTimelineError(
          'DUPLICATE_STABLE_KEY',
          `待处理事件 stableKey 重复：${event.stableKey}`
        );
      }

      newIds.add(event.id);
      newKeys.add(event.stableKey);
      prepared.push(event);
    }

    for (const event of prepared) {
      this._ids.add(event.id);
      this._pendingKeys.add(event.stableKey);
      this._sequence += 1;
      this._events.push(Object.freeze({ ...event, sequence: this._sequence }));
    }
  }

  /**
   * Cancel one pending event. Event identity remains reserved for the lifetime
   * of the timeline, preventing a cancelled id from being reused.
   */
  cancel(eventId) {
    const index = this._events.findIndex((event) => event.id === eventId);
    if (index < 0) return false;
    const [event] = this._events.splice(index, 1);
    this._pendingKeys.delete(event.stableKey);
    return true;
  }

  /**
   * 预览下一个 ResolutionBatch（同一 BTU + 同一 CausalPhase），不消费。
   * 没有事件时返回 null。
   */
  peekBatch() {
    if (this._events.length === 0) return null;

    this._events.sort(compareEvents(this._phaseIndex));
    const first = this._events[0];
    const btu = first.btu;
    const phase = first.phase;
    const phaseIndex = this._phaseIndex.get(phase);
    const batch = [];

    for (const event of this._events) {
      if (event.btu !== btu) break;
      if (event.phase !== phase) break;
      if (this._phaseIndex.get(event.phase) !== phaseIndex) break;
      batch.push(event);
    }

    const roundBefore = this.roundIndex;
    const roundAfter = Math.floor(btu / this.config.roundLength);
    return Object.freeze({
      batchId: `${btu}:${phase}`,
      btu,
      phase,
      roundIndex: roundAfter,
      roundBoundary: roundAfter !== roundBefore,
      events: Object.freeze(batch)
    });
  }

  /**
   * 取出下一个批次并提交消费。仅在消费者已准备好处理时调用。
   */
  nextBatch() {
    const batch = this.peekBatch();
    if (batch === null) return null;
    this._commitBatch(batch);
    return batch;
  }

  /**
   * 运行一个批次；处理器抛异常时批次仍留在队列中，允许重试或上层记录。
   * 这是与 nextBatch 的关键区别。
   */
  runNextBatch(handler) {
    if (typeof handler !== 'function') {
      throw new BattleTimelineError('INVALID_HANDLER', 'runNextBatch 需要处理函数。');
    }
    const batch = this.peekBatch();
    if (batch === null) return null;
    handler(batch);
    this._commitBatch(batch);
    return batch;
  }

  _commitBatch(batch) {
    const phaseIndex = this._phaseIndex.get(batch.phase);
    this._btu = batch.btu;
    this._lastPhaseIndex = phaseIndex;
    const ids = new Set(batch.events.map((event) => event.id));
    this._events = this._events.filter((event) => !ids.has(event.id));
    for (const event of batch.events) this._pendingKeys.delete(event.stableKey);
  }

  /**
   * 只读检查，不消费事件。
   */
  peek() {
    if (this._events.length === 0) return null;
    const sorted = [...this._events].sort(compareEvents(this._phaseIndex));
    return sorted[0];
  }

  /**
   * 可序列化快照。事件已冻结，但仍返回数组副本，避免外部替换容器。
   */
  snapshot() {
    return Object.freeze({
      currentBTU: this._btu,
      roundIndex: this.roundIndex,
      closed: this._closed,
      sequence: this._sequence,
      events: Object.freeze([...this._events])
    });
  }
}

function compareEvents(phaseIndex) {
  return (left, right) => {
    if (left.btu !== right.btu) return left.btu - right.btu;
    const leftPhase = phaseIndex.get(left.phase);
    const rightPhase = phaseIndex.get(right.phase);
    if (leftPhase !== rightPhase) return leftPhase - rightPhase;
    if (left.stableKey < right.stableKey) return -1;
    if (left.stableKey > right.stableKey) return 1;
    return left.sequence - right.sequence;
  };
}
