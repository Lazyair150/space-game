import test from 'node:test';
import assert from 'node:assert/strict';
import { BattleSim, createSimConfig, createSkill } from '../src/battle/battle-sim.js';
import { createWeapon } from '../src/battle/combat.js';

function sim() {
  return new BattleSim({
    battleId: 't',
    config: createSimConfig({ roundLength: 20, phases: ['Launch', 'Impact'] }),
    ships: [
      { id: 'A', team: 'A', position: { x: 2, y: 2 }, hull: 30, shield: 0, weapon: createWeapon({ id: 'w', damage: 12, shieldDamage: 0, range: 5, projectileBTU: 0 }) },
      { id: 'B', team: 'B', position: { x: 4, y: 2 }, hull: 40, shield: 0 },
    ],
  });
}

test('同一 Impact 批次内的弹体与技能读取同一战前快照并一起结算', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 16, shieldDamage: 0, range: 5 });
  battle.markSkillReady('A', skill);
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  battle.step();
  battle.step();
  const applied = battle.trace.filter((entry) => entry.kind === 'damage.applied');
  assert.equal(applied.length, 1);
  assert.equal(applied[0].damage, 28);
});

test('技能 Ready 在排程后消耗，不能重复释放', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 5, shieldDamage: 0, range: 5 });
  battle.markSkillReady('A', skill);
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  assert.throws(
    () => battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 1 }),
    /尚未 Ready/,
  );
});

test('释放时重新检查射程，目标离开后取消', () => {
  const battle = sim();
  const skill = createSkill({ id: 's', damage: 16, shieldDamage: 0, range: 2 });
  battle.markSkillReady('A', skill);
  battle.scheduleSkill({ shipId: 'A', targetId: 'B', skill, btu: 0 });
  battle.getShip('B').position = { x: 10, y: 2 };
  battle.scheduleWeapon({ attackerId: 'A', targetId: 'B', btu: 0 });
  battle.step();
  battle.step();
  assert.equal(battle.trace.some((entry) => entry.kind === 'skill.outOfRange'), true);
  assert.equal(battle.trace.some((entry) => entry.kind === 'skill.released'), false);
});
