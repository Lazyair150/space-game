import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:net';
import { mkdir, appendFile } from 'node:fs/promises';
import { openSync, closeSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import process from 'node:process';

const ROOT = dirname(fileURLToPath(import.meta.url));
const DEFAULT_PORT = 5180;
const args = process.argv.slice(2);

function option(name) {
  const index = args.indexOf(name);
  return index >= 0 ? args[index + 1] : undefined;
}
const debug = args.includes('--debug');
const appPrototype = args.includes('--app');
const noOpen = args.includes('--no-open');
const noBuild = args.includes('--no-build');
const help = args.includes('--help') || args.includes('-h');
if (help) {
  console.log('SPACE TACTICS launcher');
  console.log('  run.bat                 Build and open the game');
  console.log('  run.bat --debug         Open the battle debug page');
  console.log('  run.bat --app           Open the Application/Runtime prototype');
  console.log('  run.bat --no-build      Skip bundle generation');
  console.log('  run.bat --no-open       Start or reuse the server without opening a browser');
  console.log('  run.bat --port 5180     Select the first available port from this value');
  process.exit(0);
}
const requestedPort = Number(option('--port') || process.env.PORT || DEFAULT_PORT);
if (!Number.isInteger(requestedPort) || requestedPort < 1 || requestedPort > 65535) {
  console.error('[SPACE] Invalid port.');
  process.exit(2);
}
const unknown = args.filter((arg, index) =>
  !['--debug', '--app', '--no-open', '--no-build', '--port'].includes(arg) &&
  !(args[index - 1] === '--port')
);
if (unknown.length) {
  console.error(`[SPACE] Unknown arguments: ${unknown.join(' ')}`);
  console.error('[SPACE] Usage: node run.mjs [--debug] [--no-build] [--no-open] [--port 5180]');
  process.exit(2);
}

function runBuild() {
  const result = spawnSync(process.execPath, ['build.mjs'], {
    cwd: ROOT,
    stdio: 'inherit',
    windowsHide: true,
  });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`Build failed with exit code ${result.status}`);
}

async function canBind(port) {
  return new Promise((resolve) => {
    const server = createServer();
    server.once('error', () => resolve(false));
    server.listen(port, '127.0.0.1', () => server.close(() => resolve(true)));
  });
}

async function isSpaceServer(port) {
  try {
    const response = await fetch(`http://127.0.0.1:${port}/health`, { signal: AbortSignal.timeout(700) });
    if (!response.ok) return false;
    const body = await response.json();
    return body.app === 'space-tactics';
  } catch {
    return false;
  }
}

async function choosePort(start) {
  for (let port = start; port < Math.min(start + 100, 65536); port += 1) {
    if (await canBind(port)) return { port, existing: false };
    if (await isSpaceServer(port)) return { port, existing: true };
  }
  throw new Error(`No available port found from ${start}.`);
}

async function openBrowser(url) {
  let command;
  let commandArgs;
  if (process.platform === 'win32') {
    command = 'cmd';
    commandArgs = ['/c', 'start', '', url];
  } else if (process.platform === 'darwin') {
    command = 'open';
    commandArgs = [url];
  } else {
    command = 'xdg-open';
    commandArgs = [url];
  }
  const child = spawn(command, commandArgs, { detached: true, stdio: 'ignore', windowsHide: true });
  child.unref();
}

async function startServer(port) {
  const localDir = join(ROOT, '.local');
  await mkdir(localDir, { recursive: true });
  const logPath = join(localDir, 'server.log');
  await appendFile(logPath, `\n[SPACE] Starting server on port ${port}\n`);
  const outputFd = openSync(logPath, 'a');
  let child;
  try {
    child = spawn(process.execPath, ['server.mjs', String(port)], {
      cwd: ROOT,
      detached: true,
      stdio: ['ignore', outputFd, outputFd],
      windowsHide: true,
    });
  } finally {
    closeSync(outputFd);
  }
  child.unref();
  for (let attempt = 0; attempt < 40; attempt += 1) {
    if (await isSpaceServer(port)) return;
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  throw new Error(`Server did not become healthy. Check ${logPath}`);
}

try {
  if (!noBuild) runBuild();
  const selected = await choosePort(requestedPort);
  if (selected.existing) {
    console.log(`[SPACE] Reusing existing Space server on port ${selected.port}.`);
  } else {
    await startServer(selected.port);
    console.log(`[SPACE] Server ready on port ${selected.port}.`);
  }
  const page = appPrototype ? 'battle-app.html' : debug ? 'battle.html' : 'index.html';
  const label = appPrototype ? 'Application prototype' : debug ? 'debug battle' : 'game';
  const url = `http://127.0.0.1:${selected.port}/${page}`;
  console.log(`[SPACE] Opening ${label}: ${url}`);
  if (!noOpen) await openBrowser(url);
} catch (error) {
  console.error(`[SPACE] Startup failed: ${error.message}`);
  process.exitCode = 1;
}
