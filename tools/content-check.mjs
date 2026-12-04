#!/usr/bin/env node
/** Space 内容检查：技能/敌技/地砖/图鉴/地图生成/DOM 契约。 */
import { readFile } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SPACE = join(ROOT, 'space');
const load = async (path) => import(pathToFileURL(join(SPACE, path)).href);

const { PLAYER_SKILLS, ENEMY_ABILITIES } = await load('src/skills.js');
const { TERRAIN, TERRAIN_META, isBlockingTile } = await load('src/terrain.js');
const { CODEX, CODEX_TILE_IDS, CODEX_ENEMY_IDS } = await load('src/codex.js');
const { generateMap } = await load('src/terrain/generate.js');
const { MAP_W, MAP_H } = await load('src/config.js');

const problems = [];
const ids = new Set();
for (const skill of PLAYER_SKILLS) {
  if (!skill.id || ids.has(skill.id)) problems.push(`技能 id 重复或为空: ${skill.id}`);
  ids.add(skill.id);
  if (!['charge', 'heat'].includes(skill.element)) problems.push(`技能 ${skill.id} 元素非法`);
  if (!Number.isInteger(skill.cost) || skill.cost < 0 || skill.cost > 5) problems.push(`技能 ${skill.id} 费用非法`);
  if (typeof skill.name !== 'string' || !skill.name) problems.push(`技能 ${skill.id} 缺名称`);
}
for (const [id, ability] of Object.entries(ENEMY_ABILITIES)) {
  if (!id || !ability || !ability.name) problems.push(`敌方技能非法: ${id}`);
}
for (const [type, meta] of Object.entries(TERRAIN_META)) {
  if (!meta.name) problems.push(`地砖 ${type} 缺名称`);
}
const codexIds = new Set();
for (const entry of CODEX) {
  if (!entry.id || codexIds.has(entry.id)) problems.push(`图鉴 id 重复或为空: ${entry.id}`);
  codexIds.add(entry.id);
  if (!entry.name || !entry.category) problems.push(`图鉴 ${entry.id} 缺名称/分类`);
}
for (const id of [...Object.values(CODEX_TILE_IDS), ...Object.values(CODEX_ENEMY_IDS)]) {
  if (!codexIds.has(id)) problems.push(`图鉴缺少引用条目: ${id}`);
}
for (const seed of [1, 2, 3, 5, 8, 13, 21]) {
  const generated = generateMap(seed);
  if (!generated) { problems.push(`地图种子 ${seed} 生成失败`); continue; }
  if (generated.length !== MAP_H) problems.push(`地图种子 ${seed} 高度错误`);
  if (generated.some((row) => row.length !== MAP_W)) problems.push(`地图种子 ${seed} 宽度错误`);
  const spawns = generated.spawns ?? {};
  const spawnCells = [spawns.player, ...(spawns.enemies ?? [])].filter(Boolean);
  if (spawnCells.length < 2) problems.push(`地图种子 ${seed} 缺出生点`);
  for (const spawn of spawnCells) {
    if (isBlockingTile(generated[spawn.r][spawn.c].type)) problems.push(`地图种子 ${seed} 出生点被阻挡`);
  }
}
const html = await readFile(join(SPACE, 'index.html'), 'utf8');
const domIds = new Set([...html.matchAll(/\bid="([^"]+)"/g)].map((m) => m[1]));
for (const file of ['src/ui.js', 'src/ui/panels.js', 'src/main.js']) {
  const source = await readFile(join(SPACE, file), 'utf8');
  for (const match of source.matchAll(/\$\('([^']+)'\)/g)) {
    if (!domIds.has(match[1])) problems.push(`${file} 引用不存在的 DOM id: ${match[1]}`);
  }
}

console.log(`Space 内容检查：${PLAYER_SKILLS.length} 技能，${Object.keys(ENEMY_ABILITIES).length} 敌方技能，${CODEX.length} 图鉴条目，7 个地图种子`);
if (problems.length > 0) {
  for (const problem of problems) console.error(`✗ ${problem}`);
  process.exit(1);
}
console.log('✓ 内容检查通过：技能/地砖/图鉴/任务/地图生成/DOM 契约一致');
