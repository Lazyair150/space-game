/* Battle vertical-slice browser smoke: open battle.html?auto=1 and assert terminal state. */
import { spawn } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { existsSync } from 'node:fs';

const HERE = dirname(fileURLToPath(import.meta.url));
const SPACE = dirname(HERE);
const EDGE = process.env.EDGE_PATH || ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe', '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge', '/usr/bin/microsoft-edge', '/usr/bin/google-chrome'].find((p) => existsSync(p));
const PORT = Number(process.env.CDP_PORT || 9345);
const SERVER_PORT = 5181;
const APP = process.env.APP_URL || `http://127.0.0.1:${SERVER_PORT}/battle.html?auto=1`;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

if (!EDGE) {
  console.error('未找到 Edge/Chrome，请设置 EDGE_PATH。');
  process.exit(1);
}

const userDataDir = await mkdtemp(join(tmpdir(), 'pt-battle-smoke-'));
const server = spawn(process.execPath, ['server.mjs', String(SERVER_PORT)], { cwd: SPACE, stdio: 'ignore' });
const edge = spawn(EDGE, [
  '--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${PORT}`, `--user-data-dir=${userDataDir}`, 'about:blank'
]);
edge.on('error', () => {});

async function waitDevtools() {
  for (let i = 0; i < 80; i += 1) {
    try {
      const res = await fetch(`http://127.0.0.1:${PORT}/json/version`);
      if (res.ok) return;
    } catch { /* retry */ }
    await sleep(250);
  }
  throw new Error('DevTools 端口未就绪');
}

try {
  await waitDevtools();
  const res = await fetch(`http://127.0.0.1:${PORT}/json/new?${encodeURIComponent(APP)}`, { method: 'PUT' });
  const target = await res.json();
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    ws.addEventListener('open', resolve, { once: true });
    ws.addEventListener('error', reject, { once: true });
  });
  let seq = 0;
  const pending = new Map();
  ws.addEventListener('message', (event) => {
    const msg = JSON.parse(event.data);
    if (!msg.id || !pending.has(msg.id)) return;
    const { resolve, reject } = pending.get(msg.id);
    pending.delete(msg.id);
    if (msg.error) reject(new Error(msg.error.message)); else resolve(msg.result);
  });
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    ws.send(JSON.stringify({ id, method, params }));
  });
  await send('Runtime.enable');
  let status = '';
  for (let i = 0; i < 60; i += 1) {
    const result = await send('Runtime.evaluate', {
      expression: `JSON.stringify({ status: document.querySelector('#status')?.textContent, log: document.querySelectorAll('#log li').length })`,
      returnByValue: true,
    });
    const value = JSON.parse(result.result.value);
    status = value.status || '';
    if (/终局/.test(status) && value.log >= 5) {
      console.log(JSON.stringify({ ok: true, status, log: value.log }));
      ws.close();
      process.exit(0);
    }
    await sleep(100);
  }
  throw new Error(`战斗未进入终局，当前状态：${status}`);
} catch (error) {
  console.error(JSON.stringify({ ok: false, error: error.message }));
  process.exit(1);
} finally {
  edge.kill();
  server.kill();
  await sleep(300);
  await rm(userDataDir, { recursive: true, force: true }).catch(() => {});
}
