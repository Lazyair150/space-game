/* ==========================================================================
   自测 harness：断言、临时地图、按顺序跑用例
   ========================================================================== */

import { MAP_W, MAP_H } from './config.js';
import { TERRAIN } from './terrain.js';

export function blankMap(type = TERRAIN.DECK) {
  const map = [];
  for (let r = 0; r < MAP_H; r++) {
    map.push([]);
    for (let c = 0; c < MAP_W; c++) {
      map[r].push({ type: r === 0 || c === 0 || r === MAP_H - 1 || c === MAP_W - 1 ? TERRAIN.WALL : type });
    }
  }
  return map;
}

export function runCases(cases) {
  const results = [];
  for (const { name, run } of cases) {
    try {
      const detail = run((cond, msg) => { if (!cond) throw new Error(msg); });
      results.push({ name, pass: true, detail: detail == null ? '' : String(detail) });
    } catch (err) {
      results.push({ name, pass: false, detail: err && err.message ? err.message : String(err) });
    }
  }
  return results;
}
