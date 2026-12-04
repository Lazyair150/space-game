import test from 'node:test';
import assert from 'node:assert/strict';
import { projectMissionRewards } from '../src/battle/mission-rewards.js';

const success = Object.freeze({ state: 'success', objectiveIds: ['clear-hostiles'] });

test('successful outcome produces deterministic typed reward claims without granting them', () => {
  const definitions = [
    { id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 120 },
    { id: 'unlock-arc', kind: 'unlock', targetId: 'skill:arc' },
    { id: 'extra-loadout-slot', kind: 'capacity', targetId: 'skill-loadout-slots', quantity: 1 },
  ];
  const first = projectMissionRewards('mission-07', success, definitions);
  const second = projectMissionRewards('mission-07', success, definitions);
  assert.equal(first.state, 'ready');
  assert.equal(first.reason, 'success-rewards-ready');
  assert.deepEqual(first.claims, [
    { id: 'credit-cache', claimId: 'mission-07:credit-cache', kind: 'currency', targetId: 'credits', quantity: 120 },
    { id: 'unlock-arc', claimId: 'mission-07:unlock-arc', kind: 'unlock', targetId: 'skill:arc' },
    { id: 'extra-loadout-slot', claimId: 'mission-07:extra-loadout-slot', kind: 'capacity', targetId: 'skill-loadout-slots', quantity: 1 },
  ]);
  assert.deepEqual(second, first);
  assert.equal(Object.isFrozen(first), true);
  assert.equal(Object.isFrozen(first.claims), true);
  assert.equal(Object.isFrozen(first.claims[0]), true);
});

test('failure outcome never creates reward claims', () => {
  const result = projectMissionRewards('mission-07', { state: 'failure' }, [
    { id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 120 },
  ]);
  assert.deepEqual(result, {
    state: 'none', reason: 'mission-failed', claims: [],
  });
});

test('active and unsupported outcomes cannot prepare rewards', () => {
  assert.equal(projectMissionRewards('mission-07', { state: 'active' }, []).state, 'pending');
  assert.equal(projectMissionRewards('mission-07', { state: 'unsupported' }, []).state, 'unsupported');
});

test('successful outcome with no authored rewards is explicit and empty', () => {
  assert.deepEqual(projectMissionRewards('mission-07', success, []), {
    state: 'none', reason: 'no-rewards-authored', claims: [],
  });
});

test('invalid reward tables fail atomically instead of partially preparing claims', () => {
  const invalidTables = [
    [{ id: 'bad', kind: 'mystery', targetId: 'x' }],
    [{ id: 'bad', kind: 'currency', targetId: 'credits', quantity: 0 }],
    [{ id: 'bad', kind: 'capacity', targetId: 'slots', quantity: 1.5 }],
    [{ id: 'bad', kind: 'unlock', targetId: 'skill:x', quantity: 1 }],
    [{ id: 'same', kind: 'currency', targetId: 'credits', quantity: 1 },
      { id: 'same', kind: 'currency', targetId: 'credits', quantity: 2 }],
  ];
  for (const table of invalidTables) {
    const result = projectMissionRewards('mission-07', success, table);
    assert.equal(result.state, 'unsupported');
    assert.equal(result.reason, 'reward-definition-unsupported');
    assert.deepEqual(result.claims, []);
  }
});

test('invalid mission identity and reward table shape fail closed', () => {
  assert.equal(projectMissionRewards('', success, []).reason, 'mission-id-invalid');
  assert.equal(projectMissionRewards('mission-07', success, {}).reason, 'reward-definitions-invalid');
  assert.equal(projectMissionRewards('mission-07', null, []).reason, 'mission-outcome-invalid');
});
