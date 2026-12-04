/* Product-entry browser smoke: exercise the formal index through HTTP and Application UI. */
import { spawn } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { existsSync } from 'node:fs';

const SPACE = dirname(dirname(fileURLToPath(import.meta.url)));
const EDGE = process.env.EDGE_PATH || [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
  '/usr/bin/microsoft-edge',
  '/usr/bin/google-chrome',
].find((path) => existsSync(path));
const CDP_PORT = Number(process.env.CDP_PORT || 9347);
const SERVER_PORT = Number(process.env.SMOKE_SERVER_PORT || 5183);
const APP = process.env.APP_URL || `http://127.0.0.1:${SERVER_PORT}/index.html?seed=12345`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

if (!EDGE) throw new Error('未找到 Edge/Chrome，请设置 EDGE_PATH。');

const profile = await mkdtemp(join(tmpdir(), 'space-product-smoke-'));
const server = spawn(process.execPath, ['server.mjs', String(SERVER_PORT)], {
  cwd: SPACE, stdio: 'ignore',
});
const browser = spawn(EDGE, [
  '--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--disable-gpu',
  '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${CDP_PORT}`, `--user-data-dir=${profile}`, 'about:blank',
], { stdio: 'ignore' });
let socket;

try {
  let serverReady = false;
  for (let i = 0; i < 80; i += 1) {
    try {
      const response = await fetch(`http://127.0.0.1:${SERVER_PORT}/health`);
      if (response.ok) { serverReady = true; break; }
    } catch {}
    await sleep(150);
  }
  if (!serverReady) throw new Error('Space HTTP server did not become healthy.');

  let devtoolsReady = false;
  for (let i = 0; i < 80; i += 1) {
    try {
      const response = await fetch(`http://127.0.0.1:${CDP_PORT}/json/version`);
      if (response.ok) { devtoolsReady = true; break; }
    } catch {}
    await sleep(250);
  }
  if (!devtoolsReady) throw new Error('Chrome DevTools endpoint did not become ready.');

  const targetResponse = await fetch(
    `http://127.0.0.1:${CDP_PORT}/json/new?about:blank`,
    { method: 'PUT' },
  );
  const target = await targetResponse.json();
  socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });

  let sequence = 0;
  const pending = new Map();
  const errors = [];
  const networkFailures = [];
  socket.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (message.method === 'Network.loadingFailed') {
      networkFailures.push({ requestId: message.params.requestId, error: message.params.errorText });
      return;
    }
    if (message.method === 'Network.responseReceived' && message.params.response.status >= 400) {
      networkFailures.push({ url: message.params.response.url, status: message.params.response.status });
      return;
    }
    if (message.method === 'Runtime.exceptionThrown') {
      errors.push(message.params.exceptionDetails.exception?.description
        || message.params.exceptionDetails.text);
      return;
    }
    if (message.method === 'Runtime.consoleAPICalled' && message.params.type === 'error') {
      errors.push(message.params.args.map((arg) => arg.value || arg.description || '').join(' '));
      return;
    }
    if (!message.id || !pending.has(message.id)) return;
    const task = pending.get(message.id);
    pending.delete(message.id);
    if (message.error) task.reject(new Error(message.error.message));
    else task.resolve(message.result);
  });
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++sequence;
    pending.set(id, { resolve, reject });
    socket.send(JSON.stringify({ id, method, params }));
  });
  const evaluate = async (expression) => {
    const result = await send('Runtime.evaluate', {
      expression, awaitPromise: true, returnByValue: true, userGesture: true,
    });
    if (result.exceptionDetails) {
      throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
    }
    return result.result.value;
  };
  const waitFor = async (expression, timeout = 10000) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      const value = await evaluate(expression);
      if (value) return value;
      await sleep(100);
    }
    return null;
  };

  await send('Runtime.enable');
  await send('Log.enable');
  await send('Page.enable');
  await send('Network.enable');
  await send('Page.navigate', { url: APP });
  const initialized = await waitFor(`(() => {
    const canvas = document.querySelector('#game');
    return document.title.includes('SPACE TACTICS')
      && canvas && canvas.width > 0 && canvas.height > 0
      && document.querySelectorAll('#skillbar .skill-card').length === 4
      && (document.querySelector('#hint')?.textContent || '').includes('战斗系统已接管');
  })()`);
  if (!initialized) throw new Error(`Formal index entry did not initialize through BattleApplication. Runtime errors: ${errors.join(' | ')}; network: ${JSON.stringify(networkFailures)}`);

  const started = await evaluate(`(() => {
    const confirm = document.querySelector('#loadout-confirm');
    if (!confirm || confirm.disabled) return false;
    confirm.click();
    return document.querySelector('#loadout-modal')?.classList.contains('hidden') === true;
  })()`);
  if (!started) throw new Error('Initial loadout confirmation did not enter the first battle session.');
  const activeBattle = await waitFor(`document.querySelector('#loadout-modal')?.classList.contains('hidden')`);
  if (!activeBattle) throw new Error('Loadout modal remained open after starting the battle.');

  const initial = await evaluate(`JSON.stringify({
    title: document.title,
    turn: document.querySelector('#turn-num')?.textContent,
    phase: document.querySelector('#phase-text')?.textContent,
    objective: document.querySelector('#objective-text')?.textContent,
    player: document.querySelector('#player-name')?.textContent,
    playerActions: document.querySelector('#player-action-state')?.textContent,
    v3Status: document.querySelector('#v3-status')?.textContent,
    skills: [...document.querySelectorAll('#skillbar .skill-card')].map((node) => node.textContent),
    canvas: { width: document.querySelector('#game').width, height: document.querySelector('#game').height },
    playerPosition: { x: document.querySelector('#game').dataset.playerX, y: document.querySelector('#game').dataset.playerY },
    weaponEnabled: !document.querySelector('#weapon-btn')?.disabled,
    weaponRange: document.querySelector('#game').dataset.weaponRange
  })`);
  const initialState = JSON.parse(initial);
  if (initialState.turn !== '1' || !initialState.player || !initialState.playerActions?.includes('可移动') || !initialState.v3Status?.includes('未连接') || initialState.skills.length !== 4 || !initialState.weaponEnabled || Number(initialState.weaponRange) <= 0) {
    throw new Error(`Unexpected formal entry state: ${initial}`);
  }

  const move = await evaluate(`(() => {
    const canvas = document.querySelector('#game');
    const rect = canvas.getBoundingClientRect();
    const width = Number(canvas.dataset.boardWidth);
    const height = Number(canvas.dataset.boardHeight);
    const origin = { x: Number(canvas.dataset.playerX), y: Number(canvas.dataset.playerY) };
    const offsets = [
      [1, 0], [0, 1], [1, 1], [-1, 0], [0, -1], [-1, -1], [1, -1], [-1, 1],
    ];
    for (const [dx, dy] of offsets) {
      const x = origin.x + dx, y = origin.y + dy;
      if (x < 0 || y < 0 || x >= width || y >= height) continue;
      canvas.dispatchEvent(new MouseEvent('click', {
        clientX: rect.left + (x + 0.5) * rect.width / width,
        clientY: rect.top + (y + 0.5) * rect.height / height,
        bubbles: true,
      }));
      const hint = document.querySelector('#hint')?.textContent || '';
      if (hint.includes('移动计划已提交')) return { x, y, hint };
    }
    return null;
  })()`);
  if (!move) throw new Error('No adjacent valid movement cell was accepted by the product UI.');
  const movePlanned = await waitFor(`(document.querySelector('#hint')?.textContent || '').includes('移动计划已提交')`);
  if (!movePlanned) throw new Error('Movement plan did not persist in the product UI.');

  const vent = await evaluate(`(() => {
    const button = [...document.querySelectorAll('#skillbar .skill-card')]
      .find((node) => node.textContent.includes('泄压'));
    if (!button || button.disabled) return false;
    button.click();
    return true;
  })()`);
  if (!vent) throw new Error('Default loadout does not expose an enabled Vent skill.');
  const previewReady = await waitFor(`(document.querySelector('#hint')?.textContent || '').includes('泄压预览已就绪')`);
  if (!previewReady) throw new Error('Vent preview did not become available through the Application query.');

  await evaluate(`[...document.querySelectorAll('#skillbar .skill-card')]
    .find((node) => node.textContent.includes('泄压'))?.click()`);
  const planned = await waitFor(`(document.querySelector('#hint')?.textContent || '').includes('泄压 已加入本轮计划')`);
  if (!planned) {
    const hint = await evaluate(`document.querySelector('#hint')?.textContent || ''`);
    throw new Error(`Vent command was not accepted: ${hint}`);
  }

  await evaluate(`document.querySelector('#end-turn-btn')?.click()`);
  const nextRound = await waitFor(`(() => {
    const turn = Number(document.querySelector('#turn-num')?.textContent || 0);
    const button = document.querySelector('#end-turn-btn');
    return turn >= 2 && button && !button.disabled;
  })()`, 15000);
  if (!nextRound) {
    const state = await evaluate(`JSON.stringify({
      turn: document.querySelector('#turn-num')?.textContent,
      phase: document.querySelector('#phase-text')?.textContent,
      hint: document.querySelector('#hint')?.textContent,
      endDisabled: document.querySelector('#end-turn-btn')?.disabled
    })`);
    throw new Error(`WEGO round did not return to Planning: ${state}`);
  }
  const paused = await evaluate(`(() => {
    document.querySelector('#pause-btn')?.click();
    return !document.querySelector('#pause-modal')?.classList.contains('hidden');
  })()`);
  if (!paused) throw new Error('Pause action did not open the pause modal.');
  const pausedPhase = await evaluate(`document.querySelector('#phase-text')?.textContent || ''`);
  await evaluate(`window.dispatchEvent(new KeyboardEvent('keydown', { key: ' ', code: 'Space', bubbles: true }));`);
  await sleep(200);
  const stillPaused = await evaluate(`JSON.stringify({
    phase: document.querySelector('#phase-text')?.textContent,
    endDisabled: document.querySelector('#end-turn-btn')?.disabled,
    modalVisible: !document.querySelector('#pause-modal')?.classList.contains('hidden')
  })`);
  const pauseState = JSON.parse(stillPaused);
  if (pauseState.phase !== pausedPhase || !pauseState.endDisabled || !pauseState.modalVisible) {
    throw new Error(`Paused battle accepted input or advanced BTU: ${stillPaused}`);
  }

  await evaluate(`document.querySelector('#pause-resume-btn')?.click()`);
  const resumed = await waitFor(`document.querySelector('#pause-modal')?.classList.contains('hidden')`);
  if (!resumed) throw new Error('Resume action did not close the pause modal.');
  await evaluate(`document.querySelector('#pause-btn')?.click()`);
  await evaluate(`document.querySelector('#pause-return-btn')?.click()`);
  const atHangar = await waitFor(`(() => {
    return !document.querySelector('#loadout-modal')?.classList.contains('hidden')
      && document.querySelector('#pause-modal')?.classList.contains('hidden')
      && (document.querySelector('#hint')?.textContent || '').includes('已返回装配舱');
  })()`);
  if (!atHangar) throw new Error('Return-to-hangar did not dispose the battle and reopen loadout.');

  await evaluate(`document.querySelector('#loadout-confirm')?.click()`);
  const reentered = await waitFor(`(() => {
    const turn = document.querySelector('#turn-num')?.textContent;
    const phase = document.querySelector('#phase-text')?.textContent || '';
    return turn === '1' && phase.includes('BTU 0')
      && document.querySelector('#loadout-modal')?.classList.contains('hidden')
      && document.querySelector('#pause-modal')?.classList.contains('hidden')
      && document.querySelector('#victory-modal')?.classList.contains('hidden')
      && (document.querySelector('#hint')?.textContent || '').includes('战斗系统已接管');
  })()`);
  if (!reentered) throw new Error('New battle session did not re-enter cleanly from the hangar.');

  const weaponFire = await evaluate("(() => {\n  const button = document.querySelector('#weapon-btn');\n  const canvas = document.querySelector('#game');\n  if (!button || button.disabled || !canvas) return { error: 'starter weapon unavailable' };\n  const player = { x: Number(canvas.dataset.playerX), y: Number(canvas.dataset.playerY) };\n  const range = Number(canvas.dataset.weaponRange);\n  button.click();\n  if (button.textContent.trim() !== '取消瞄准') return { error: 'weapon aim mode did not open', label: button.textContent };\n  const targets = [...document.querySelectorAll('.enemy-card:not(.dead):not(.ghost)')]\n    .map((card) => ({ x: Number(card.dataset.x), y: Number(card.dataset.y) }))\n    .filter((entry) => Number.isFinite(entry.x) && Number.isFinite(entry.y))\n    .filter((entry) => Math.abs(entry.x - player.x) + Math.abs(entry.y - player.y) <= range)\n    .sort((a, b) => (Math.abs(a.x - player.x) + Math.abs(a.y - player.y)) - (Math.abs(b.x - player.x) + Math.abs(b.y - player.y)));\n  const rect = canvas.getBoundingClientRect();\n  const width = Number(canvas.dataset.boardWidth);\n  const height = Number(canvas.dataset.boardHeight);\n  for (const target of targets) {\n    canvas.dispatchEvent(new MouseEvent('click', {\n      clientX: rect.left + (target.x + 0.5) * rect.width / width,\n      clientY: rect.top + (target.y + 0.5) * rect.height / height,\n      bubbles: true,\n    }));\n    if (button.textContent.trim() !== '确认发射') continue;\n    button.click();\n    const submitted = document.querySelector('#hint')?.textContent || '';\n    return { mode: 'fired', submitted, disabled: button.disabled, target };\n  }\n  button.click();\n  return { mode: 'aiming-cancelled', label: button.textContent.trim(), disabled: button.disabled, visibleCandidates: targets.length };\n})()");
  if (weaponFire.error
    || (weaponFire.mode === 'fired' && (!weaponFire.submitted?.includes('主武器已提交') || !weaponFire.disabled))
    || (weaponFire.mode === 'aiming-cancelled' && (weaponFire.label !== '主武器' || weaponFire.disabled))) {
    throw new Error('Formal weapon targeting/fire control failed: ' + JSON.stringify(weaponFire));
  }

  if (errors.length) throw new Error(`Browser reported errors: ${errors.join(' | ')}`);

  const finalState = await evaluate(`JSON.stringify({
    turn: document.querySelector('#turn-num')?.textContent,
    phase: document.querySelector('#phase-text')?.textContent,
    hint: document.querySelector('#hint')?.textContent,
    logCount: document.querySelector('#log-count')?.textContent,
    endEnabled: !document.querySelector('#end-turn-btn')?.disabled,
    pauseHidden: document.querySelector('#pause-modal')?.classList.contains('hidden'),
    loadoutHidden: document.querySelector('#loadout-modal')?.classList.contains('hidden'),
    weaponEnabled: !document.querySelector('#weapon-btn')?.disabled
  })`);
  console.log(JSON.stringify({ ok: true, url: APP, initial: initialState, movement: move, weapon: weaponFire, final: JSON.parse(finalState), errors }));
} catch (error) {
  console.error(JSON.stringify({ ok: false, url: APP, error: error.message }));
  process.exitCode = 1;
} finally {
  socket?.close();
  browser.kill();
  server.kill();
  await sleep(250);
  await rm(profile, { recursive: true, force: true }).catch(() => {});
}
