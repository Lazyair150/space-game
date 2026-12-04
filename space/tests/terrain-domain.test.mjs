import test from 'node:test';
import assert from 'node:assert/strict';
import { createTerrainBoard, getTerrainDefinition, TERRAIN_KINDS, hasTerrainLineOfSight, replaceTerrainCells } from '../src/battle/terrain-domain.js';

test('Space terrain catalog preserves six original terrain identities and effects', () => {
  assert.deepEqual(TERRAIN_KINDS, ['deck', 'grate', 'coolant', 'scorched', 'crate', 'wall']);
  assert.deepEqual(getTerrainDefinition('deck').regen, { charge: 1, heat: 1 });
  assert.deepEqual(getTerrainDefinition('grate').regen, { charge: 2, heat: 0 });
  assert.deepEqual(getTerrainDefinition('coolant').regen, { charge: 1, heat: -1 });
  assert.deepEqual(getTerrainDefinition('scorched').regen, { charge: 0, heat: 2 });
  assert.equal(getTerrainDefinition('crate').blocksLineOfSight, true);
  assert.equal(getTerrainDefinition('wall').blocksMovement, true);
  assert.throws(() => getTerrainDefinition('unknown'), { code: 'UNKNOWN_TERRAIN_KIND' });
});

test('TerrainBoard provides immutable per-cell movement, sight and resource semantics', () => {
  const board = createTerrainBoard({
    id: 'scenario-board',
    cells: [[{ kind: 'deck' }, { kind: 'crate' }], [{ kind: 'coolant' }, { kind: 'scorched' }]],
  });
  assert.equal(board.width, 2);
  assert.equal(board.height, 2);
  assert.equal(board.blocksMovement({ x: 1, y: 0 }), true);
  assert.equal(board.blocksLineOfSight({ x: 1, y: 0 }), true);
  assert.equal(board.blocksMovement({ x: 0, y: 1 }), false);
  assert.deepEqual(board.cellAt({ x: 0, y: 1 }).resourceEffects, { charge: 1, heat: -1 });
  assert.equal(board.cellAt({ x: 1, y: 1 }).effects.includes('fire-skill-may-create-scorch'), true);
  assert.equal(board.cellAt({ x: 8, y: 8 }), null);
  assert.equal(Object.isFrozen(board.cells[0][1]), true);
  assert.throws(() => { board.cells[0][0].kind = 'wall'; }, TypeError);
  assert.throws(() => createTerrainBoard({ id: 'bad', cells: [[{ kind: 'deck' }], []] }), /rectangular/);
});


test('terrain line of sight uses wall/crate blockers but ignores endpoint cells', () => {
  const board = createTerrainBoard({
    id: 'los',
    cells: [
      [{ kind: 'deck' }, { kind: 'wall' }, { kind: 'deck' }],
      [{ kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }],
    ],
  });
  assert.equal(hasTerrainLineOfSight(board, { x: 0, y: 0 }, { x: 2, y: 0 }), false);
  assert.equal(hasTerrainLineOfSight(board, { x: 0, y: 1 }, { x: 2, y: 1 }), true);
  assert.equal(hasTerrainLineOfSight(board, { x: 0, y: 0 }, { x: 1, y: 0 }), true);
  assert.equal(hasTerrainLineOfSight(board, { x: -1, y: 0 }, { x: 2, y: 0 }), false);
});


test('dynamic terrain replacement publishes a new immutable board and preserves unchanged cells', () => {
  const board = createTerrainBoard({
    id: 'dynamic',
    cells: [[{ kind: 'deck' }, { kind: 'grate' }, { kind: 'crate' }]],
  });
  const scorched = replaceTerrainCells(board, [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }], 'scorched', {
    onlyKinds: ['deck', 'grate', 'coolant'],
  });
  assert.equal(board.cellAt({ x: 0, y: 0 }).kind, 'deck');
  assert.equal(scorched.cellAt({ x: 0, y: 0 }).kind, 'scorched');
  assert.deepEqual(scorched.cellAt({ x: 0, y: 0 }).resourceEffects, { charge: 0, heat: 2 });
  assert.equal(scorched.cellAt({ x: 1, y: 0 }).kind, 'scorched');
  assert.equal(scorched.cellAt({ x: 2, y: 0 }).kind, 'crate');
  assert.equal(Object.isFrozen(scorched.cells[0][0]), true);
  assert.notEqual(scorched, board);
});
