import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const html = await readFile(new URL('../index.html', import.meta.url), 'utf8');
const entry = await readFile(new URL('../src/presentation/battle-product-entry.js', import.meta.url), 'utf8');

test('formal index entry is owned by the BattleApplication product presentation', () => {
  assert.match(html, /src\/presentation\/battle-product-entry\.js/);
  assert.doesNotMatch(html, /src\/bundle\.js/);
  assert.match(entry, /createLegacyBattleApplication/);
  assert.match(entry, /readForTeam\('A'\)/);
  assert.match(entry, /dispatch\(/);
  assert.equal(entry.includes('app.read()'), false, 'player Presentation must not read unscoped battle trace');
});

test('formal combat log renders projected resource deltas instead of discarding them', () => {
  assert.match(entry, /case 'resource\.regenerated':/);
  assert.match(entry, /event\.changes \?\? \{\}/);
  assert.match(entry, /change\.delta/);
  assert.match(entry, /电荷/);
  assert.match(entry, /热量/);
});

test('formal combat log renders event-time hostile movement observations', () => {
  assert.match(entry, /case 'enemy\.moved\.spotted'/);
  assert.match(entry, /case 'enemy\.moved\.lost'/);
  assert.match(entry, /case 'enemy\.entered\.vision'/);
});

test('formal combat log attributes damage only to visible sources', () => {
  assert.match(entry, /case 'damage\.received':/);
  assert.match(entry, /event\.visibleSources/);
  assert.match(entry, /event\.guarded/);
  assert.match(entry, /戒备减伤/);
  assert.match(entry, /可见攻击源位置/);
});

test('formal combat log explains a friendly projectile miss without target identity', () => {
  assert.ok(entry.includes("case 'projectile.missed'"));
  assert.match(entry, /目标已离开发射时锁定位置/);
});

test('formal combat log renders visible hostile weapon launches', () => {
  assert.match(entry, /case 'enemy\.weapon\.launched'/);
  assert.match(entry, /发射武器/);
});

test('formal combat log renders spotted enemy Telegraphs', () => {
  const source = entry;
  assert.match(source, /case 'enemy\.telegraph\.spotted'/);
  assert.match(source, /正在准备攻击/);
});

test('formal combat log renders committed movement facts', () => {
  assert.match(entry, /case 'ship\.moved':/);
  assert.match(entry, /event\.to\?\.x/);
  assert.match(entry, /event\.to\?\.y/);
});

test('formal presentation does not import legacy gameplay mutation handlers', () => {
  for (const forbidden of [
    "from '../combat.js'",
    "from '../actions.js'",
    "from '../ai.js'",
    "from '../intent.js'",
  ]) assert.equal(entry.includes(forbidden), false, `unexpected legacy write dependency: ${forbidden}`);
});

test('formal presentation keeps deterministic scenario selection available', () => {
  assert.match(entry, /searchParams\.get\('seed'\)/);
  assert.match(entry, /scenarioId: `space-\$\{seed\}`/);
});

test('formal product HUD exposes weapon targeting only through visible team Read Model and Application command', () => {
  assert.match(html, /id="weapon-btn"/);
  assert.match(entry, /weaponAiming/);
  assert.match(entry, /weaponRangeTiles/);
  assert.match(entry, /previewWeaponTiles/);
  assert.match(entry, /team !== 'A'/);
  assert.match(entry, /command\('LaunchWeapon'/);
  assert.match(entry, /STARTER_WEAPON/);
  assert.match(entry, /weapon: STARTER_WEAPON/);
  assert.match(entry, /迷雾残影不能作为武器目标/);
  assert.match(entry, /plannedShipPosition/);
  assert.match(entry, /ship\.position\.x === x/);
  assert.match(entry, /const targetPosition = target\.position/);
});


test('formal weapon range preview excludes cells blocked by terrain line of sight', () => {
  assert.match(entry, /import \{ hasTerrainLineOfSight \} from '\.\.\/battle\/terrain-domain\.js'/);
  assert.match(entry, /function weaponHasLineOfSight\(battle, from, to\)/);
  assert.match(entry, /weaponHasLineOfSight\(battle, origin, target\)/);
  assert.match(entry, /目标被墙壁或货箱遮挡/);
});


test('formal combat log explains when an in-flight projectile is blocked by terrain', () => {
  assert.ok(entry.includes("case 'projectile.blocked'"));
  assert.ok(entry.includes('弹体被地形阻挡'));
});

test('formal combat log explains when a projectile strikes an intervening ship', () => {
  assert.ok(entry.includes("case 'projectile.struck-ship'"));
  assert.ok(entry.includes('弹体撞击飞船'));
});


test('formal combat log narrates successful interception and provider failure', () => {
  assert.ok(entry.includes("case 'projectile.intercepted'"));
  assert.ok(entry.includes('主动防御成功拦截来袭弹体'));
  assert.ok(entry.includes("case 'interception.unavailable'"));
});


test('formal combat log narrates homing projectile lock loss and deadline misses', () => {
  assert.ok(entry.includes("case 'projectile.lock-lost'"));
  assert.ok(entry.includes('制导弹体失去目标锁定'));
  assert.ok(entry.includes("event.reason === 'projectile-shortfall'"));
  assert.ok(entry.includes('飞行截止时仍未抵达目标'));
});


test('formal mission HUD reads objective progress from the Application projection', () => {
  assert.match(entry, /const objective = view\.objectives\?\.\[0\]/);
  assert.match(entry, /objective\.progress/);
  assert.doesNotMatch(entry, /const objective = battle\.objectives/);
});


test('formal mission HUD displays the active sequence stage without changing flat objectives', () => {
  assert.match(entry, /objective\.activeStage\?\.title/);
  assert.match(entry, /objective\.progress/);
  assert.match(entry, /objective\.requiredCount/);
});


test('formal HUD displays authored mission outcome without conflating battle termination', () => {
  assert.match(entry, /view\.missionOutcome\?\.state === 'success' \? '任务完成'/);
  assert.match(entry, /view\.missionOutcome\?\.state === 'failure' \? '任务失败'/);
  assert.match(entry, /battle\.result\?\.over \? '战斗结束'/);
});


test('formal product scenario authors independent success and player-loss failure conditions', () => {
  assert.match(entry, /id: 'protect-player'/);
  assert.match(entry, /faction: 'player'/);
  assert.match(entry, /success: Object\.freeze\(\{ mode: 'all', objectiveIds: Object\.freeze\(\['clear-hostiles'\]\) \}\)/);
  assert.match(entry, /failure: Object\.freeze\(\{ objectiveIds: Object\.freeze\(\['protect-player'\]\) \}\)/);
});


test('victory result presents reward claims as pending settlement, never as granted inventory', () => {
  assert.match(entry, /view\.missionRewards\?\.state === 'ready'/);
  assert.match(entry, /奖励待结算/);
  assert.match(entry, /view\.missionRewards\.claims\.map/);
});
