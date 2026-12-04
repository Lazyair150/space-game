#!/usr/bin/env node
/** Space 架构检查：import 目标真实、无环、分层方向正确。 */
import { readFile, readdir } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SRC = join(ROOT, 'space', 'src');
const LAYER = { core: 0, rules: 1, view: 2, app: 3, test: 4 };
const CORE = new Set(['util', 'config', 'state', 'geometry', 'pathfinding', 'vision', 'terrain', 'combat', 'skills', 'timeline', 'pulse', 'action', 'resources', 'movement', 'ship-assembly', 'v3-adapter', 'v3-mapping']);
const RULES = new Set([]);
const VIEW = new Set(['render', 'camera']);
const APP = new Set(['main', 'actions', 'battle', 'ai', 'ui', 'codex', 'intent', 'battle-sim', 'demo-ui', 'runtime']);

async function walk(dir) {
  const out = [];
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const full = join(dir, entry.name);
    if (entry.isDirectory()) out.push(...await walk(full));
    else if (entry.name.endsWith('.js') && entry.name !== 'bundle.js') out.push(full);
  }
  return out;
}

function layerOf(file) {
  const rel = relative(SRC, file).replaceAll('\\', '/');
  if (rel.startsWith('selftest')) return 'test';
  if (rel.startsWith('terrain/')) return 'core';
  if (rel.startsWith('ui/')) return 'app';
  if (rel.startsWith('render/')) return 'view';
  if (rel.startsWith('battle/')) return APP.has(rel.slice(7, -3)) ? 'app' : 'core';
  const name = rel.replace(/\.js$/, '');
  if (CORE.has(name)) return 'core';
  if (RULES.has(name)) return 'rules';
  if (VIEW.has(name)) return 'view';
  if (APP.has(name)) return 'app';
  return 'app';
}

const files = await walk(SRC);
const byFile = new Map(files.map((file) => [file, []]));
const problems = [];
for (const file of files) {
  const source = await readFile(file, 'utf8');
  const re = /\b(?:import|export)\s+(?:[^'"]*?\s+from\s+)?['"]([^'"]+)['"]/g;
  for (const match of source.matchAll(re)) {
    const spec = match[1];
    if (!spec.startsWith('.')) { problems.push(`${relative(ROOT, file)}: 禁止裸模块/动态路径 import: ${spec}`); continue; }
    const target = resolve(dirname(file), spec);
    if (!existsSync(target)) { problems.push(`${relative(ROOT, file)}: import 目标不存在: ${spec}`); continue; }
    byFile.get(file).push(target);
    const sourceLayer = layerOf(file);
    const targetLayer = layerOf(target);
    if (LAYER[targetLayer] > LAYER[sourceLayer]) {
      problems.push(`${relative(ROOT, file)}: ${sourceLayer} 不应依赖上层 ${targetLayer} (${spec})`);
    }
  }
}

const state = new Map();
const stack = [];
function dfs(file) {
  state.set(file, 1); stack.push(file);
  for (const next of byFile.get(file) ?? []) {
    if (!byFile.has(next)) continue;
    if (state.get(next) === 1) {
      const start = stack.indexOf(next);
      problems.push(`依赖环: ${stack.slice(start).concat(next).map((f) => relative(ROOT, f)).join(' -> ')}`);
    } else if (!state.has(next)) dfs(next);
  }
  stack.pop(); state.set(file, 2);
}
for (const file of files) if (!state.has(file)) dfs(file);

const counts = files.reduce((acc, file) => { const layer = layerOf(file); acc[layer] = (acc[layer] ?? 0) + 1; return acc; }, {});
const lines = (await Promise.all(files.map((file) => readFile(file, 'utf8')))).reduce((sum, text) => sum + text.split('\n').length, 0);
console.log(`Space 架构检查：${files.length} 个模块，${lines} 行`);
console.log(`层级：${Object.entries(LAYER).map(([name]) => `${name}=${counts[name] ?? 0}`).join('，')}`);
if (problems.length > 0) {
  for (const problem of problems) console.error(`✗ ${problem}`);
  process.exit(1);
}
console.log('✓ 架构检查通过：无环、分层方向正确、import 目标真实存在');
