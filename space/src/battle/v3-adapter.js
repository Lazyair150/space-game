/**
 * V3 Adapter boundary.
 *
 * This module does not understand V3 Order internals. It owns only the
 * delivery state of a Space request: Pending → Accepted/Rejected/Unknown →
 * Completed → InboxCommitted. A RequestId is local coordination identity and
 * is never presented as a V3 OrderId.
 */

export const V3_REQUEST_KIND = Object.freeze({
  ORDER_CREATE: 'order.create',
  ORDER_SELECT: 'order.select',
  BATTLE_TICK: 'battle.tick',
  STATE_READ: 'state.read',
});

export const V3_REQUEST_STATE = Object.freeze({
  PENDING: 'pending',
  ACCEPTED: 'accepted',
  REJECTED: 'rejected',
  UNKNOWN: 'unknown',
  COMPLETED: 'completed',
});

export const V3_ADAPTER_REASON = Object.freeze({
  invalidRequest: 'INVALID_REQUEST',
  duplicateRequest: 'DUPLICATE_REQUEST',
  unknownRequest: 'UNKNOWN_REQUEST',
  invalidRequestState: 'INVALID_REQUEST_STATE',
  duplicateResult: 'DUPLICATE_RESULT',
  unknownResult: 'UNKNOWN_RESULT',
  resultAlreadyCommitted: 'RESULT_ALREADY_COMMITTED',
  invalidTransportResult: 'INVALID_TRANSPORT_RESULT',
  unsupportedHostContract: 'UNSUPPORTED_HOST_CONTRACT',
  worldBindingChanged: 'WORLD_BINDING_CHANGED',
});

export class V3AdapterError extends Error {
  constructor(code, message) {
    super(message);
    this.name = 'V3AdapterError';
    this.code = code;
  }
}

const KINDS = new Set(Object.values(V3_REQUEST_KIND));

function requireRequestId(requestId) {
  if (typeof requestId !== 'string' || requestId.trim() === '') {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'RequestId 必须是非空字符串。');
  }
  return requestId;
}

function clone(value) {
  return value === undefined ? undefined : structuredClone(value);
}

function freezeSnapshot(value) {
  if (Array.isArray(value)) {
    for (const item of value) freezeSnapshot(item);
    return Object.freeze(value);
  }
  if (value && typeof value === 'object') {
    for (const key of Object.keys(value)) freezeSnapshot(value[key]);
    return Object.freeze(value);
  }
  return value;
}

function stableSerialize(value) {
  if (value === undefined) return 'undefined';
  if (value === null || typeof value !== 'object') return JSON.stringify(value);
  if (Array.isArray(value)) return `[${value.map(stableSerialize).join(',')}]`;
  return `{${Object.keys(value).sort().map((key) => `${JSON.stringify(key)}:${stableSerialize(value[key])}`).join(',')}}`;
}


export function createAdapterRequest({ requestId, kind, payload = {} } = {}) {
  requireRequestId(requestId);
  if (!KINDS.has(kind)) {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, `未知的请求类型：${String(kind)}`);
  }
  return Object.freeze({
    requestId,
    kind,
    payload: freezeSnapshot(clone(payload)),
  });
}

