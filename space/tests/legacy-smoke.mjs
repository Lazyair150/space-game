/* 冒烟测试：Edge headless + CDP，直接打开 space/legacy.html 走真实交互 */
import { spawn } from 'node:child_process';
import { mkdtemp, writeFile, mkdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { existsSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const SPACE = dirname(HERE);
const EDGE = process.env.EDGE_PATH || ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe', '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge', '/usr/bin/microsoft-edge', '/usr/bin/google-chrome'].find((p) => existsSync(p));
const PORT = Number(process.env.CDP_PORT || 9334);
const APP = process.env.APP_URL || pathToFileURL(join(SPACE, 'legacy.html')).href;
const OUT = join(HERE, 'artifacts');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

class CDP {
  constructor(ws) {
    this.ws = ws;
    this.id = 0;
    this.pending = new Map();
    this.errors = [];
    ws.addEventListener('message', (ev) => {
      const msg = JSON.parse(ev.data);
      if (msg.id && this.pending.has(msg.id)) {
        const { resolve, reject } = this.pending.get(msg.id);
        this.pending.delete(msg.id);
        if (msg.error) reject(new Error(msg.error.message));
        else resolve(msg.result);
      } else if (msg.method === 'Runtime.exceptionThrown') {
        const d = msg.params.exceptionDetails;
        this.errors.push(d.exception?.description || d.text);
      } else if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
        this.errors.push(msg.params.args.map((a) => a.value || a.description || '').join(' '));
      } else if (msg.method === 'Log.entryAdded' && msg.params.entry.level === 'error') {
        this.errors.push(`${msg.params.entry.text} @ ${msg.params.entry.url || ''}`);
      }
    });
  }
  send(method, params = {}) {
    return new Promise((resolve, reject) => {
      const id = ++this.id;
      this.pending.set(id, { resolve, reject });
      this.ws.send(JSON.stringify({ id, method, params }));
    });
  }
}

async function waitDevtools() {
  for (let i = 0; i < 80; i++) {
    try {
      const res = await fetch(`http://127.0.0.1:${PORT}/json/version`);
      if (res.ok) return;
    } catch { /* retry */ }
    await sleep(250);
  }
  throw new Error('DevTools 端口未就绪');
}

async function openPage() {
  const res = await fetch(`http://127.0.0.1:${PORT}/json/new?about:blank`, { method: 'PUT' });
  const target = await res.json();
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    ws.addEventListener('open', resolve, { once: true });
    ws.addEventListener('error', reject, { once: true });
  });
  const cdp = new CDP(ws);
  await cdp.send('Runtime.enable');
  await cdp.send('Page.enable');
  await cdp.send('Log.enable');
  await cdp.send('Page.navigate', { url: APP });
  return cdp;
}

async function evaluate(cdp, expression) {
  const res = await cdp.send('Runtime.evaluate', {
    expression, awaitPromise: true, returnByValue: true, userGesture: true
  });
  if (res.exceptionDetails) {
    throw new Error(res.exceptionDetails.exception?.description || res.exceptionDetails.text);
  }
  return res.result.value;
}

async function shot(cdp, name) {
  const { data } = await cdp.send('Page.captureScreenshot', { format: 'png' });
  await writeFile(join(OUT, name), Buffer.from(data, 'base64'));
}

async function screenOfTile(cdp, r, c) {
  return evaluate(cdp, `(() => {
    const g = document.getElementById('game').getBoundingClientRect();
    const cam = window.__pt.camera;
    return { x: g.x + ((${c} + 0.5) * 48 - cam.x) * cam.zoom,
             y: g.y + ((${r} + 0.5) * 48 - cam.y) * cam.zoom };
  })()`);
}

async function mouseClick(cdp, x, y) {
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y, button: 'none' });
  await sleep(60);
  await cdp.send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1 });
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', clickCount: 1 });
  await sleep(180);
}

async function clickTile(cdp, r, c) {
  const p = await screenOfTile(cdp, r, c);
  await mouseClick(cdp, p.x, p.y);
}

