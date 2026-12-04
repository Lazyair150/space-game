const POOL_KIND = Object.freeze({
  Inventory: 'inventory',
  Capacity: 'capacity',
  Exclusive: 'exclusive',
  Flow: 'flow',
  Instant: 'instant'
});

const RESERVATION_STATE = Object.freeze({
  Active: 'active',
  Committed: 'committed',
  Released: 'released'
});

const CAPABILITY_STATUS = Object.freeze({
  Available: 'available',
  Degraded: 'degraded',
  Restricted: 'restricted',
  Unavailable: 'unavailable',
  Unknown: 'unknown'
});

const RESOURCE_REASON = Object.freeze({
  InvalidPool: 'INVALID_POOL',
  UnknownPool: 'UNKNOWN_POOL',
  DuplicatePool: 'DUPLICATE_POOL',
  InvalidKind: 'INVALID_KIND',
  InvalidReservation: 'INVALID_RESERVATION',
  DuplicateReservation: 'DUPLICATE_RESERVATION',
  InsufficientCapacity: 'INSUFFICIENT_CAPACITY',
  ExclusiveConflict: 'EXCLUSIVE_CONFLICT',
  InvalidState: 'INVALID_STATE',
  InvalidInterval: 'INVALID_INTERVAL',
  InvalidCapability: 'INVALID_CAPABILITY'
});

class ResourceError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = 'ResourceError';
    this.code = code;
    this.details = details;
  }
}

function positiveInteger(value, name) {
  if (!Number.isInteger(value) || value <= 0) {
    throw new ResourceError(RESOURCE_REASON.InvalidReservation, `${name} 必须是正整数。`, { field: name });
  }
}

function identifier(value, name) {
  if (typeof value !== 'string' || value.trim() === '') {
    throw new ResourceError(RESOURCE_REASON.InvalidReservation, `${name} 必须是非空字符串。`, { field: name });
  }
}

function normalizeInterval(fromBTU, untilBTU, required) {
  if (!required && (fromBTU === null || fromBTU === undefined) && (untilBTU === null || untilBTU === undefined)) {
    return { fromBTU: null, untilBTU: null };
  }
  if (!Number.isInteger(fromBTU) || fromBTU < 0) {
    throw new ResourceError(RESOURCE_REASON.InvalidInterval, 'fromBTU 必须是大于等于 0 的整数。', { fromBTU });
  }
  if (!Number.isInteger(untilBTU) || untilBTU <= fromBTU) {
    throw new ResourceError(RESOURCE_REASON.InvalidInterval, 'untilBTU 必须是大于 fromBTU 的整数。', { fromBTU, untilBTU });
  }
  return { fromBTU, untilBTU };
}

function peakUsage(reservations, interval) {
  const points = [];
  for (const item of reservations) {
    const from = Math.max(interval.fromBTU, item.fromBTU);
    const until = Math.min(interval.untilBTU, item.untilBTU);
    if (from >= until) continue;
    points.push([from, item.amount], [until, -item.amount]);
  }
  points.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  let used = 0;
  let peak = 0;
  for (const [, delta] of points) {
    used += delta;
    if (used > peak) peak = used;
  }
  return peak;
}

function overlaps(left, right) {
  return left.fromBTU < right.untilBTU && right.fromBTU < left.untilBTU;
}

function freezeReservation(reservation) {
  return Object.freeze({ ...reservation });
}

export function createResourcePool({ id, kind, capacity, unit = 'unit' }) {
  identifier(id, 'id');
  if (!Object.values(POOL_KIND).includes(kind)) {
    throw new ResourceError(RESOURCE_REASON.InvalidKind, `未知资源池类型：${kind}`, { kind });
  }
  positiveInteger(capacity, 'capacity');
  if (kind === POOL_KIND.Exclusive && capacity !== 1) {
    throw new ResourceError(RESOURCE_REASON.InvalidPool, '独占池的 capacity 必须为 1。', { id });
  }
  return Object.freeze({ id, kind, capacity, unit, total: capacity, committed: 0, reserved: 0 });
}

export class ResourceBook {
  #pools = new Map();
  #reservations = new Map();

