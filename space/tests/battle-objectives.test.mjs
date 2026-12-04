import test from 'node:test';
import assert from 'node:assert/strict';
import { projectObjectives } from '../src/battle/objectives.js';

const definition = {
  id: 'clear-hostiles',
  kind: 'eliminate-faction',
  faction: 'enemy',
  requiredCount: 3,
  title: '清除敌方单位',
};

test('objective progress is deterministically rebuilt from anonymous destruction facts', () => {
  const facts = [
    { kind: 'enemy.destroyed', count: 1, btu: 4 },
    { kind: 'damage.dealt', damage: 99, btu: 5 },
    { kind: 'enemy.destroyed', count: 1, btu: 8 },
  ];
  const result = projectObjectives([definition], facts);
  assert.deepEqual(result[0], {
    ...definition, progress: 2, remaining: 1, state: 'active',
  });
});

test('objective progress clamps at its requirement', () => {
  const result = projectObjectives([definition], [
    { kind: 'enemy.destroyed', count: 4 },
  ]);
  assert.equal(result[0].progress, 3);
  assert.equal(result[0].remaining, 0);
  assert.equal(result[0].state, 'completed');
});

test('player-faction elimination counts only friendly destruction facts', () => {
  const result = projectObjectives([{
    id: 'protect-player', kind: 'eliminate-faction', faction: 'player', requiredCount: 1,
  }], [
    { kind: 'enemy.destroyed', count: 3 },
    { kind: 'ship.destroyed', ids: ['A-1'] },
  ]);
  assert.equal(result[0].progress, 1);
});

test('unsupported objective kinds remain explicit and do not invent progress', () => {
  const result = projectObjectives([{
    id: 'hold-reactor', kind: 'hold-position', requiredCount: 2,
  }], [{ kind: 'enemy.destroyed', count: 2 }]);
  assert.equal(result[0].state, 'unsupported');
  assert.equal(result[0].progress, 0);
});

test('objective projection validates inputs and returns immutable output', () => {
  assert.throws(() => projectObjectives({}, []), /array/);
  assert.throws(() => projectObjectives([{ id: '' }], []), /stable/);
  const result = projectObjectives([definition], []);
  assert.equal(Object.isFrozen(result), true);
  assert.equal(Object.isFrozen(result[0]), true);
  assert.equal(definition.progress, undefined);
});


test('unsupported faction semantics remain explicit', () => {
  const result = projectObjectives([{
    id: 'unknown-faction', kind: 'eliminate-faction', faction: 'neutral', requiredCount: 1,
  }], [{ kind: 'enemy.destroyed', count: 1 }]);
  assert.equal(result[0].state, 'unsupported');
  assert.equal(result[0].progress, 0);
});


test('objective facts are complete beyond the HUD log window and deduplicate destroyed identities', async () => {
  const { projectObjectiveFacts } = await import('../src/battle/objectives.js');
  const trace = Array.from({ length: 125 }, (_, index) => ({ kind: 'round.started', btu: index }));
  trace.push(
    { kind: 'ship.destroyed', ids: ['B-1'], btu: 126 },
    { kind: 'ship.destroyed', ids: ['B-1'], btu: 127 },
    { kind: 'ship.destroyed', ids: ['A-1'], btu: 128 },
  );
  const facts = projectObjectiveFacts(trace, [
    { id: 'A-1', team: 'A' }, { id: 'B-1', team: 'B' },
  ], 'A');
  assert.deepEqual(facts, [
    { kind: 'enemy.destroyed', count: 1, btu: 126 },
    { kind: 'ship.destroyed', ids: ['A-1'], btu: 128 },
  ]);
  assert.equal(JSON.stringify(facts).includes('B-1'), false);
  assert.equal(Object.isFrozen(facts[1].ids), true);
});


