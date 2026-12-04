/* ==========================================================================
   Battle Runtime P2：固定系统脉冲与 K 额度

   本模块只实现“脉冲何时发生、谁有资格、是否请求 Tick、额度如何消耗”，
   不实现 V3 Tick 本身，也不实现战术行动、资源仲裁或胜负结算。

   刻意不提供默认值：
   - roundLength、pulseTimes、kMax 都必须显式传入；
   - 每回合 K 由 kForRound 锁定，没有隐藏的 Kmax 推导；
   - 不读墙钟、不依赖 setTimeout / Date.now。

   已确认语义：
   - K 小于脉冲数时采用“前 K 次有资格的脉冲”前段集中；
   - 无资格跳过、不消耗 K，也不补执行；
   - K 用尽后本回合不再请求 Tick；
   - 同一脉冲的资格来自一次快照，不随请求过程改变；
   - Tick 请求必须有稳定 RequestId；
   - Accepted 扣 K；Rejected 不扣；Unknown 不得当作拒绝；
   - Accepted 结果尚未进入 Inbox 时，禁止推进到下一脉冲。
   ========================================================================== */

export class BattlePulseError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'BattlePulseError';
    this.code = code;
  }
}

/**
 * 创建显式脉冲配置。没有默认回合长度、脉冲时刻或 K 上限。
 *
 * pulseTimes 是“一个回合内部”的脉冲 BTU 偏移，必须严格递增、唯一、
 * 位于 [0, roundLength)。本模块不替设计决定 L/P/N。
 *
 * @param {{ roundLength: number, pulseTimes: number[], kMax: number }} input
 */
export function createPulseConfig(input) {
  if (!input || typeof input !== 'object') {
    throw new BattlePulseError('INVALID_CONFIG', '脉冲配置必须是对象。');
  }

  const { roundLength, pulseTimes, kMax } = input;

  if (!Number.isInteger(roundLength) || roundLength <= 0) {
    throw new BattlePulseError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
  }
  if (!Array.isArray(pulseTimes) || pulseTimes.length === 0) {
    throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须是非空数组。');
  }
  if (!Number.isInteger(kMax) || kMax < 0) {
    throw new BattlePulseError('INVALID_CONFIG', 'kMax 必须是非负整数。');
  }

  let previous = -1;
  for (const btu of pulseTimes) {
    if (!Number.isInteger(btu) || btu <= 0 || btu >= roundLength) {
      throw new BattlePulseError(
        'INVALID_CONFIG',
        `脉冲 BTU 必须是 (0, ${roundLength}) 内的整数，不能与 RoundStart 重叠：${btu}`
      );
    }
    if (btu <= previous) {
      throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须严格递增且唯一。');
    }
    previous = btu;
  }

  return Object.freeze({
    roundLength,
    pulseTimes: Object.freeze([...pulseTimes]),
    kMax
  });
}

const REQUEST_STATUSES = new Set(['accepted', 'rejected', 'unknown']);