  constructor(pools = []) {
    for (const pool of pools) {
      if (this.#pools.has(pool.id)) {
        throw new ResourceError(RESOURCE_REASON.DuplicatePool, `资源池重复：${pool.id}`, { id: pool.id });
      }
      this.#pools.set(pool.id, {
        id: pool.id,
        kind: pool.kind,
        capacity: pool.capacity,
        unit: pool.unit,
        total: pool.total ?? pool.capacity,
        committed: 0
      });
    }
  }

  pool(id) {
    const pool = this.#requirePool(id);
    return Object.freeze({
      id: pool.id,
      kind: pool.kind,
      capacity: pool.capacity,
      unit: pool.unit,
      total: pool.total,
      committed: pool.committed,
      available: this.available(id)
    });
  }

  reservation(id) {
    identifier(id, 'reservationId');
    const reservation = this.#reservations.get(id);
    if (!reservation) {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, `未知预留：${id}`, { id });
    }
    return freezeReservation(reservation);
  }

  available(id, fromBTU = 0, untilBTU = Number.MAX_SAFE_INTEGER) {
    const pool = this.#requirePool(id);
    const reservations = [...this.#reservations.values()].filter((item) => item.poolId === id && item.state !== RESERVATION_STATE.Released);
    if (pool.kind === POOL_KIND.Inventory) {
      const reserved = reservations
        .filter((item) => item.state === RESERVATION_STATE.Active)
        .reduce((sum, item) => sum + item.amount, 0);
      return pool.total - pool.committed - reserved;
    }
    if (pool.kind === POOL_KIND.Instant) {
      return Math.max(0, pool.total - pool.committed);
    }
    const interval = normalizeInterval(fromBTU, untilBTU, true);
    const used = peakUsage(reservations, interval);
    return Math.max(0, pool.capacity - used);
  }

  reserve(request) {
    const records = this.#validateReservation(request, [...this.#reservations.values()]);
    const record = records[0];
    this.#reservations.set(record.id, record);
    return freezeReservation(record);
  }

  reserveBatch(requests) {
    if (!Array.isArray(requests) || requests.length === 0) {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, 'reserveBatch 需要非空请求数组。');
    }
    const existing = [...this.#reservations.values()];
    const pending = [];
    const records = [];
    for (const request of requests) {
      const [record] = this.#validateReservation(request, [...existing, ...pending]);
      pending.push(record);
      records.push(record);
    }
    for (const record of records) {
      this.#reservations.set(record.id, record);
    }
    return Object.freeze(records.map(freezeReservation));
  }

  commit(id) {
    identifier(id, 'reservationId');
    const reservation = this.#requireReservation(id);
    if (reservation.state !== RESERVATION_STATE.Active) {
      throw new ResourceError(RESOURCE_REASON.InvalidState, `预留 ${id} 当前不是 active。`, { id, state: reservation.state });
    }
    const pool = this.#requirePool(reservation.poolId);
    reservation.state = RESERVATION_STATE.Committed;
    if (pool.kind === POOL_KIND.Inventory) {
      pool.committed += reservation.amount;
    }
    return freezeReservation(reservation);
  }

  release(id) {
    identifier(id, 'reservationId');
    const reservation = this.#requireReservation(id);
    if (reservation.state === RESERVATION_STATE.Released) {
      throw new ResourceError(RESOURCE_REASON.InvalidState, `预留 ${id} 已经释放。`, { id });
    }
    const pool = this.#requirePool(reservation.poolId);
    if (pool.kind === POOL_KIND.Inventory && reservation.state === RESERVATION_STATE.Committed) {
      throw new ResourceError(RESOURCE_REASON.InvalidState, '库存型已提交预留不能释放。', { id });
    }
    reservation.state = RESERVATION_STATE.Released;
    return freezeReservation(reservation);
  }

  consume({ id, poolId, amount = 1, actionId = '', phaseId = '' }) {
    identifier(id, 'id');
    if (this.#reservations.has(id)) {
      throw new ResourceError(RESOURCE_REASON.DuplicateReservation, `预留 id 重复：${id}`, { id });
    }
    identifier(poolId, 'poolId');
    positiveInteger(amount, 'amount');
    const pool = this.#requirePool(poolId);
    if (pool.kind !== POOL_KIND.Inventory && pool.kind !== POOL_KIND.Instant) {
      throw new ResourceError(RESOURCE_REASON.InvalidPool, '只有库存型或瞬时型资源池可以 consume。', { poolId });
    }
    if (this.available(poolId) < amount) {
      throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 可用量不足。`, {
        poolId,
        requested: amount,
        available: this.available(poolId)
      });
    }
    pool.committed += amount;
    const reservation = Object.freeze({
      id,
      poolId,
      actionId,
      phaseId,
      amount,
      fromBTU: null,
      untilBTU: null,
      state: RESERVATION_STATE.Committed
    });
    this.#reservations.set(id, { ...reservation });
    return reservation;
  }

  snapshot() {
    const pools = [...this.#pools.values()].map((pool) =>
      Object.freeze({
        id: pool.id,
        kind: pool.kind,
        capacity: pool.capacity,
        unit: pool.unit,
        total: pool.total,
        committed: pool.committed,
        available: this.available(pool.id, pool.kind === POOL_KIND.Inventory || pool.kind === POOL_KIND.Instant ? null : 0, pool.kind === POOL_KIND.Inventory || pool.kind === POOL_KIND.Instant ? null : Number.MAX_SAFE_INTEGER)
      })
    );
    return Object.freeze({
      pools: Object.freeze(pools),
      reservations: Object.freeze([...this.#reservations.values()].map(freezeReservation))
    });
  }

  #validateReservation(request, existing) {
    if (!request || typeof request !== 'object') {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, '预留请求必须是对象。');
    }
    const { id, poolId, actionId = '', phaseId = '', amount = 1 } = request;
    identifier(id, 'id');
    identifier(poolId, 'poolId');
    positiveInteger(amount, 'amount');
    if (existing.some((item) => item.id === id)) {
      throw new ResourceError(RESOURCE_REASON.DuplicateReservation, `预留 id 重复：${id}`, { id });
    }
    const pool = this.#requirePool(poolId);
    if (pool.kind === POOL_KIND.Instant) {
      throw new ResourceError(RESOURCE_REASON.InvalidPool, '瞬时型资源使用 consume，不使用 reserve。', { poolId });
    }
    if (pool.kind === POOL_KIND.Exclusive && amount !== 1) {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, '独占型预留的 amount 必须为 1。', { id });
    }
    const interval = normalizeInterval(
      request.fromBTU,
      request.untilBTU,
      pool.kind !== POOL_KIND.Inventory
    );
    const active = existing.filter(
      (item) => item.poolId === poolId && item.state !== RESERVATION_STATE.Released
    );
    if (pool.kind === POOL_KIND.Inventory) {
      const reserved = active
        .filter((item) => item.state === RESERVATION_STATE.Active)
        .reduce((sum, item) => sum + item.amount, 0);
      if (pool.total - pool.committed - reserved < amount) {
        throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 可用量不足。`, {
          poolId,
          requested: amount,
          available: pool.total - pool.committed - reserved
        });
      }
    } else if (pool.kind === POOL_KIND.Exclusive) {
      if (active.some((item) => overlaps(item, interval))) {
        throw new ResourceError(RESOURCE_REASON.ExclusiveConflict, `独占资源 ${poolId} 已被占用。`, { poolId });
      }
    } else {
      const used = peakUsage(active, interval);
      if (used + amount > pool.capacity) {
        throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 在区间内容量不足。`, {
          poolId,
          requested: amount,
          available: pool.capacity - used
        });
      }
    }
    return [
      {
        id,
        poolId,
        actionId,
        phaseId,
        amount,
        fromBTU: interval.fromBTU,
        untilBTU: interval.untilBTU,
        state: RESERVATION_STATE.Active
      }
    ];
  }

  #requirePool(id) {
    const pool = this.#pools.get(id);
    if (!pool) {
      throw new ResourceError(RESOURCE_REASON.UnknownPool, `未知资源池：${id}`, { id });
    }
    return pool;
  }

  #requireReservation(id) {
    const reservation = this.#reservations.get(id);
    if (!reservation) {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, `未知预留：${id}`, { id });
    }
    return reservation;
  }
}

export function createCapabilityProvision({
  id,
  capabilityId,
  providerId,
  status = CAPABILITY_STATUS.Available,
  capacity = 1,
  dependsOn = []
}) {
  identifier(id, 'id');
  identifier(capabilityId, 'capabilityId');
  identifier(providerId, 'providerId');
  if (!Object.values(CAPABILITY_STATUS).includes(status)) {
    throw new ResourceError(RESOURCE_REASON.InvalidCapability, `未知能力状态：${status}`, { status });
  }
  positiveInteger(capacity, 'capacity');
  if (!Array.isArray(dependsOn) || dependsOn.some((item) => typeof item !== 'string' || item.trim() === '')) {
    throw new ResourceError(RESOURCE_REASON.InvalidCapability, 'dependsOn 必须是非空字符串数组。');
  }
  return Object.freeze({
    id,
    capabilityId,
    providerId,
    status,
    capacity,
    dependsOn: Object.freeze([...dependsOn])
  });
}

export class CapabilityProfile {
  #provisions = new Map();

  constructor({ shipId, provisions = [] }) {
    identifier(shipId, 'shipId');
    this.shipId = shipId;
    for (const provision of provisions) {
      if (this.#provisions.has(provision.id)) {
        throw new ResourceError(RESOURCE_REASON.InvalidCapability, `能力提供重复：${provision.id}`, { id: provision.id });
      }
      this.#provisions.set(provision.id, provision);
    }
  }

  resolve(capabilityId) {
    identifier(capabilityId, 'capabilityId');
    const provisions = [...this.#provisions.values()].filter((item) => item.capabilityId === capabilityId);
    if (provisions.length === 0) {
      return Object.freeze({
        capabilityId,
        status: CAPABILITY_STATUS.Unknown,
        available: false,
        reason: 'NO_PROVISION'
      });
    }
    const rank = [CAPABILITY_STATUS.Available, CAPABILITY_STATUS.Degraded, CAPABILITY_STATUS.Restricted, CAPABILITY_STATUS.Unavailable, CAPABILITY_STATUS.Unknown];
    const best = rank.find((status) => provisions.some((item) => item.status === status));
    if (best === CAPABILITY_STATUS.Unknown) {
      return Object.freeze({ capabilityId, status: best, available: false, reason: 'UNKNOWN_PROVISION' });
    }
    return Object.freeze({
      capabilityId,
      status: best,
      available: best === CAPABILITY_STATUS.Available || best === CAPABILITY_STATUS.Degraded,
      reason: null
    });
  }

  snapshot() {
    return Object.freeze([...this.#provisions.values()].map((item) => Object.freeze({ ...item, dependsOn: Object.freeze([...item.dependsOn]) })));
  }
}

export { POOL_KIND, RESERVATION_STATE, CAPABILITY_STATUS, RESOURCE_REASON, ResourceError };
