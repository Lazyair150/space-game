import test from 'node:test';
import assert from 'node:assert/strict';
import { evaluateMissionOutcome } from '../src/battle/mission-outcome.js';

const objectives = [
  { id: 'clear-hostiles', state: 'completed' },
  { id: 'protect-player', state: 'active' },
  { id: 'disable-reactor', state: 'active' },
];

test('all success policy waits for every objective', () => {
  const policy = { success: { mode: 'all', objectiveIds: ['clear-hostiles', 'disable-reactor'] } };
  assert.equal(evaluateMissionOutcome(policy, objectives).state, 'active');
  assert.deepEqual(evaluateMissionOutcome(policy, [
    objectives[0], { id: 'disable-reactor', state: 'completed' },
  ]), {
    state: 'success', reason: 'success-condition-met',
    objectiveIds: ['clear-hostiles', 'disable-reactor'],
  });
});

test('any success policy completes when one configured objective completes', () => {
  const result = evaluateMissionOutcome(
    { success: { mode: 'any', objectiveIds: ['clear-hostiles', 'disable-reactor'] } },
    objectives,
  );
  assert.equal(result.state, 'success');
  assert.deepEqual(result.objectiveIds, ['clear-hostiles']);
});

test('failure objective takes precedence over simultaneous success', () => {
  const result = evaluateMissionOutcome({
    success: { mode: 'all', objectiveIds: ['clear-hostiles'] },
    failure: { objectiveIds: ['protect-player'] },
  }, [
    { id: 'clear-hostiles', state: 'completed' },
    { id: 'protect-player', state: 'completed' },
  ]);
  assert.equal(result.state, 'failure');
  assert.deepEqual(result.objectiveIds, ['protect-player']);
});

test('missing policy and unknown references fail closed', () => {
  assert.deepEqual(evaluateMissionOutcome(null, objectives), {
    state: 'unsupported', reason: 'policy-missing', objectiveIds: [],
  });
  assert.equal(evaluateMissionOutcome({
    success: { mode: 'all', objectiveIds: ['missing'] },
  }, objectives).reason, 'objective-reference-missing');
});

test('unsupported referenced objective blocks outcome evaluation', () => {
  const result = evaluateMissionOutcome({
    success: { mode: 'any', objectiveIds: ['unsupported'] },
  }, [{ id: 'unsupported', state: 'unsupported' }]);
  assert.equal(result.state, 'unsupported');
  assert.equal(result.reason, 'objective-reference-unsupported');
});

test('invalid policy and duplicate objective references are rejected', () => {
  assert.equal(evaluateMissionOutcome({
    success: { mode: 'sometimes', objectiveIds: ['clear-hostiles'] },
  }, objectives).reason, 'policy-invalid');
  assert.equal(evaluateMissionOutcome({
    success: { mode: 'all', objectiveIds: ['clear-hostiles', 'clear-hostiles'] },
  }, objectives).reason, 'policy-invalid');
});

test('terminal outcome remains sticky when later inputs disagree', () => {
  const previous = Object.freeze({
    state: 'success', reason: 'success-condition-met', objectiveIds: ['clear-hostiles'],
  });
  const result = evaluateMissionOutcome({
    success: { mode: 'all', objectiveIds: ['disable-reactor'] },
    failure: { objectiveIds: ['protect-player'] },
  }, [
    { id: 'disable-reactor', state: 'active' },
    { id: 'protect-player', state: 'completed' },
  ], previous);
  assert.deepEqual(result, previous);
  assert.notEqual(result, previous);
  assert.equal(Object.isFrozen(result.objectiveIds), true);
});

test('invalid objective projections fail closed', () => {
  assert.equal(evaluateMissionOutcome({
    success: { mode: 'any', objectiveIds: ['clear-hostiles'] },
  }, [{ id: 'clear-hostiles', state: 'unknown' }]).reason, 'objective-state-invalid');
  assert.equal(evaluateMissionOutcome({
    success: { mode: 'all', objectiveIds: ['clear-hostiles'] },
  }, [{ id: 'clear-hostiles', state: 'completed' }, { id: 'clear-hostiles', state: 'active' }]).reason, 'objective-set-invalid');
});
