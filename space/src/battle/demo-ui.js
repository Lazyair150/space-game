import { createVerticalSliceSim } from './battle-sim.js';

const canvas = document.getElementById('board');
const ctx = canvas.getContext('2d');
const shipsEl = document.getElementById('ships');
const logEl = document.getElementById('log');
const statusEl = document.getElementById('status');
const stepBtn = document.getElementById('step');
const autoBtn = document.getElementById('auto');
const resetBtn = document.getElementById('reset');

let sim = createVerticalSliceSim();
let autoTimer = null;

const COLORS = { A: '#58c7ff', B: '#ff8a6a' };
const TEAM_NAMES = { A: '玩家 A-1', B: '敌方 B-1' };

const TRACE_TEXT = {
  'batch.begin': (e) => `批次 ${e.phase} @${e.btu}`,
  'batch.end': (e) => `批次结束 ${e.phase}`,
  'weapon.cancelled': (e) => `发射取消 ${e.attackerId} → ${e.targetId}`,
  'weapon.outOfRange': (e) => `超出射程 ${e.attackerId} → ${e.targetId}`,
  'projectile.launched': (e) => `弹体发射 ${e.ownerId} → ${e.targetId}，命中 @${e.impactBTU}`,
  'damage.applied': (e) => `${e.targetId} 受到 ${e.damage} 伤害，护盾 ${e.before.shield}→${e.after.shield}，船体 ${e.before.hull}→${e.after.hull}`,
  'ship.destroyed': (e) => `飞船摧毁：${e.ids.join(', ')}`,
  'skill.cancelled': (e) => `技能取消 ${e.shipId} → ${e.targetId}`,
  'skill.released': (e) => `技能释放 ${e.skillId}：${e.shipId} → ${e.targetId}`,
};

function roundRect(x, y, w, h, r) {
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}

function draw() {
  const w = canvas.width;
  const h = canvas.height;
  const pad = 24;
  const cols = 8;
  const rows = 5;
  const cw = (w - pad * 2) / cols;
  const ch = (h - pad * 2) / rows;

  ctx.clearRect(0, 0, w, h);
  ctx.fillStyle = '#0a0f17';
  ctx.fillRect(0, 0, w, h);

  for (let y = 0; y < rows; y += 1) {
    for (let x = 0; x < cols; x += 1) {
      ctx.fillStyle = (x + y) % 2 === 0 ? '#0d1520' : '#0b121b';
      ctx.fillRect(pad + x * cw, pad + y * ch, cw, ch);
      ctx.strokeStyle = '#152131';
      ctx.strokeRect(pad + x * cw + 0.5, pad + y * ch + 0.5, cw, ch);
    }
  }

  for (const ship of sim.ships) {
    const cx = pad + ship.position.x * cw + cw / 2;
    const cy = pad + ship.position.y * ch + ch / 2;
    ctx.save();
    ctx.shadowBlur = 16;
    ctx.shadowColor = COLORS[ship.team];
    ctx.fillStyle = ship.status === 'destroyed' ? '#3a4350' : COLORS[ship.team];
    ctx.beginPath();
    ctx.arc(cx, cy, 18, 0, Math.PI * 2);
    ctx.fill();
    ctx.restore();
    ctx.fillStyle = '#081018';
    ctx.font = 'bold 12px Consolas, monospace';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(ship.team, cx, cy);

    ctx.fillStyle = '#aebdd0';
    ctx.font = '11px Consolas, monospace';
    ctx.fillText(ship.id, cx, cy + 30);

    const barW = 64;
    const bx = cx - barW / 2;
    const by = cy + 38;
    ctx.fillStyle = '#1b2636';
    ctx.fillRect(bx, by, barW, 4);
    ctx.fillStyle = '#6ee7a8';
    ctx.fillRect(bx, by, barW * (ship.hull / ship.maxHull), 4);
    if (ship.maxShield > 0) {
      ctx.fillStyle = '#1b2636';
      ctx.fillRect(bx, by + 6, barW, 3);
      ctx.fillStyle = '#58c7ff';
      ctx.fillRect(bx, by + 6, barW * (ship.shield / ship.maxShield), 3);
    }
  }

  ctx.fillStyle = '#8292a8';
  ctx.font = '12px Consolas, monospace';
  ctx.textAlign = 'left';
  ctx.fillText(`BTU ${sim.timeline.currentBTU} · 待处理事件 ${sim.timeline.pendingCount} · 弹体 ${sim.projectiles.size}`, pad, h - 10);
}

function renderShips() {
  shipsEl.innerHTML = '';
  for (const ship of sim.ships) {
    const row = document.createElement('div');
    row.className = 'ship';
    row.innerHTML = `
      <div>
        <b style="color:${COLORS[ship.team]}">${TEAM_NAMES[ship.team]}</b>
        <div class="hint">${ship.id} · ${ship.status === 'destroyed' ? '已摧毁' : '作战中'}</div>
      </div>
      <div style="min-width:120px">
        <div class="hint">船体 ${ship.hull}/${ship.maxHull}</div>
        <div class="meter"><i style="width:${(ship.hull / ship.maxHull) * 100}%;background:#6ee7a8"></i></div>
        <div class="hint">护盾 ${ship.shield}/${ship.maxShield}</div>
        <div class="meter"><i style="width:${(ship.shield / ship.maxShield) * 100}%;background:#58c7ff"></i></div>
      </div>`;
    shipsEl.appendChild(row);
  }
}

function renderLog() {
  logEl.innerHTML = '';
  for (const entry of sim.trace.slice(-40)) {
    const text = TRACE_TEXT[entry.kind]?.(entry) ?? entry.kind;
    const li = document.createElement('li');
    li.innerHTML = `<b>@${entry.btu}</b> ${text}`;
    logEl.appendChild(li);
  }
  logEl.scrollTop = logEl.scrollHeight;
}

function render() {
  draw();
  renderShips();
  renderLog();
  if (sim.result) {
    statusEl.innerHTML = sim.result.winner === 'draw'
      ? '终局：平局'
      : `<span class="winner">终局：${TEAM_NAMES[sim.result.winner]} 获胜</span>`;
    stepBtn.disabled = true;
    autoBtn.disabled = true;
  } else {
    statusEl.textContent = `进行中 · BTU ${sim.timeline.currentBTU}`;
    stepBtn.disabled = false;
    autoBtn.disabled = false;
  }
}

function step() {
  if (sim.result) return;
  sim.step();
  if (!sim.result && sim.timeline.pendingCount === 0) sim.step();
  if (new URLSearchParams(location.search).has('auto')) {
  while (!sim.result) sim.step();
}

render();
}

function stopAuto() {
  if (autoTimer) {
    clearInterval(autoTimer);
    autoTimer = null;
  }
  autoBtn.textContent = '自动战斗';
}

stepBtn.addEventListener('click', step);
autoBtn.addEventListener('click', () => {
  if (autoTimer) {
    stopAuto();
    return;
  }
  autoBtn.textContent = '暂停';
  autoTimer = setInterval(() => {
    if (sim.result) {
      stopAuto();
      return;
    }
    step();
  }, 550);
});
resetBtn.addEventListener('click', () => {
  stopAuto();
  sim = createVerticalSliceSim();
  if (new URLSearchParams(location.search).has('auto')) {
  while (!sim.result) sim.step();
}

render();
});

if (new URLSearchParams(location.search).has('auto')) {
  while (!sim.result) sim.step();
}

render();
