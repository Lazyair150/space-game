import { computeLegacySkillAim, getCoveredGridCells } from './enemy-attack-planning.js';

export const LEGACY_PLAYER_SKILLS = Object.freeze([
  { id: 'arc', name: '电弧', element: 'charge', cost: 1, shape: 'beam', length: 5, width: 0.8, power: 24, range: 5, mode: 'damage', bonusVs: 'coolant', bonusMul: 1.5 },
  { id: 'blink', name: '相位闪现', element: 'charge', cost: 1, shape: 'beam', length: 4, width: 0.9, power: 18, range: 4, mode: 'dash' },
  { id: 'emp', name: '电磁脉冲', element: 'charge', cost: 2, shape: 'circle', radius: 2, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1 },
  { id: 'storm', name: '雷暴', element: 'charge', cost: 3, shape: 'circle', radius: 3, power: 44, range: 7, mode: 'damage' },
  { id: 'flame', name: '火焰喷射', element: 'heat', cost: 1, shape: 'beam', length: 6, width: 1, power: 30, range: 6, mode: 'damage_scorch', scorch: true },
  { id: 'incendiary', name: '燃烧弹', element: 'heat', cost: 2, shape: 'circle', radius: 2, power: 24, range: 7, mode: 'damage_scorch', scorch: true },
  { id: 'core', name: '熔核炮', element: 'heat', cost: 4, shape: 'circle', radius: 2.5, power: 56, range: 9, mode: 'damage_knockback', knockback: 2 },
  { id: 'vent', name: '泄压', element: 'heat', cost: 0, shape: 'circle', radius: 2, power: 8, range: 0, mode: 'vent', heatRelief: 2 },
].map((skill) => Object.freeze(skill)));

const freeze = (value) => {
  if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
  if (value && typeof value === 'object') { Object.values(value).forEach(freeze); return Object.freeze(value); }
  return value;
};

export function planLegacyPlayerSkill({ player, skillId, targetCell = null, enemies = [], grid } = {}) {
  if (!player || !grid || !Array.isArray(enemies)) throw new TypeError('Player skill planner requires player, enemies and grid.');
  if (player.mode === 'mecha') return null;
  const skill = LEGACY_PLAYER_SKILLS.find((entry) => entry.id === skillId);
  if (!skill || !(player.skillIds ?? []).includes(skillId)) return null;
  if ((player.resources?.[skill.element] ?? 0) < skill.cost) return null;
  if (skill.id !== 'vent' && (!Number.isInteger(targetCell?.x) || !Number.isInteger(targetCell?.y)
    || !grid.isInside(targetCell))) return null;

  const aimTarget = skill.id === 'vent'
    ? player.position
    : { x: targetCell.x, y: targetCell.y };
  if (skill.id !== 'vent'
    && Math.max(Math.abs(aimTarget.x - player.position.x), Math.abs(aimTarget.y - player.position.y)) > skill.range) return null;
  const aim = computeLegacySkillAim(player, { position: aimTarget }, skill, grid);
  if (!aim) return null;
  const coveredTiles = getCoveredGridCells(aim, grid);
  const targets = skill.id === 'vent'
    ? enemies.filter((unit) => coveredTiles.some((tile) => tile.x === unit.position.x && tile.y === unit.position.y))
    : enemies.filter((unit) => unit.status !== 'destroyed'
      && coveredTiles.some((tile) => tile.x === unit.position.x && tile.y === unit.position.y));

  const targetEffects = targets.map((target) => {
    const terrain = grid.terrainAt(target.position);
    const bonus = skill.bonusVs && terrain?.kind === skill.bonusVs ? skill.bonusMul : 1;
    let damage = Math.round(skill.power * bonus);
    if (player.stability === 2) damage = Math.round(damage * 0.7);
    if (target.mode === 'mecha') damage = Math.round(damage * 0.8);
    return freeze({
      targetId: target.id,
      damage: Math.max(1, damage),
      stabilityLoss: skill.stabLoss ?? 0,
      knockback: skill.mode === 'damage_knockback' ? skill.knockback : 0,
    });
  });

  let dashLanding = null;
  if (skill.mode === 'dash' && aim.kind === 'beam') {
    const dx = Math.sign(aim.b.x - aim.a.x), dy = Math.sign(aim.b.y - aim.a.y);
    const steps = Math.max(1, Math.floor(Math.hypot(aim.b.x - aim.a.x, aim.b.y - aim.a.y)));
    const occupied = new Set(enemies.filter((unit) => unit.status !== 'destroyed')
      .map((unit) => `${unit.position.x},${unit.position.y}`));
    dashLanding = { ...player.position };
    for (let step = 1; step <= steps; step++) {
      const next = { x: player.position.x + dx * step, y: player.position.y + dy * step };
      if (!grid.isInside(next) || grid.isBlocked(next) || occupied.has(`${next.x},${next.y}`)) break;
      dashLanding = next;
    }
  }

  return freeze({
    skillId,
    name: skill.name,
    element: skill.element,
    cost: skill.cost,
    aim,
    coveredTiles,
    targetEffects,
    scorchTiles: skill.scorch ? coveredTiles : [],
    dashLanding,
    heatRelief: skill.heatRelief ?? 0,
  });
}