async function moveToTile(cdp, r, c) {
  const p = await screenOfTile(cdp, r, c);
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: p.x, y: p.y, button: 'none' });
  await sleep(120);
}

async function clickEl(cdp, selector) {
  const ok = await evaluate(cdp, `(() => { const el = document.querySelector(${JSON.stringify(selector)}); if (!el) return false; el.click(); return true; })()`);
  if (!ok) throw new Error(`找不到元素 ${selector}`);
  await sleep(220);
}

async function waitFor(cdp, expr, timeout = 8000) {
  const start = Date.now();
  while (Date.now() - start < timeout) {
    const v = await evaluate(cdp, expr);
    if (v) return v;
    await sleep(120);
  }
  return null;
}

const summary = `(() => {
  const st = window.__pt.state;
  return {
    phase: st.phase, turn: st.turn, mode: st.player.mode,
    player: { r: st.player.r, c: st.player.c, hp: st.player.hp, energy: { ...st.player.energy },
      loadout: st.player.loadout.map(s => s.id), stab: st.player.stab },
    enemies: st.enemies.map(e => ({ id: e.id, r: e.r, c: e.c, hp: e.hp, stab: e.stab, alive: e.alive, alerted: e.alerted })),
    hasMoved: st.hasMoved, hasActed: st.hasActed,
    log: st.log.slice(-6).map(l => l.text),
    hint: document.getElementById('hint').textContent,
    skillbar: document.querySelectorAll('#skillbar .skill-card').length,
    modalOpen: !document.getElementById('loadout-modal').classList.contains('hidden'),
    victoryVisible: !document.getElementById('victory-modal').classList.contains('hidden')
  };
})()`;

const report = { url: APP, errors: [], steps: {} };
const userDataDir = await mkdtemp(join(tmpdir(), 'space-smoke-'));
let edge;