export class V3Adapter {
  constructor({ battleId, transport }) {
    if (typeof battleId !== 'string' || battleId.trim() === '') {
      throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'battleId 必须是非空字符串。');
    }
    if (!transport || typeof transport.submit !== 'function') {
      throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'transport.submit 必须是函数。');
    }
    this.battleId = battleId;
    this.transport = transport;
    this.capabilities = Object.freeze({
      multiWorld: transport.capabilities?.multiWorld === true,
      durableRequestIdempotency: transport.capabilities?.durableRequestIdempotency === true,
      requestReconciliation: transport.capabilities?.requestReconciliation === true,
      persistentInbox: transport.capabilities?.persistentInbox === true,
      worldCheckpoint: transport.capabilities?.worldCheckpoint === true,
    });
    this._requests = new Map();
    this._results = new Map();
    this._inboxSequence = 0;
  }

  get size() {
    return this._requests.size;
  }

  has(requestId) {
    return this._requests.has(requestId);
  }

  getRequest(requestId) {
    const request = this._requests.get(requestId);
    return request ? this._copyRequest(request) : undefined;
  }

  listRequests() {
    return Object.freeze(Array.from(this._requests.values(), (request) => this._copyRequest(request)));
  }

  listResults() {
    return Object.freeze(Array.from(this._results.values(), (result) => this._copyResult(result)));
  }

  async submit({ requestId, kind, payload = {} } = {}) {
    const request = createAdapterRequest({ requestId, kind, payload });
    const existing = this._requests.get(request.requestId);
    if (existing) {
      if (existing.kind !== request.kind
        || stableSerialize(existing.payload) !== stableSerialize(request.payload)) {
        throw new V3AdapterError(
          V3_ADAPTER_REASON.duplicateRequest,
          `RequestId ${request.requestId} 已绑定不同的请求类型或 payload，拒绝复用。`,
        );
      }
      return this._copyRequest(existing);
    }

    if (request.kind === V3_REQUEST_KIND.BATTLE_TICK) {
      const worldId = this.capabilities.multiWorld === true
        ? request.payload?.worldId ?? null
        : null;
      const unresolvedTick = Array.from(this._requests.values()).find((candidate) => {
        const candidateWorldId = this.capabilities.multiWorld === true
          ? candidate.payload?.worldId ?? null
          : null;
        if (candidate.kind !== V3_REQUEST_KIND.BATTLE_TICK
          || candidate.state === V3_REQUEST_STATE.REJECTED
          || candidateWorldId !== worldId) {
          return false;
        }
        const result = Array.from(this._results.values()).find((entry) => entry.requestId === candidate.requestId);
        return candidate.state !== V3_REQUEST_STATE.COMPLETED || !result?.inboxCommitted;
      });
      if (unresolvedTick) {
        throw new V3AdapterError(
          V3_ADAPTER_REASON.unknownRequest,
          `World ${worldId ?? '(unbound)'} 的上一 Tick 请求 ${unresolvedTick.requestId} 尚未完成结果 Inbox 提交，禁止创建新的 Tick 请求。`,
        );
      }
    }

    const record = {
      requestId: request.requestId,
      kind: request.kind,
      payload: request.payload,
      state: V3_REQUEST_STATE.PENDING,
      orderRef: undefined,
      body: undefined,
      error: undefined,
      submittedAt: this._requests.size,
    };
    this._requests.set(request.requestId, record);

    let response;
    try {
      response = await this.transport.submit({
        requestId: record.requestId,
        kind: record.kind,
        payload: clone(record.payload),
      });
    } catch (error) {
      record.state = V3_REQUEST_STATE.UNKNOWN;
      record.error = error instanceof Error ? error.message : String(error);
      return this._copyRequest(record);
    }

    this._applyTransportResult(record, response);
    return this._copyRequest(record);
  }

  _applyTransportResult(record, response) {
    if (!response || typeof response !== 'object') {
      record.state = V3_REQUEST_STATE.UNKNOWN;
      record.error = V3_ADAPTER_REASON.invalidTransportResult;
      return;
    }
    if (response.status === 'accepted') {
      record.state = V3_REQUEST_STATE.ACCEPTED;
      record.orderRef = response.orderRef;
      record.body = response.body;
      record.error = undefined;
      return;
    }
    if (response.status === 'rejected') {
      record.state = V3_REQUEST_STATE.REJECTED;
      record.error = `V3_REJECTED:${response.reason ?? 'UNSPECIFIED'}`;
      return;
    }
    record.state = V3_REQUEST_STATE.UNKNOWN;
    record.error = response.error ?? V3_ADAPTER_REASON.invalidTransportResult;
  }

  ingest({ requestId, resultId, orderRef, payload = {} } = {}) {
    requireRequestId(requestId);
    requireRequestId(resultId);
    const request = this._requests.get(requestId);
    if (!request) {
      throw new V3AdapterError(V3_ADAPTER_REASON.unknownRequest, `未知 RequestId：${requestId}`);
    }
    if (this._results.has(resultId)) {
      throw new V3AdapterError(V3_ADAPTER_REASON.duplicateResult, `重复 ResultId：${resultId}`);
    }
    if (request.state !== V3_REQUEST_STATE.ACCEPTED) {
      throw new V3AdapterError(
        V3_ADAPTER_REASON.invalidRequestState,
        `RequestId ${requestId} 当前状态 ${request.state}，不能接收结果。`,
      );
    }

    const result = {
      resultId,
      requestId,
      orderRef: orderRef ?? request.orderRef,
      payload: freezeSnapshot(clone(payload)),
      inboxSequence: ++this._inboxSequence,
      inboxCommitted: false,
    };
    this._results.set(resultId, result);
    request.state = V3_REQUEST_STATE.COMPLETED;
    return this._copyResult(result);
  }

  commitInbox(resultId) {
    const result = this._results.get(resultId);
    if (!result) {
      throw new V3AdapterError(V3_ADAPTER_REASON.unknownResult, `未知 ResultId：${resultId}`);
    }
    if (result.inboxCommitted) {
      throw new V3AdapterError(
        V3_ADAPTER_REASON.resultAlreadyCommitted,
        `ResultId ${resultId} 已经被 Space Inbox 提交。`,
      );
    }
    result.inboxCommitted = true;
    return this._copyResult(result);
  }

  async reconcile() {
    const open = Array.from(this._requests.values()).filter((request) =>
      request.state === V3_REQUEST_STATE.PENDING || request.state === V3_REQUEST_STATE.UNKNOWN,
    );
    if (open.length === 0) {
      return Object.freeze([]);
    }
    if (typeof this.transport.reconcile !== 'function') {
      return Object.freeze(open.map((request) => this._copyRequest(request)));
    }

    let reconciled;
    try {
      reconciled = await this.transport.reconcile(open.map((request) => request.requestId));
    } catch {
      return Object.freeze(open.map((request) => this._copyRequest(request)));
    }
    if (!Array.isArray(reconciled)) {
      return Object.freeze(open.map((request) => this._copyRequest(request)));
    }

    for (const update of reconciled) {
      const request = this._requests.get(update?.requestId);
      if (!request) continue;
      this._applyTransportResult(request, update);
    }
    return Object.freeze(open.map((request) => this._copyRequest(request)));
  }

  _copyRequest(record) {
    return freezeSnapshot({
      requestId: record.requestId,
      kind: record.kind,
      payload: clone(record.payload),
      state: record.state,
      orderRef: record.orderRef,
      body: clone(record.body),
      error: record.error,
    });
  }

  _copyResult(record) {
    return freezeSnapshot({
      resultId: record.resultId,
      requestId: record.requestId,
      orderRef: record.orderRef,
      payload: clone(record.payload),
      inboxSequence: record.inboxSequence,
      inboxCommitted: record.inboxCommitted,
    });
  }

  snapshot() {
    return freezeSnapshot({
      battleId: this.battleId,
      requests: Array.from(this._requests.values(), (request) => this._copyRequest(request)),
      results: Array.from(this._results.values(), (result) => this._copyResult(result)),
    });
  }
}

