const ENEMY_ABILITIES = Object.freeze({
  laser: Object.freeze({ id: 'laser', name: '激光炮', element: 'charge', cost: 1, shape: 'beam', length: 5, width: 0.6, power: 10, range: 5, mode: 'damage' }),
  missile: Object.freeze({ id: 'missile', name: '导弹', element: 'heat', cost: 1, shape: 'circle', radius: 1.6, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1 }),
  plasma: Object.freeze({ id: 'plasma', name: '等离子炮', element: 'heat', cost: 2, shape: 'circle', radius: 1.8, power: 18, range: 7, mode: 'damage_stab', stabLoss: 1 }),
});

const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
const pointSegmentDistance = (p, a, b) => {
  const dx = b.x - a.x, dy = b.y - a.y;
  const length2 = dx * dx + dy * dy;
  const t = length2 === 0 ? 0 : Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / length2));
  return Math.hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy));
};
const circleRectOverlap = (cx, cy, radius, x, y) => {
  const nx = Math.max(x, Math.min(cx, x + 1));
  const ny = Math.max(y, Math.min(cy, y + 1));
  return (cx - nx) ** 2 + (cy - ny) ** 2 <= radius ** 2;
};
const segmentsIntersect = (a, b, c, d) => {
  const denominator = (b.x - a.x) * (d.y - c.y) - (b.y - a.y) * (d.x - c.x);
  if (Math.abs(denominator) < 1e-9) return false;
  const t = ((c.x - a.x) * (d.y - c.y) - (c.y - a.y) * (d.x - c.x)) / denominator;
  const u = ((c.x - a.x) * (b.y - a.y) - (c.y - a.y) * (b.x - a.x)) / denominator;
  return t >= 0 && t <= 1 && u >= 0 && u <= 1;
};
const segmentSegmentDistance = (a, b, c, d) => {
  if (segmentsIntersect(a, b, c, d)) return 0;
  return Math.min(
    pointSegmentDistance(a, c, d), pointSegmentDistance(b, c, d),
    pointSegmentDistance(c, a, b), pointSegmentDistance(d, a, b),
  );
};
const capsuleRectOverlap = (a, b, radius, x, y) => {
  const corners = [{ x, y }, { x: x + 1, y }, { x: x + 1, y: y + 1 }, { x, y: y + 1 }];
  const inside = (p) => p.x >= x && p.x <= x + 1 && p.y >= y && p.y <= y + 1;
  if (inside(a) || inside(b)) return true;
  for (let index = 0; index < 4; index++) {
    if (segmentSegmentDistance(a, b, corners[index], corners[(index + 1) % 4]) <= radius) return true;
  }
  return false;
};

function computeAim(enemy, player, skill, grid) {
  const origin = { x: enemy.position.x + 0.5, y: enemy.position.y + 0.5 };
  const target = { x: player.position.x + 0.5, y: player.position.y + 0.5 };
  if (skill.shape === 'circle') {
    let dx = target.x - origin.x, dy = target.y - origin.y;
    const d = Math.hypot(dx, dy);
    if (d > skill.range && d > 0) { dx = dx / d * skill.range; dy = dy / d * skill.range; }
    return { kind: 'circle', center: { x: origin.x + dx, y: origin.y + dy }, radius: skill.radius };
  }
  let dx = target.x - origin.x, dy = target.y - origin.y;
  let d = Math.hypot(dx, dy);
  if (d < 0.001) { dx = 1; dy = 0; d = 1; }
  const ux = dx / d, uy = dy / d;
  const maxLength = skill.length;
  let blocked = maxLength;
  for (let t = 0.2; t <= maxLength; t += 0.2) {
    const point = { x: origin.x + ux * t, y: origin.y + uy * t };
    const cell = { x: Math.floor(point.x), y: Math.floor(point.y) };
    if (!grid.isInside(cell) || grid.isBlocked(cell)) { blocked = Math.max(0, t - 0.2); break; }
  }
  const length = Math.max(0.35, Math.min(maxLength, d, blocked));
  return { kind: 'beam', a: origin, b: { x: origin.x + ux * length, y: origin.y + uy * length }, width: skill.width };
}

function coveredCells(aim, grid) {
  const cells = [];
  for (let y = 0; y < grid.height; y++) {
    for (let x = 0; x < grid.width; x++) {
      const hit = aim.kind === 'circle'
        ? circleRectOverlap(aim.center.x, aim.center.y, aim.radius, x, y)
        : capsuleRectOverlap(aim.a, aim.b, aim.width / 2, x, y);
      if (hit) cells.push({ x, y });
    }
  }
  return cells;
}

function deepFreeze(value) {
  if (Array.isArray(value)) { value.forEach(deepFreeze); return Object.freeze(value); }
  if (value && typeof value === 'object') { Object.values(value).forEach(deepFreeze); return Object.freeze(value); }
  return value;
}

/** Pure enemy attack/Telegraph selection; the returned target is a locked snapshot. */
export function planLegacyEnemyAttack({ enemy, player, grid } = {}) {
  if (!enemy || !player || !grid?.hasLineOfSight) return null;
  const distanceInTiles = Math.max(Math.abs(enemy.position.x - player.position.x), Math.abs(enemy.position.y - player.position.y));
  if (distanceInTiles > (enemy.vision ?? 0) || !grid.hasLineOfSight(enemy.position, player.position)) return null;
  const resources = enemy.resources ?? {};
  const available = (enemy.skillIds ?? [])
    .map((id) => ENEMY_ABILITIES[id])
    .filter((skill) => skill && (resources[skill.element] ?? 0) >= skill.cost)
    .sort((a, b) => b.power - a.power);
  for (const skill of available) {
    const aim = computeAim(enemy, player, skill, grid);
    const tiles = coveredCells(aim, grid);
    if (!tiles.some((tile) => tile.x === player.position.x && tile.y === player.position.y)) continue;
    let damage = skill.power * (enemy.stability === 2 ? 0.7 : 1);
    if (player.mode === 'mecha') damage *= 0.8;
    if (player.tacticalState?.guarding) damage *= 0.7;
    damage = Math.max(1, Math.round(damage));
    return deepFreeze({
      enemyId: enemy.id,
      skillId: skill.id,
      skillName: skill.name,
      element: skill.element,
      cost: skill.cost,
      damage,
      stabilityLoss: skill.stabLoss ?? 0,
      targetId: player.id,
      lockedTargetPosition: { ...player.position },
      aim,
      coveredTiles: tiles,
    });
  }
  return null;
}

export { ENEMY_ABILITIES };


export { computeAim as computeLegacySkillAim, coveredCells as getCoveredGridCells };