try {
  if (!EDGE) throw new Error('未找到 Edge/Chrome，请设置 EDGE_PATH。');
  await mkdir(OUT, { recursive: true });
  edge = spawn(EDGE, [
    '--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--allow-file-access-from-files',
    `--remote-debugging-port=${PORT}`, `--user-data-dir=${userDataDir}`,
    '--window-size=1440,900', '--hide-scrollbars', '--no-first-run', 'about:blank'
  ], { stdio: 'ignore' });

  await waitDevtools();
  const cdp = await openPage();

  const ready = await waitFor(cdp, `!!(window.__pt && window.__pt.state && window.__pt.state.player)`);
  if (!ready) throw new Error('页面未初始化');

  const cards = await waitFor(cdp, `document.querySelectorAll('#loadout-grid .loadout-card').length`);
  report.steps.loadoutCards = cards;
  if (cards !== 8) throw new Error(`装载卡片数量异常：${cards}`);
  await shot(cdp, '01-loadout.png');

  // 清空默认选择，再选四张：电弧 / 火焰喷射 / 电磁脉冲 / 泄压
  await evaluate(cdp, `document.querySelectorAll('#loadout-grid .loadout-card.picked').forEach(el => el.click())`);
  for (const id of ['arc', 'flame', 'emp', 'vent']) {
    await evaluate(cdp, `document.querySelector('.loadout-card[data-id="${id}"]').click()`);
  }
  await sleep(150);
  report.steps.picked = await evaluate(cdp, `document.getElementById('loadout-count').textContent`);
  await shot(cdp, '02-loadout-picked.png');
  await clickEl(cdp, '#loadout-confirm');

  const started = await waitFor(cdp, `(() => { const s = window.__pt.state; return s.phase === 'MOVE_PHASE' && s.turn === 1 && s.player.loadout.length === 4; })()`);
  if (!started) throw new Error('确认后未进入第 1 回合');
  report.steps.afterStart = await evaluate(cdp, summary);
  if (report.steps.afterStart.skillbar !== 4) throw new Error('技能栏不是 4 张');
  report.steps.missionStart = await evaluate(cdp, `document.getElementById('mission-progress').textContent`);
  if (!/0\s*\/\s*3/.test(report.steps.missionStart)) throw new Error('任务计数起点不是 0 / 3');
  report.steps.objectiveStart = await evaluate(cdp, `document.getElementById('objective-text').textContent`);
  if (!/0\s*\/\s*3/.test(report.steps.objectiveStart)) throw new Error('顶部任务条没有显示 0 / 3');
  report.steps.tileScan = await evaluate(cdp, `(() => {
    const map = window.__pt.state.map;
    const player = window.__pt.state.player;
    const canvas = document.getElementById('game');
    const rect = canvas.getBoundingClientRect();
    let cell = null;
    let point = null;
    for (let r = 0; r < map.length && !cell; r += 1) {
      for (let c = 0; c < map[r].length && !cell; c += 1) {
        if (map[r][c].type !== 'coolant') continue;
        window.__pt.centerCameraOn(r, c);
        const cam = window.__pt.camera;
        const sx = (c * 48 + 24 - cam.x) * cam.zoom;
        const sy = (r * 48 + 24 - cam.y) * cam.zoom;
        if (sx < 0 || sy < 0 || sx >= rect.width || sy >= rect.height) continue;
        cell = { r, c };
        point = { x: sx, y: sy };
      }
    }
    if (!cell || !point) return null;
    canvas.dispatchEvent(new PointerEvent('pointermove', {
      clientX: rect.left + point.x,
      clientY: rect.top + point.y,
      bubbles: true
    }));
    const note = document.getElementById('tile-scan').textContent;
    window.__pt.centerCameraOn(player.r, player.c);
    return note;
  })()`);
  if (!/冷却液/.test(report.steps.tileScan || '')) throw new Error('地砖扫描没有显示冷却液说明');
  await shot(cdp, '03-board.png');

  // 选电弧，预览并空放（不移动，验证纯空放路径）
  await clickEl(cdp, '#skillbar .skill-card[data-id="arc"]');
  const aiming = await waitFor(cdp, `window.__pt.state.phase === 'SKILL_PHASE'`);
  if (!aiming) throw new Error('没有进入瞄准状态');
  const st = report.steps.afterStart;
  const target = { r: st.player.r, c: Math.min(19, st.player.c + 4) };
  await moveToTile(cdp, target.r, target.c);
  const emptyHint = await evaluate(cdp, `document.getElementById('hint').textContent`);
  if (!/空放/.test(emptyHint)) throw new Error(`空放提示缺失：${emptyHint}`);
  report.steps.aimEmptyHint = emptyHint;
  await shot(cdp, '04-aiming.png');

  const beforeCast = await evaluate(cdp, summary);
  await clickTile(cdp, target.r, target.c);
  const casting = await waitFor(cdp, `window.__pt.state.phase === 'ENEMY_TURN'`);
  report.steps.emptyCast = await evaluate(cdp, summary);
  report.steps.emptyCast.phaseChanged = !!casting;
  report.steps.emptyCast.chargeBefore = beforeCast.player.energy.charge;
  if (!casting) throw new Error('空放后没有结束回合');
  if (report.steps.emptyCast.player.energy.charge !== beforeCast.player.energy.charge - 1) {
    throw new Error('电弧空放没有按 1 电荷结算');
  }
  await shot(cdp, '05-empty-cast.png');

  const turn2 = await waitFor(cdp, `(() => { const s = window.__pt.state; return s.turn === 2 && s.phase === 'MOVE_PHASE'; })()`, 12000);
  report.steps.afterAI = await evaluate(cdp, summary);
  if (!turn2) throw new Error('敌方回合没有结束');
  await shot(cdp, '06-after-ai.png');

  // 机甲近战：把玩家挪到 0 号敌人旁边，切换形态后按激光刀
  const meleeSetup = await evaluate(cdp, `(() => {
    const s = window.__pt.state;
    const e = s.enemies.find(x => x.alive !== false);
    if (!e) return null;
    s.player.r = e.r;
    s.player.c = Math.max(1, e.c - 1);
    s.hasMoved = true;
    window.__pt.updateVisibility();
    window.__pt.computeIntents();
    window.__pt.refreshUI();
    return { enemyHp: e.hp, enemyId: e.id, enemyName: e.name, enemyR: e.r, enemyC: e.c };
  })()`);
  if (!meleeSetup) throw new Error('没有存活敌人');

  // 悬停敌机：应说出它下回合要做什么、预计伤害
  await moveToTile(cdp, meleeSetup.enemyR, meleeSetup.enemyC);
  const hoverHint = await evaluate(cdp, `document.getElementById('hint').textContent`);
  if (!hoverHint.includes(meleeSetup.enemyName)) throw new Error(`悬停敌机没有提示：${hoverHint}`);
  if (!/下回合|没有攻击意图/.test(hoverHint)) throw new Error(`悬停敌机缺少意图信息：${hoverHint}`);
  report.steps.hoverIntent = hoverHint;
  await shot(cdp, '07a-hover-intent.png');

  // 瞄准覆盖内的敌机：应给出「可命中 N 个」与逐目标伤害
  await clickEl(cdp, '#skillbar .skill-card[data-id="arc"]');
  await moveToTile(cdp, meleeSetup.enemyR, meleeSetup.enemyC);
  const previewHint = await evaluate(cdp, `document.getElementById('hint').textContent`);
  if (!/可命中 1 个/.test(previewHint)) throw new Error(`覆盖提示缺少命中数：${previewHint}`);
  if (!/巡逻机 −\d+/.test(previewHint)) throw new Error(`覆盖提示缺少预计伤害：${previewHint}`);
  report.steps.aimPreview = previewHint;
  await shot(cdp, '07b-aim-badge.png');
  await evaluate(cdp, `(() => { window.__pt.selectSkillById('arc'); return window.__pt.state.phase; })()`);
  const backToMove = await waitFor(cdp, `window.__pt.state.phase === 'MOVE_PHASE'`);
  if (!backToMove) throw new Error('取消技能后没有回到移动阶段');
  await waitFor(cdp, `!document.getElementById('mode-btn').disabled`);

  await clickEl(cdp, '#mode-btn');
  const mecha = await waitFor(cdp, `window.__pt.state.player.mode === 'mecha'`);
  if (!mecha) throw new Error('切换机甲失败');
  const preMelee = await evaluate(cdp, summary);
  report.steps.melee = { pre: preMelee.enemies, setup: meleeSetup };
  await clickEl(cdp, '#melee-btn');
  await waitFor(cdp, `window.__pt.state.phase === 'ENEMY_TURN'`, 3000);
  const postMelee = await evaluate(cdp, summary);
  report.steps.melee.post = postMelee.enemies;
  report.steps.melee.phase = postMelee.phase;
  report.steps.melee.beforeHp = meleeSetup.enemyHp;
  report.steps.melee.damage = meleeSetup.enemyHp - (postMelee.enemies.find(e => e.id === meleeSetup.enemyId)?.hp ?? meleeSetup.enemyHp);
  await shot(cdp, '07-melee.png');

  const turn3 = await waitFor(cdp, `(() => { const s = window.__pt.state; return s.turn >= 3 && (s.phase === 'MOVE_PHASE' || s.phase === 'GAME_OVER'); })()`, 12000);
  if (!turn3) throw new Error('近战后敌方回合没有结束');
  report.steps.afterMeleeAI = await evaluate(cdp, summary);

  // 意图：敌方回合结束后，看得见母舰的敌机应把火力锁成红格
  report.steps.intent = await evaluate(cdp, `(() => {
    const s = window.__pt.state;
    const first = s.intents[0];
    return {
      intents: s.intents.length,
      first: first ? { skill: first.skillName, tiles: first.tiles.length } : null,
      status: document.querySelector('.enemy-card .enemy-status')?.textContent || null
    };
  })()`);
  await shot(cdp, '07b-intent.png');

  // 戒备：+1 维稳、结束回合；随后应看到敌机按红格结算
  await clickEl(cdp, '#guard-btn');
  const guard = await waitFor(cdp, `(() => { const s = window.__pt.state; return s.phase === 'ENEMY_TURN' && s.player.guarding; })()`, 4000);
  report.steps.guard = { ok: !!guard, guarding: true };
  const turn4 = await waitFor(cdp, `(() => { const s = window.__pt.state; return s.turn >= 4 && (s.phase === 'MOVE_PHASE' || s.phase === 'GAME_OVER'); })()`, 15000);
  if (!turn4) throw new Error('戒备后的敌方回合没有结束');

  // 胜利：把敌人血量压到 5，电弧补刀
  const victorySetup = await evaluate(cdp, `(() => {
    const s = window.__pt.state;
    if (s.phase !== 'MOVE_PHASE') return null;
    const e = s.enemies.find(x => x.alive !== false);
    s.enemies.forEach(x => { if (x !== e) x.alive = false; else x.hp = 5; });
    s.player.r = e.r;
    s.player.c = Math.max(1, e.c - 1);
    s.hasMoved = true;
    window.__pt.refreshUI();
    return { enemy: { r: e.r, c: e.c } };
  })()`);
  if (!victorySetup) throw new Error('无法准备胜利场景');
  await clickEl(cdp, '#skillbar .skill-card[data-id="arc"]');
  await waitFor(cdp, `window.__pt.state.phase === 'SKILL_PHASE'`);
  await clickTile(cdp, victorySetup.enemy.r, victorySetup.enemy.c);
  const won = await waitFor(cdp, `window.__pt.state.phase === 'GAME_OVER'`, 4000);
  await sleep(300);
  report.steps.victory = await evaluate(cdp, summary);
  report.steps.victory.won = !!won;
  await shot(cdp, '08-victory.png');

  report.steps.missionEnd = await evaluate(cdp, `document.getElementById('mission-progress').textContent`);
  report.steps.recap = await evaluate(cdp, `document.getElementById('victory-stats').textContent`);
  await evaluate(cdp, `document.getElementById('victory-modal').classList.add('hidden')`);
  if (!/本局\s*\d+\s*回合/.test(report.steps.recap || '')) throw new Error('结算缺少复盘统计');
  await clickEl(cdp, '#codex-btn');
  const codexOpen = await waitFor(cdp, `!document.getElementById('codex-modal').classList.contains('hidden')`);
  report.steps.codex = await evaluate(cdp, `(() => ({
    open: !document.getElementById('codex-modal').classList.contains('hidden'),
    entries: document.querySelectorAll('#codex-list .codex-entry').length,
    mission: document.getElementById('codex-list').textContent.includes('清空 B-7'),
    whereCount: (document.getElementById('codex-list').textContent.match(/为什么在这里/g) || []).length
  }))()`);
  await shot(cdp, '09-codex.png');
  await clickEl(cdp, '#codex-close');
  report.steps.codex.open = !!codexOpen;

  report.errors = cdp.errors;
  const ok = report.errors.length === 0 && won && report.steps.victory.victoryVisible &&
    report.steps.victory.phase === 'GAME_OVER' &&
    /3\s*\/\s*3/.test(report.steps.missionEnd) &&
    report.steps.codex.open && report.steps.codex.entries >= 18 && report.steps.codex.mission &&
    report.steps.codex.whereCount >= 6 && /本局/.test(report.steps.recap || '');
  report.ok = ok;
  console.log(JSON.stringify(report, null, 2));
  process.exit(ok ? 0 : 1);
} catch (err) {
  report.error = err && err.stack ? err.stack : String(err);
  report.errors = [];
  console.log(JSON.stringify(report, null, 2));
  process.exit(1);
} finally {
  if (edge) edge.kill();
  await sleep(400);
  await rm(userDataDir, { recursive: true, force: true }).catch(() => {});
}