export function createV3Adapter({ battleId, transport }) {
  return new V3Adapter({ battleId, transport });
}

function normalizeBaseUrl(baseUrl) {
  if (typeof baseUrl !== 'string' || baseUrl.trim() === '') {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'V3 baseUrl 必须是非空字符串。');
  }
  return baseUrl.replace(/\/+$/, '');
}

/**
 * Adapt a capability-verified per-World V3Adapter to the synchronous
 * BattlePulseDriver port. submit() returns Unknown until resolve() completes;
 * no async HTTP operation is mistaken for Accepted.
 */
export function createV3WorldPulsePort(adapter, {
  worldIdForShip,
  isEligible = () => true,
} = {}) {
  if (!adapter || typeof adapter.submit !== 'function'
    || typeof adapter.getRequest !== 'function'
    || typeof adapter.reconcile !== 'function'
    || typeof adapter.ingest !== 'function'
    || typeof adapter.commitInbox !== 'function'
    || typeof adapter.listResults !== 'function') {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'V3 World Pulse Port 需要完整的 V3Adapter。');
  }
  if (typeof worldIdForShip !== 'function' || typeof isEligible !== 'function') {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, '必须提供 worldIdForShip 与 isEligible。');
  }
  const required = ['multiWorld', 'durableRequestIdempotency', 'requestReconciliation', 'persistentInbox', 'worldCheckpoint'];
  const missing = required.filter((key) => adapter.capabilities?.[key] !== true);
  if (missing.length > 0) {
    throw new V3AdapterError(
      V3_ADAPTER_REASON.unsupportedHostContract,
      `V3 Host 不满足 Space 正式运行契约，缺少：${missing.join(', ')}。`,
    );
  }

  const resolved = new Map();
  const resolving = new Map();
  const worldBindings = new Map();
  const resolveWorldId = (shipId) => {
    const worldId = worldIdForShip(shipId);
    if (typeof worldId !== 'string' || worldId.trim() === '') return null;
    const previous = worldBindings.get(shipId);
    if (previous !== undefined && previous !== worldId) {
      throw new V3AdapterError(
        V3_ADAPTER_REASON.worldBindingChanged,
        `飞船 ${shipId} 的 World 绑定在 Battle 会话期间发生变化。`,
      );
    }
    worldBindings.set(shipId, worldId);
    return worldId;
  };
  const normalize = (requestId, expectedWorldId) => {
    const record = adapter.getRequest(requestId);
    if (!record) return { status: 'unknown', payload: { reason: 'REQUEST_NOT_FOUND', requestId } };
    if (record.state === V3_REQUEST_STATE.REJECTED) {
      return { status: 'rejected', payload: { reason: record.error ?? 'V3_REJECTED' } };
    }
    if (![V3_REQUEST_STATE.ACCEPTED, V3_REQUEST_STATE.COMPLETED].includes(record.state)) {
      return { status: 'unknown', payload: { reason: record.error ?? 'V3_RESULT_UNKNOWN', requestId } };
    }

    const resultId = `${requestId}:inbox`;
    let result = adapter.listResults().find((entry) => entry.resultId === resultId);
    const checkpoint = result?.payload ?? record.body ?? {};
    if (checkpoint.worldId !== expectedWorldId) {
      return {
        status: 'unknown',
        payload: {
          reason: 'WORLD_CHECKPOINT_IDENTITY_MISMATCH',
          requestId,
          expectedWorldId,
          actualWorldId: checkpoint.worldId ?? null,
        },
      };
    }
    if (!Number.isInteger(checkpoint.worldVersion) || checkpoint.worldVersion < 0) {
      return {
        status: 'unknown',
        payload: { reason: 'WORLD_CHECKPOINT_VERSION_INVALID', requestId },
      };
    }
    if (!result) {
      adapter.ingest({ requestId, resultId, payload: checkpoint });
      result = adapter.listResults().find((entry) => entry.resultId === resultId);
    }
    if (result && !result.inboxCommitted) adapter.commitInbox(resultId);
    result = adapter.listResults().find((entry) => entry.resultId === resultId);
    if (!result?.inboxCommitted) {
      return { status: 'unknown', payload: { reason: 'INBOX_NOT_COMMITTED', requestId } };
    }
    return { status: 'accepted', payload: result.payload };
  };

  return Object.freeze({
    isEligible(shipId, runtime) {
      const worldId = resolveWorldId(shipId);
      return worldId !== null && isEligible(shipId, worldId, runtime) === true;
    },
    submit(request) {
      if (resolved.has(request.requestId)) {
        const result = resolved.get(request.requestId);
        resolved.delete(request.requestId);
        return result;
      }
      return { status: 'unknown', payload: { reason: 'ASYNC_V3_REQUEST_PENDING', requestId: request.requestId } };
    },
    resolve(request) {
      const existing = resolving.get(request.requestId);
      if (existing) return existing;
      const task = (async () => {
        const worldId = resolveWorldId(request.shipId);
        if (worldId === null) {
          const rejected = { status: 'rejected', payload: { reason: 'WORLD_BINDING_MISSING' } };
          resolved.set(request.requestId, rejected);
          return rejected;
        }
        const adapterRequest = await adapter.submit({
          requestId: request.requestId,
          kind: V3_REQUEST_KIND.BATTLE_TICK,
          payload: {
            worldId,
            shipId: request.shipId,
            btu: request.btu,
            pulseId: request.pulseId,
            roundIndex: request.roundIndex,
            pulseIndex: request.pulseIndex,
          },
        });
        if (adapterRequest.state === V3_REQUEST_STATE.UNKNOWN
          || adapterRequest.state === V3_REQUEST_STATE.PENDING) {
          await adapter.reconcile();
        }
        const result = normalize(request.requestId, worldId);
        resolved.set(request.requestId, result);
        return result;
      })();
      resolving.set(request.requestId, task);
      return task.finally(() => resolving.delete(request.requestId));
    },
    pending() {
      return resolved.size;
    },
  });
}