test('objective facts are symmetric for the opposing team perspective', async () => {
  const { projectObjectiveFacts } = await import('../src/battle/objectives.js');
  const facts = projectObjectiveFacts([
    { kind: 'ship.destroyed', ids: ['A-1', 'B-1', 'B-1'], btu: 9 },
  ], [{ id: 'A-1', team: 'A' }, { id: 'B-1', team: 'B' }], 'B');
  assert.deepEqual(facts, [
    { kind: 'ship.destroyed', ids: ['B-1'], btu: 9 },
    { kind: 'enemy.destroyed', count: 1, btu: 9 },
  ]);
});


test('sequence objectives unlock stages in order and preserve aggregate progress', async () => {
  const { projectObjectives } = await import('../src/battle/objectives.js');
  const sequence = {
    id: 'mission-chain',
    kind: 'sequence',
    title: '夺回空间站',
    stages: [
      { id: 'outer-defense', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 2, title: '清除外围守卫' },
      { id: 'station-guard', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1, title: '击败站内守卫' },
    ],
  };
  const first = projectObjectives([sequence], [
    { kind: 'enemy.destroyed', count: 1, btu: 2 },
  ])[0];
  assert.equal(first.state, 'active');
  assert.equal(first.progress, 1);
  assert.equal(first.activeStage.id, 'outer-defense');
  assert.equal(first.stages[1].state, 'locked');

  const complete = projectObjectives([sequence], [
    { kind: 'enemy.destroyed', count: 2, btu: 2 },
    { kind: 'enemy.destroyed', count: 1, btu: 7 },
  ])[0];
  assert.equal(complete.state, 'completed');
  assert.equal(complete.progress, 3);
  assert.equal(complete.remaining, 0);
  assert.equal(complete.activeStage, null);
  assert.deepEqual(complete.stages.map((stage) => stage.state), ['completed', 'completed']);
});

test('sequence stages cannot consume destruction facts from before they unlock', async () => {
  const { projectObjectives } = await import('../src/battle/objectives.js');
  const sequence = {
    id: 'timed-chain', kind: 'sequence', stages: [
      { id: 'a', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1 },
      { id: 'b', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1 },
    ],
  };
  const result = projectObjectives([sequence], [
    { kind: 'enemy.destroyed', count: 1, btu: 1 },
  ])[0];
  assert.equal(result.stages[0].state, 'completed');
  assert.equal(result.stages[1].state, 'active');
  assert.equal(result.stages[1].progress, 0);
  assert.equal(result.activeStage.id, 'b');
});

test('one anonymous destruction batch can be consumed across adjacent stages', async () => {
  const { projectObjectives } = await import('../src/battle/objectives.js');
  const result = projectObjectives([{
    id: 'batch-chain', kind: 'sequence', stages: [
      { id: 'a', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1 },
      { id: 'b', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 2 },
    ],
  }], [{ kind: 'enemy.destroyed', count: 3, btu: 4 }])[0];
  assert.equal(result.state, 'completed');
  assert.deepEqual(result.stages.map((stage) => stage.progress), [1, 2]);
});

test('malformed or duplicate sequence stages fail closed', async () => {
  const { projectObjectives } = await import('../src/battle/objectives.js');
  const result = projectObjectives([{
    id: 'invalid-chain', kind: 'sequence', stages: [
      { id: 'same', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1 },
      { id: 'same', kind: 'collect', faction: 'enemy', requiredCount: 1 },
    ],
  }], [{ kind: 'enemy.destroyed', count: 5 }])[0];
  assert.equal(result.state, 'unsupported');
  assert.equal(result.progress, 0);
  assert.equal(result.activeStage, null);
});


test('sequence stages cannot reinterpret an earlier faction fact as another faction', async () => {
  const { projectObjectives } = await import('../src/battle/objectives.js');
  const result = projectObjectives([{
    id: 'mixed-chain', kind: 'sequence', stages: [
      { id: 'enemy-stage', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1 },
      { id: 'player-stage', kind: 'eliminate-faction', faction: 'player', requiredCount: 1 },
    ],
  }], [
    { kind: 'enemy.destroyed', count: 3, btu: 1 },
  ])[0];
  assert.equal(result.stages[0].state, 'completed');
  assert.equal(result.stages[1].state, 'active');
  assert.equal(result.stages[1].progress, 0);
});
