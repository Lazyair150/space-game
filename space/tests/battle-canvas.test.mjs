import test from 'node:test';
import assert from 'node:assert/strict';
import { renderBattleCanvas } from '../src/presentation/battle-canvas.js';

test('canvas presentation renders terrain, ships, Telegraph cells and preview path from read model', () => {
  const calls = [];
  const ctx = new Proxy({}, {
    set(target, key, value) { target[key] = value; return true; },
    get(target, key) {
      if (key in target) return target[key];
      return (...args) => calls.push([key, ...args]);
    },
  });
  const view = {
    battle: {
      board: {
        width: 2, height: 1,
        cells: [[
          { kind: 'deck', blocksMovement: false, blocksLineOfSight: false },
          { kind: 'wall', blocksMovement: true, blocksLineOfSight: true },
        ]],
      },
      ships: [
        { id: 'player', team: 'A', position: { x: 0, y: 0 }, tacticalState: null },
        { id: 'enemy', team: 'B', position: { x: 1, y: 0 }, tacticalState: {
          telegraph: { coveredTiles: [{ x: 0, y: 0 }] },
        } },
      ],
    },
  };
  const size = renderBattleCanvas(ctx, view, {
    tileSize: 32,
    previewPath: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    selectedShipId: 'player',
  });
  assert.deepEqual(size, { width: 64, height: 32 });
  assert.ok(calls.some(([name]) => name === 'clearRect'));
  assert.ok(calls.some(([name]) => name === 'fillText'));
  assert.ok(calls.some(([name]) => name === 'setLineDash'));
  assert.ok(calls.filter(([name]) => name === 'fillRect').length >= 3);
});

test('Canvas renders a team-projected projectile trail and impact marker', () => {
  const calls = [];
  const ctx = new Proxy({}, {
    set(target, key, value) { target[key] = value; return true; },
    get(target, key) { return key in target ? target[key] : (...args) => calls.push([key, ...args]); },
  });
  renderBattleCanvas(ctx, {
    battle: {
      board: { width: 3, height: 1, cells: [[
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'deck', blocksLineOfSight: false },
      ]] },
      ships: [],
      projectiles: [{
        id: 'p1',
        incoming: false,
        originPosition: { x: 0, y: 0 },
        position: { x: 1, y: 0 },
      }],
    },
  }, { tileSize: 20 });
  assert.ok(calls.some(([name]) => name === 'lineTo'));
  assert.ok(calls.some(([name]) => name === 'arc'));
  assert.ok(calls.some(([name]) => name === 'fill'));
});

test('Canvas renders recent team-safe projectile outcomes and ignores stale events', () => {
  const calls = [];
  const ctx = new Proxy({}, {
    set(target, key, value) { target[key] = value; return true; },
    get(target, key) { return key in target ? target[key] : (...args) => calls.push([key, ...args]); },
  });
  renderBattleCanvas(ctx, {
    battle: {
      btu: 8,
      board: { width: 3, height: 1, cells: [[
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'deck', blocksLineOfSight: false },
      ]] },
      ships: [
        { id: 'A-1', team: 'A', position: { x: 0, y: 0 } },
        { id: 'B-1', team: 'B', position: { x: 2, y: 0 } },
      ],
      projectiles: [],
    },
    combatLog: [
      { kind: 'projectile.intercepted', shipId: 'A-1', btu: 8 },
      { kind: 'projectile.blocked', blockedAt: { x: 1, y: 0 }, btu: 8 },
      { kind: 'projectile.struck-ship', position: { x: 2, y: 0 }, btu: 7 },
      { kind: 'damage.dealt', position: { x: 1, y: 0 }, btu: 8 },
      { kind: 'damage.received', targetId: 'A-1', btu: 8 },
      { kind: 'projectile.missed', shipId: 'A-1', btu: 8 },
      { kind: 'projectile.lock-lost', shipId: 'A-1', btu: 8 },
      { kind: 'interception.unavailable', shipId: 'A-1', btu: 8 },
      { kind: 'projectile.lock-lost', shipId: 'A-1', btu: 6 },
    ],
  }, { tileSize: 20 });
  const glyphs = calls.filter(([name]) => name === 'fillText').map(([, value]) => value);
  assert.equal(glyphs.filter((value) => value === '✓').length, 2,
    'successful interception and visible damage impact get positive markers');
  assert.equal(glyphs.filter((value) => value === '×').length, 2, 'blocked and struck projectiles get impact markers');
  assert.equal(glyphs.filter((value) => value === '!').length, 4,
    'damage, miss, lock loss and unavailable interception receive warning markers');
  assert.equal(glyphs.includes('A-1') && glyphs.includes('B-1'), true);
  assert.equal(calls.filter(([name]) => name === 'arc').length, 10,
    'two ship markers plus eight recent event rings are drawn; stale lock loss is omitted');
});

test('canvas presentation rejects missing read model', () => {
  assert.throws(() => renderBattleCanvas({}, null), /Read Model/);
});


test('Canvas renders skill coverage overlays from the read model projection', () => {
  const calls = [];
  const ctx = new Proxy({}, {
    set(target, key, value) { target[key] = value; return true; },
    get(target, key) { return key in target ? target[key] : (...args) => calls.push([key, ...args]); },
  });
  renderBattleCanvas(ctx, {
    battle: {
      board: { width: 2, height: 1, cells: [[
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'deck', blocksLineOfSight: false },
      ]] },
      ships: [],
    },
  }, { tileSize: 10, previewSkillTiles: [{ x: 1, y: 0 }] });
  assert.equal(calls.filter((call) => call[0] === 'strokeRect').length, 3);
});


test('Canvas masks unexplored cells and draws last-known enemy contacts as ghosts', () => {
  const calls = [];
  const ctx = new Proxy({}, {
    set(target, key, value) { target[key] = value; return true; },
    get(target, key) { return key in target ? target[key] : (...args) => calls.push([key, ...args]); },
  });
  renderBattleCanvas(ctx, {
    battle: {
      board: { width: 2, height: 1, cells: [[
        { kind: 'deck', blocksLineOfSight: false },
        { kind: 'unknown', blocksLineOfSight: false },
      ]] },
      ships: [{ id: 'player', team: 'A', position: { x: 0, y: 0 } }],
      intel: {
        visibleCells: [[true, false]],
        exploredCells: [[true, false]],
        ghosts: [{ id: 'enemy', position: { x: 1, y: 0 }, ghostTurns: 2 }],
      },
    },
  }, { tileSize: 20 });
  assert.ok(calls.some(([name, text]) => name === 'fillText' && text === '?'));
  assert.ok(calls.filter(([name]) => name === 'fillRect').length >= 3);
});