export class V3HttpError extends Error {
  constructor(message, { status, body } = {}) {
    super(message);
    this.name = 'V3HttpError';
    this.status = status;
    this.body = body;
  }
}

/**
 * HTTP transport for V3's public Web API. This is the only place that knows
 * V3 endpoint paths. It does not cache V3 balances or infer Order lifecycles.
 */
export function createV3HttpTransport({ baseUrl, fetchImpl = globalThis.fetch, headers = {} } = {}) {
  const root = normalizeBaseUrl(baseUrl);
  if (typeof fetchImpl !== 'function') {
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'fetchImpl 必须是函数。');
  }

  const request = async (path, init, requestId) => {
    const response = await fetchImpl(`${root}${path}`, {
      ...init,
      headers: { Accept: 'application/json', ...(requestId ? { 'X-Request-Id': requestId } : {}), ...headers, ...(init?.headers ?? {}) },
    });
    const text = await response.text();
    let body;
    try {
      body = text === '' ? undefined : JSON.parse(text);
    } catch {
      body = text;
    }
    return { response, body };
  };

  const submit = async ({ requestId, kind, payload = {} }) => {
    if (kind === V3_REQUEST_KIND.STATE_READ) {
      const { response, body } = await request('/api/state', { method: 'GET' }, requestId);
      if (!response.ok) throw new V3HttpError('读取 V3 状态失败。', { status: response.status, body });
      return { status: 'accepted', body };
    }
    if (kind === V3_REQUEST_KIND.ORDER_CREATE) {
      const { response, body } = await request('/api/orders', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload.config),
      }, requestId);
      if (response.ok) return { status: 'accepted', body };
      if (response.status === 400) return { status: 'rejected', reason: body?.error ?? 'BAD_REQUEST' };
      throw new V3HttpError('提交 V3 订单失败。', { status: response.status, body });
    }
    if (kind === V3_REQUEST_KIND.ORDER_SELECT) {
      const index = payload.index;
      if (!Number.isInteger(index) || index < 0) {
        throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, 'order.select 需要非负整数 index。');
      }
      const { response, body } = await request(`/api/select/${index}`, { method: 'POST' }, requestId);
      if (response.ok) return { status: 'accepted', body };
      if (response.status === 400) return { status: 'rejected', reason: body?.error ?? 'BAD_REQUEST' };
      throw new V3HttpError('选择 V3 订单失败。', { status: response.status, body });
    }
    if (kind === V3_REQUEST_KIND.BATTLE_TICK) {
      const { response, body } = await request('/api/tick', { method: 'POST' }, requestId);
      if (response.ok) return { status: 'accepted', body };
      if (response.status === 400) return { status: 'rejected', reason: body?.error ?? 'BAD_REQUEST' };
      throw new V3HttpError('推进 V3 Tick 失败。', { status: response.status, body });
    }
    throw new V3AdapterError(V3_ADAPTER_REASON.invalidRequest, `不支持的请求类型：${String(kind)}`);
  };

  // V3 currently exposes no request-id lookup endpoint. Reconciliation must be
  // performed from /api/state by the caller; the transport never invents a
  // request result.
  const reconcile = async () => [];

  return Object.freeze({
    baseUrl: root,
    capabilities: Object.freeze({
      multiWorld: false,
      durableRequestIdempotency: false,
      requestReconciliation: false,
      persistentInbox: false,
      worldCheckpoint: false,
    }),
    submit,
    reconcile,
  });
}
