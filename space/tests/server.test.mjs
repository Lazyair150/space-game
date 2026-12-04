import test from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createServer } from 'node:net';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const SPACE = dirname(dirname(fileURLToPath(import.meta.url)));

async function freePort() {
  const server = createServer();
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', resolve);
  });
  const { port } = server.address();
  await new Promise((resolve) => server.close(resolve));
  return port;
}

test('static server exposes health, formal game entry and debug entry', async () => {
  const port = await freePort();
  const child = spawn(process.execPath, ['server.mjs', String(port)], {
    cwd: SPACE,
    stdio: 'ignore',
    windowsHide: true,
  });
  const base = `http://127.0.0.1:${port}`;
  try {
    let ready = false;
    for (let i = 0; i < 40; i += 1) {
      try {
        const response = await fetch(`${base}/health`);
        if (response.ok) {
          const health = await response.json();
          ready = health.app === 'space-tactics' && health.status === 'ok';
          if (ready) break;
        }
      } catch { /* server is still starting */ }
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    assert.equal(ready, true, 'health endpoint did not become ready');

    const game = await fetch(`${base}/`);
    assert.equal(game.status, 200);
    assert.match(await game.text(), /SPACE TACTICS/);

    const debug = await fetch(`${base}/battle.html`);
    assert.equal(debug.status, 200);
    assert.match(await debug.text(), /B-7/);
  } finally {
    child.kill();
  }
});
