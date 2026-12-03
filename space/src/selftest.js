/* ==========================================================================
   自测入口：组合世界/规则两组用例（Node 与页面内都能跑）
   ========================================================================== */

import { runCases } from './selftest-harness.js';
import { cases as worldCases } from './selftest-world.js';
import { cases as rulesCases } from './selftest-rules.js';

export function runSelfTests() {
  const results = runCases([...worldCases, ...rulesCases]);
  const passed = results.filter((r) => r.pass).length;
  return { results, passed, failed: results.length - passed };
}

export function formatSelfTests(report) {
  const lines = report.results.map((r) => `${r.pass ? '✓' : '✗'} ${r.name}${r.detail ? `  [${r.detail}]` : ''}`);
  lines.push(`\n${report.passed} 通过 / ${report.failed} 失败`);
  return lines.join('\n');
}
