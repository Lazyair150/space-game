import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createFleetDemoSim } from '../src/battle/battle-sim.js';

test('fleet demo is a complete six-ship engagement', () => {
  const sim = createFleetDemoSim();
  assert.equal(sim.ships.length, 6);
  const result = sim.run();
  assert.equal(result.over, true);
  assert.equal(result.winner, 'A');
  assert.equal(result.ships.filter((ship) => ship.team === 'B' && ship.hull === 0).length, 3);
  assert.ok(result.trace.some((entry) => entry.kind === 'skill.released'));
});

test('battle page exposes the command HUD and loads the demo module', () => {
  const html = readFileSync(new URL('../battle.html', import.meta.url), 'utf8');
  for (const id of ['fleet', 'board', 'detail', 'log', 'abilities', 'missionProgress', 'round', 'btu', 'status']) {
    assert.match(html, new RegExp(`id="${id}"`), `missing #${id}`);
  }
  assert.match(html, /src\/battle\/demo-ui\.js/);
  assert.match(html, /SPACE TACTICS/);
  assert.match(html, /击穿封锁舰队/);
});