function normalizeRequestResult(result) {
  if (typeof result === 'string') return { status: result, payload: null };
  if (!result || typeof result !== 'object') {
    throw new BattlePulseError('INVALID_REQUEST_RESULT', 'requestTick 必须返回状态对象或状态字符串。');
  }
  if (!REQUEST_STATUSES.has(result.status)) {
    throw new BattlePulseError(
      'INVALID_REQUEST_RESULT',
      `未知 Tick 请求状态：${String(result.status)}`
    );
  }
  return {
    status: result.status,
    payload: result.payload === undefined ? null : cloneValue(result.payload)
  };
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

export class BattlePulseDriver {
  /**
   * @param {{ roundLength: number, pulseTimes: number[], kMax: number }} config
   * @param {{
   *   ships: Array<string | { id: string }>,
   *   isEligible: (shipId: string, context: {
   *     btu: number,
   *     pulseId: string,
   *     roundIndex: number,
   *     pulseIndex: number
   *   }) => boolean,
   *   requestTick: (request: {
   *     requestId: string,
   *     shipId: string,
   *     btu: number,
   *     pulseId: string,
   *     roundIndex: number,
   *     pulseIndex: number
   *   }) => { status: 'accepted'|'rejected'|'unknown', payload?: unknown } | string,
   *   kForRound?: (shipId: string, roundIndex: number) => number
   * }} options
   */
  constructor(config, options) {
    if (!config || typeof config !== 'object') {
      throw new BattlePulseError('INVALID_CONFIG', 'BattlePulseDriver 需要显式配置。');
    }
    if (!options || typeof options !== 'object') {
      throw new BattlePulseError('INVALID_OPTIONS', 'BattlePulseDriver 需要显式的 ships/callbacks。');
    }

    const { roundLength, pulseTimes, kMax } = config;
    if (!Number.isInteger(roundLength) || roundLength <= 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
    }
    if (!Array.isArray(pulseTimes) || pulseTimes.length === 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须是非空数组。');
    }
    if (!Number.isInteger(kMax) || kMax < 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'kMax 必须是非负整数。');
    }

    const { ships, isEligible, requestTick, kForRound } = options;
    if (!Array.isArray(ships) || ships.length === 0) {
      throw new BattlePulseError('INVALID_OPTIONS', 'ships 必须是非空数组。');
    }
    if (typeof isEligible !== 'function') {
      throw new BattlePulseError('INVALID_OPTIONS', 'isEligible 必须是函数。');
    }
    if (typeof requestTick !== 'function') {
      throw new BattlePulseError('INVALID_OPTIONS', 'requestTick 必须是函数。');
    }
    if (kForRound !== undefined && typeof kForRound !== 'function') {
      throw new BattlePulseError('INVALID_OPTIONS', 'kForRound 必须是函数。');
    }

    this.config = Object.freeze({
      roundLength,
      pulseTimes: Object.freeze([...pulseTimes]),
      kMax
    });

    this._ships = [];
    const seenShips = new Set();
    for (const ship of ships) {
      const id = typeof ship === 'string' ? ship : ship && ship.id;
      if (typeof id !== 'string' || id.length === 0) {
        throw new BattlePulseError('INVALID_OPTIONS', '每个 ship 必须有非空 id。');
      }
      if (seenShips.has(id)) {
        throw new BattlePulseError('INVALID_OPTIONS', `ship id 重复：${id}`);
      }
      seenShips.add(id);
      this._ships.push(id);
    }
    this._shipSet = seenShips;

    this._isEligible = isEligible;
    this._requestTick = requestTick;
    this._kForRound = kForRound;

    this._roundIndex = 0;
    this._pulseIndex = 0;
    this._kRemaining = new Map();
    this._requests = new Map();
    this._inbox = new Map();
    this._pendingRequests = new Set();
    this._unknownRequests = new Set();
    this._awaitingRoundAdvance = false;
    this._closed = false;

    this._lockRoundK();
  }

  get currentBTU() {
    return this._roundIndex * this.config.roundLength + this._pulseTimes[this._pulseIndex];
  }

  get roundIndex() {
    return this._roundIndex;
  }

  get pulseIndex() {
    return this._pulseIndex;
  }

  get closed() {
    return this._closed;
  }

  getRequest(requestId) {
    const request = this._requests.get(requestId);
    return request ? freezeValue(cloneValue(request)) : undefined;
  }

  get pendingRequestIds() {
    return Object.freeze([...this._pendingRequests]);
  }

  get unknownRequestIds() {
    return Object.freeze([...this._unknownRequests]);
  }

  get inbox() {
    return freezeValue(cloneValue([...this._inbox.values()]));
  }

  get _pulseTimes() {
    return this.config.pulseTimes;
  }

  kRemaining(shipId) {
    this._requireShip(shipId);
    return this._kRemaining.get(shipId);
  }

  /**
   * 处理当前脉冲。成功返回该脉冲的确定性结果；若仍有 Accepted 未进入
   * Inbox 或 Unknown 未对账，则不推进任何状态并抛出 PULSE_BARRIER。
   */
  runPulse() {
    if (this._closed) {
      throw new BattlePulseError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能继续运行脉冲。');
    }
    if (this._pendingRequests.size > 0 || this._unknownRequests.size > 0) {
      throw new BattlePulseError(
        'PULSE_BARRIER',
        '仍有 Tick 请求未完成/未对账，不能推进到下一脉冲。'
      );
    }
    if (this._awaitingRoundAdvance) this.advanceRound();

    const btu = this.currentBTU;
    const pulseId = `${btu}:pulse`;
    const roundIndex = this._roundIndex;
    const pulseIndex = this._pulseIndex;
    const context = Object.freeze({ btu, pulseId, roundIndex, pulseIndex });

    // 资格必须来自本脉冲的一次快照；回调只读，结果冻结。
    const eligibility = new Map();
    for (const shipId of this._ships) {
      const value = this._isEligible(shipId, context);
      if (typeof value !== 'boolean') {
        throw new BattlePulseError('INVALID_ELIGIBILITY', `isEligible(${shipId}) 必须返回布尔值。`);
      }
      eligibility.set(shipId, value);
    }
    Object.freeze(eligibility);

    const requests = [];
    for (const shipId of this._ships) {
      if (!eligibility.get(shipId)) continue;
      const remaining = this._kRemaining.get(shipId);
      if (remaining <= 0) continue;

      const requestId = `pulse:${btu}:${shipId}`;
      let request = this._requests.get(requestId);
      if (!request) {
        const normalized = normalizeRequestResult(
          this._requestTick({
            requestId,
            shipId,
            btu,
            pulseId,
            roundIndex,
            pulseIndex
          })
        );
        request = Object.freeze({
          requestId,
          shipId,
          btu,
          pulseId,
          roundIndex,
          pulseIndex,
          status: normalized.status,
          payload: freezeValue(normalized.payload)
        });
        this._requests.set(requestId, request);

        if (request.status === 'accepted') {
          this._kRemaining.set(shipId, remaining - 1);
          this._pendingRequests.add(requestId);
        } else if (request.status === 'unknown') {
          this._unknownRequests.add(requestId);
        }
      }
      requests.push(request);
    }

    const result = Object.freeze({
      btu,
      pulseId,
      roundIndex,
      pulseIndex,
      eligibility: freezeValue(cloneValue(Object.fromEntries(eligibility))),
      requests: Object.freeze(requests),
      kRemaining: freezeValue(cloneValue(Object.fromEntries(this._kRemaining)))
    });

    this._advancePulse();
    return result;
  }

  /**
   * Commit the next round boundary after the final pulse has drained.
   * K is re-locked from kForRound for the new round; unused K never carries.
   */
  advanceRound() {
    if (this._closed) {
      throw new BattlePulseError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能进入下一回合。');
    }
    if (!this._awaitingRoundAdvance) {
      throw new BattlePulseError('ROUND_NOT_READY', '当前回合的最后脉冲尚未完成。');
    }
    if (this._pendingRequests.size > 0 || this._unknownRequests.size > 0) {
      throw new BattlePulseError('PULSE_BARRIER', 'Tick 请求尚未完成/对账，不能进入下一回合。');
    }
    this._roundIndex += 1;
    this._pulseIndex = 0;
    this._awaitingRoundAdvance = false;
    this._lockRoundK();
    return Object.freeze({
      roundIndex: this._roundIndex,
      btu: this.currentBTU,
      kRemaining: freezeValue(cloneValue(Object.fromEntries(this._kRemaining))),
    });
  }

  /**
   * 对账 Unknown 请求。adapter 之后确认 Accepted/Rejected 时使用；
   * 已经确定的请求不能被改写成另一种状态。
   */
  resolveRequest(requestId, status, payload = null) {
    if (!REQUEST_STATUSES.has(status)) {
      throw new BattlePulseError('INVALID_REQUEST_RESULT', `未知 Tick 请求状态：${String(status)}`);
    }
    const request = this._requests.get(requestId);
    if (!request) {
      throw new BattlePulseError('UNKNOWN_REQUEST', `不存在请求：${requestId}`);
    }
    if (request.status !== 'unknown') {
      throw new BattlePulseError(
        'REQUEST_ALREADY_RESOLVED',
        `请求 ${requestId} 已确定为 ${request.status}，不能改写。`
      );
    }

    const resolved = Object.freeze({
      ...request,
      status,
      payload: payload === null ? null : freezeValue(cloneValue(payload))
    });
    this._requests.set(requestId, resolved);
    if (status !== 'unknown') {
      this._unknownRequests.delete(requestId);
    }

    if (status === 'accepted') {
      const remaining = this._kRemaining.get(request.shipId);
      if (remaining <= 0) {
        throw new BattlePulseError('K_EXHAUSTED', `飞船 ${request.shipId} 的 K 已耗尽，不能接受该请求。`);
      }
      this._kRemaining.set(request.shipId, remaining - 1);
      this._pendingRequests.add(requestId);
    }

    return resolved;
  }

  /**
   * 把 Accepted 请求的结果写入 Space 可观察 Inbox。写入后解除该请求的屏障。
   */
  commitInbox(requestId, result) {
    const request = this._requests.get(requestId);
    if (!request) {
      throw new BattlePulseError('UNKNOWN_REQUEST', `不存在请求：${requestId}`);
    }
    if (request.status !== 'accepted') {
      throw new BattlePulseError(
        'REQUEST_NOT_ACCEPTED',
        `请求 ${requestId} 不是 Accepted，不能写入 Inbox。`
      );
    }
    if (this._inbox.has(requestId)) {
      throw new BattlePulseError('INBOX_DUPLICATE', `请求 ${requestId} 的 Inbox 结果已存在。`);
    }

    const record = Object.freeze({
      requestId,
      shipId: request.shipId,
      btu: request.btu,
      pulseId: request.pulseId,
      roundIndex: request.roundIndex,
      pulseIndex: request.pulseIndex,
      result: freezeValue(cloneValue(result))
    });
    this._inbox.set(requestId, record);
    this._pendingRequests.delete(requestId);
    return record;
  }

  close() {
    this._closed = true;
  }

  snapshot() {
    return freezeValue({
      btu: this.currentBTU,
      roundIndex: this._roundIndex,
      awaitingRoundAdvance: this._awaitingRoundAdvance,
      pulseIndex: this._pulseIndex,
      closed: this._closed,
      kRemaining: cloneValue(Object.fromEntries(this._kRemaining)),
      requests: cloneValue([...this._requests.values()]),
      inbox: cloneValue([...this._inbox.values()]),
      pendingRequestIds: [...this._pendingRequests],
      unknownRequestIds: [...this._unknownRequests]
    });
  }

  _lockRoundK() {
    for (const shipId of this._ships) {
      const value = this._kForRound
        ? this._kForRound(shipId, this._roundIndex)
        : this.config.kMax;
      if (!Number.isInteger(value) || value < 0) {
        throw new BattlePulseError('INVALID_K', `飞船 ${shipId} 的 K 必须是非负整数。`);
      }
      this._kRemaining.set(shipId, value);
    }
  }

  _advancePulse() {
    if (this._pulseIndex + 1 < this._pulseTimes.length) {
      this._pulseIndex += 1;
      return;
    }
    // 最后一脉冲不能立即切回合：必须等 Accepted 结果进入 Inbox、Unknown 对账完成。
    this._awaitingRoundAdvance = true;
  }

  _requireShip(shipId) {
    if (!this._shipSet.has(shipId)) {
      throw new BattlePulseError('UNKNOWN_SHIP', `未知飞船：${shipId}`);
    }
  }
}
