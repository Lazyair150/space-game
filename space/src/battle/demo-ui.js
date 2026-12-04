import { createFleetDemoSim } from './battle-sim.js';

const $ = (id) => document.getElementById(id);
const canvas = $('board');
const ctx = canvas.getContext('2d');

const fleetEl = $('fleet');
const logEl = $('log');
const statusEl = $('status');
const detailEl = $('detail');
const detailIdEl = $('detailId');
const selectedInfoEl = $('selectedInfo');
const abilitiesEl = $('abilities');
const missionProgressEl = $('missionProgress');
const boardMetaEl = $('boardMeta');
const roundEl = $('round');
const btuEl = $('btu');
const pendingEl = $('pending');
const fleetCountEl = $('fleetCount');

const stepBtn = $('step');
const autoBtn = $('auto');
const resetBtn = $('reset');

const TEAM = {
  A: { color: '#58c7ff', soft: 'rgba(88,199,255,.16)', name: '玩家编队', code: 'A' },
  B: { color: '#ff8b68', soft: 'rgba(255,139,104,.16)', name: '敌方封锁', code: 'B' },
};
const ROLE = { railgun: '突击舰', laser: '护卫舰', autocannon: '护航舰', missile: '拦截舰' };
const SHIP_ROLE = { 'A-1': '突击舰', 'A-2': '护卫舰', 'A-3': '护航舰', 'B-1': '拦截舰', 'B-2': '护卫舰', 'B-3': '护航舰' };
const GRID = { cols: 8, rows: 5 };
const TERRAIN = [
  { kind: 'nebula', x: 3, y: 2 },
  { kind: 'nebula', x: 4, y: 2 },
  { kind: 'nebula', x: 4, y: 3 },
  { kind: 'debris', x: 2, y: 0 },
  { kind: 'debris', x: 5, y: 4 },
  { kind: 'asteroid', x: 3, y: 4 },
  { kind: 'asteroid', x: 6, y: 0 },
];

const BOOT_LOG = [
  { kind: 'mission.begin', btu: 0 },
  { kind: 'fleet.contact', btu: 0 },
  { kind: 'weapon.scheduled', btu: 0 },
];

const TRACE_TEXT = {
  'mission.begin': () => '任务开始：A 编队进入 B-7 封锁线',
  'fleet.contact': () => '雷达接触：敌方 3 艘拦截舰进入交战距离',
  'weapon.scheduled': () => '武器排程完成：突击群进入前段脉冲',
  'batch.begin': (e) => `批次 ${e.phase} @BTU ${e.btu}`,
  'batch.end': (e) => `批次结束 ${e.phase}`,
  'weapon.cancelled': (e) => `发射取消 ${e.attackerId} → ${e.targetId}（${e.reason ?? '目标失效'}）`,
  'weapon.outOfRange': (e) => `超出射程 ${e.attackerId} → ${e.targetId}`,
  'projectile.launched': (e) => `弹体发射 ${e.ownerId} → ${e.targetId}，命中 @${e.impactBTU}`,
  'damage.applied': (e) => `${e.targetId} 受到 ${e.damage} 伤害，护盾 ${e.before.shield}→${e.after.shield}，船体 ${e.before.hull}→${e.after.hull}`,
  'ship.destroyed': (e) => `飞船摧毁：${e.ids.join('、')}`,
  'skill.cancelled': (e) => `技能取消 ${e.shipId} → ${e.targetId}`,
  'skill.released': (e) => `技能释放 ${e.skillId}：${e.shipId} → ${e.targetId}`,
};

let sim = createFleetDemoSim();
let autoTimer = null;
let selectedId = 'A-1';

function teamOf(id) {
  return id.startsWith('B') ? 'B' : 'A';
}
function selectedShip() {
  return sim.ships.find((ship) => ship.id === selectedId) ?? sim.ships[0];
}
function destroyed(team) {
  return sim.ships.filter((ship) => ship.team === team && ship.status === 'destroyed').length;
}
function total(team) {
  return sim.ships.filter((ship) => ship.team === team).length;
}
function roleOf(id) {
  return SHIP_ROLE[id] ?? '战舰';
}
function stateText(ship) {
  if (ship.status === 'destroyed') return '已摧毁';
  return ship.status === 'operational' || ship.status === 'active' ? '作战中' : ship.status;
}

function roundRect(x, y, w, h, r) {
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}

function starfield(w, h) {
  for (let i = 0; i < 90; i += 1) {
    const x = ((i * 73) % w) + 0.5;
    const y = ((i * 137) % h) + 0.5;
    const alpha = 0.12 + ((i * 17) % 35) / 100;
    ctx.fillStyle = `rgba(180,210,240,${alpha})`;
    ctx.fillRect(x, y, 1.2, 1.2);
  }
}

function draw() {
  const w = canvas.width;
  const h = canvas.height;
  const padX = 44;
  const padY = 42;
  const cw = (w - padX * 2) / GRID.cols;
  const ch = (h - padY * 2) / GRID.rows;

  ctx.clearRect(0, 0, w, h);
  const bg = ctx.createRadialGradient(w * 0.45, h * 0.42, 40, w * 0.45, h * 0.42, w * 0.72);
  bg.addColorStop(0, '#0b1520');
  bg.addColorStop(1, '#060a10');
  ctx.fillStyle = bg;
  ctx.fillRect(0, 0, w, h);
  starfield(w, h);

  for (let y = 0; y < GRID.rows; y += 1) {
    for (let x = 0; x < GRID.cols; x += 1) {
      const gx = padX + x * cw;
      const gy = padY + y * ch;
      ctx.fillStyle = (x + y) % 2 === 0 ? 'rgba(14,25,38,.55)' : 'rgba(10,19,30,.55)';
      ctx.fillRect(gx, gy, cw, ch);
      ctx.strokeStyle = 'rgba(40,64,88,.55)';
      ctx.lineWidth = 1;
      ctx.strokeRect(gx + 0.5, gy + 0.5, cw, ch);
    }
  }

  for (const tile of TERRAIN) {
    const gx = padX + tile.x * cw;
    const gy = padY + tile.y * ch;
    if (tile.kind === 'nebula') {
      const glow = ctx.createRadialGradient(gx + cw / 2, gy + ch / 2, 4, gx + cw / 2, gy + ch / 2, cw * 0.52);
      glow.addColorStop(0, 'rgba(48,105,150,.34)');
      glow.addColorStop(1, 'rgba(48,105,150,0)');
      ctx.fillStyle = glow;
      ctx.fillRect(gx, gy, cw, ch);
    } else if (tile.kind === 'debris') {
      ctx.fillStyle = 'rgba(112,86,48,.2)';
      ctx.fillRect(gx + 3, gy + 3, cw - 6, ch - 6);
      ctx.strokeStyle = 'rgba(150,116,66,.5)';
      ctx.strokeRect(gx + 3.5, gy + 3.5, cw - 7, ch - 7);
    } else {
      ctx.fillStyle = 'rgba(92,104,118,.18)';
      ctx.beginPath();
      ctx.arc(gx + cw / 2, gy + ch / 2, Math.min(cw, ch) * 0.23, 0, Math.PI * 2);
      ctx.fill();
      ctx.strokeStyle = 'rgba(130,146,164,.35)';
      ctx.stroke();
    }
  }

  for (let x = 0; x < GRID.cols; x += 1) {
    ctx.fillStyle = '#38506a';
    ctx.font = '11px ui-monospace, Consolas, monospace';
    ctx.textAlign = 'center';
    ctx.fillText(String.fromCharCode(65 + x), padX + x * cw + cw / 2, padY - 14);
  }
  for (let y = 0; y < GRID.rows; y += 1) {
    ctx.fillStyle = '#38506a';
    ctx.font = '11px ui-monospace, Consolas, monospace';
    ctx.textAlign = 'left';
    ctx.fillText(String(y + 1), padX - 20, padY + y * ch + ch / 2 + 4);
  }

  const active = selectedShip();
  if (active && active.status !== 'destroyed' && active.weapon) {
    const cx = padX + active.position.x * cw + cw / 2;
    const cy = padY + active.position.y * ch + ch / 2;
    const radius = active.weapon.range * Math.max(cw, ch);
    ctx.save();
    ctx.strokeStyle = 'rgba(88,199,255,.22)';
    ctx.fillStyle = 'rgba(88,199,255,.045)';
    ctx.setLineDash([7, 7]);
    ctx.beginPath();
    ctx.arc(cx, cy, radius, 0, Math.PI * 2);
    ctx.fill();
    ctx.stroke();
    ctx.restore();
  }

  for (const ship of sim.ships) {
    const cx = padX + ship.position.x * cw + cw / 2;
    const cy = padY + ship.position.y * ch + ch / 2;
    const color = TEAM[ship.team].color;
    const dead = ship.status === 'destroyed';

    ctx.save();
    ctx.translate(cx, cy);
    ctx.rotate(Math.PI / 4);
    ctx.shadowBlur = dead ? 0 : 20;
    ctx.shadowColor = color;
    ctx.fillStyle = dead ? '#3a4350' : color;
    ctx.strokeStyle = dead ? '#4a5565' : '#dff5ff';
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.rect(-16, -16, 32, 32);
    ctx.fill();
    ctx.stroke();
    ctx.restore();

    ctx.fillStyle = '#07111a';
    ctx.font = 'bold 13px ui-monospace, Consolas, monospace';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(ship.team, cx, cy);

    if (ship.id === selectedId) {
      ctx.strokeStyle = '#f2fbff';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(cx, cy, 27, 0, Math.PI * 2);
      ctx.stroke();
    }

    ctx.fillStyle = dead ? '#586274' : '#d7e4f2';
    ctx.font = '12px ui-monospace, Consolas, monospace';
    ctx.fillText(ship.id, cx, cy + 36);

    const barW = Math.min(cw - 40, 78);
    const bx = cx - barW / 2;
    const by = cy + 46;
    ctx.fillStyle = 'rgba(5,10,16,.9)';
    ctx.fillRect(bx, by, barW, 5);
    ctx.fillStyle = dead ? '#4a5565' : '#6ee7a8';
    ctx.fillRect(bx, by, barW * Math.max(0, ship.hull / ship.maxHull), 5);
    if (ship.maxShield > 0) {
      ctx.fillStyle = 'rgba(5,10,16,.9)';
      ctx.fillRect(bx, by + 7, barW, 3);
      ctx.fillStyle = dead ? '#3e4856' : '#58c7ff';
      ctx.fillRect(bx, by + 7, barW * Math.max(0, ship.shield / ship.maxShield), 3);
    }
  }

  ctx.fillStyle = '#7d90a8';
  ctx.font = '12px ui-monospace, Consolas, monospace';
  ctx.textAlign = 'left';
  ctx.fillText(`BTU ${sim.timeline.currentBTU} · 待处理批次 ${sim.timeline.pendingCount} · 弹体 ${sim.projectiles.size}`, padX, h - 16);
}

function bar(value, max, cls) {
  const pct = max > 0 ? Math.max(0, Math.min(100, (value / max) * 100)) : 0;
  return `<div class="bar ${cls}"><i style="width:${pct}%"></i></div>`;
}

function renderFleet() {
  fleetEl.innerHTML = '';
  for (const team of ['A', 'B']) {
    const head = document.createElement('div');
    head.className = `fleetGroup ${team.toLowerCase()}`;
    head.innerHTML = `<span class="dot ${team.toLowerCase()}"></span>${TEAM[team].name}<em>${sim.ships.filter((s) => s.team === team && s.status !== 'destroyed').length}/${total(team)}</em>`;
    fleetEl.appendChild(head);

    for (const ship of sim.ships.filter((s) => s.team === team)) {
      const card = document.createElement('button');
      card.type = 'button';
      card.className = `ship ${ship.id === selectedId ? 'selected' : ''} ${ship.status === 'destroyed' ? 'dead' : ''}`;
      card.dataset.id = ship.id;
      card.innerHTML = `
        <div class="shipTop">
          <span class="dot ${team.toLowerCase()}"></span>
          <b>${ship.id}</b>
          <span class="role">${roleOf(ship.id)}</span>
          <span class="state ${ship.status === 'destroyed' ? 'bad' : 'ok'}">${stateText(ship)}</span>
        </div>
        <div class="statLine"><span>船体</span><b>${ship.hull}/${ship.maxHull}</b></div>
        ${bar(ship.hull, ship.maxHull, 'hull')}
        <div class="statLine"><span>护盾</span><b>${ship.shield}/${ship.maxShield}</b></div>
        ${bar(ship.shield, ship.maxShield, 'shield')}
        <div class="weaponLine">${ship.weapon?.id ?? '无武器'} · 射程 ${ship.weapon?.range ?? 0}</div>`;
      card.addEventListener('click', () => selectShip(ship.id));
      fleetEl.appendChild(card);
    }
  }
  fleetCountEl.textContent = `${sim.ships.length} 艘`;
}

function renderDetail() {
  const ship = selectedShip();
  if (!ship) return;
  const team = TEAM[ship.team];
  detailIdEl.textContent = ship.id;
  detailEl.innerHTML = `
    <div class="detailHero">
      <span class="dot ${ship.team.toLowerCase()}"></span>
      <div><b>${ship.id}</b><span>${roleOf(ship.id)}</span></div>
      <em style="color:${team.color}">${team.name}</em>
    </div>
    <div class="bigStats">
      <div><span>船体</span><b>${ship.hull}</b><i>/${ship.maxHull}</i></div>
      <div><span>护盾</span><b>${ship.shield}</b><i>/${ship.maxShield}</i></div>
    </div>
    ${bar(ship.hull, ship.maxHull, 'hull')}
    ${bar(ship.shield, ship.maxShield, 'shield')}
    <div class="line"><span>位置</span><b>${String.fromCharCode(65 + ship.position.x)}${ship.position.y + 1}</b></div>
    <div class="line"><span>武器</span><b>${ship.weapon?.id ?? '无'}</b></div>
    <div class="line"><span>单发伤害</span><b>${ship.weapon?.damage ?? 0} / 破盾 ${ship.weapon?.shieldDamage ?? 0}</b></div>
    <div class="line"><span>射程</span><b>${ship.weapon?.range ?? 0} 格</b></div>
    <div class="line"><span>状态</span><b>${stateText(ship)}</b></div>
    <div class="line"><span>防御</span><b>减伤 ${ship.defense?.reduction ?? 0} · 次数 ${ship.defense?.charges ?? 0}</b></div>`;
  selectedInfoEl.innerHTML = `<b>${ship.id}</b> · ${roleOf(ship.id)} · 船体 ${ship.hull}/${ship.maxHull} · 护盾 ${ship.shield}/${ship.maxShield}`;
}

function renderLog() {
  const entries = [...BOOT_LOG, ...sim.trace].slice(-60);
  logEl.innerHTML = '';
  for (const entry of entries) {
    const text = TRACE_TEXT[entry.kind]?.(entry) ?? entry.kind;
    const li = document.createElement('li');
    li.className = `log-${entry.kind.split('.')[0]}`;
    li.innerHTML = `<span class="tag">@${entry.btu}</span> <span>${text}</span>`;
    logEl.appendChild(li);
  }
  logEl.scrollTop = logEl.scrollHeight;
}

function renderAbilities() {
  const abilities = [
    { id: 'A-1:overload', name: '过载齐射', owner: 'A-1', damage: 16, shield: 12, range: 6, type: '能量爆发' },
    { id: 'A-2:lance', name: '贯穿 lance', owner: 'A-2', damage: 12, shield: 18, range: 7, type: '定向穿透' },
  ];
  abilitiesEl.innerHTML = '';
  for (const ability of abilities) {
    const ready = sim.readySkills.has(ability.id);
    const card = document.createElement('div');
    card.className = `ability ${ready ? 'ready' : 'spent'}`;
    card.innerHTML = `
      <div class="abilityTop"><b>${ability.name}</b><em>${ready ? 'READY' : '已排程'}</em></div>
      <div class="desc">${ability.type} · ${ability.owner}</div>
      <div class="stats"><span>伤害 ${ability.damage}</span><span>破盾 ${ability.shield}</span><span>射程 ${ability.range}</span></div>`;
    abilitiesEl.appendChild(card);
  }
}

function renderStats() {
  const btu = sim.timeline.currentBTU;
  roundEl.textContent = String(Math.floor(btu / 20) + 1);
  btuEl.textContent = String(btu);
  pendingEl.textContent = String(sim.timeline.pendingCount);
  missionProgressEl.textContent = `${destroyed('B')} / ${total('B')}`;
  const progress = missionProgressEl.closest('.card').querySelectorAll('.progress i');
  progress.forEach((node, index) => node.classList.toggle('on', index < destroyed('B')));
  const activeCount = sim.ships.filter((ship) => ship.status !== 'destroyed').length;
  boardMetaEl.textContent = `BTU ${btu} · ${activeCount} 舰在航 · ${sim.projectiles.size} 弹体`;
}

function renderStatus() {
  if (sim.result) {
    statusEl.textContent = sim.result.winner === 'draw'
      ? '终局 · 平局'
      : `终局 · ${TEAM[sim.result.winner].name}获胜`;
    statusEl.className = 'status winnerText';
    stepBtn.disabled = true;
    autoBtn.disabled = true;
    autoBtn.textContent = '自动战斗';
  } else {
    statusEl.textContent = `进行中 · 第 ${Math.floor(sim.timeline.currentBTU / 20) + 1} 回合`;
    statusEl.className = 'status';
    stepBtn.disabled = false;
    autoBtn.disabled = false;
  }
}

function render() {
  if (!sim.ships.some((ship) => ship.id === selectedId)) selectedId = sim.ships[0]?.id;
  draw();
  renderFleet();
  renderDetail();
  renderLog();
  renderAbilities();
  renderStats();
  renderStatus();
}

function selectShip(id) {
  selectedId = id;
  render();
}

function stepOnce() {
  if (sim.result) return;
  sim.step();
  if (!sim.result && sim.timeline.pendingCount === 0) sim.step();
  render();
}

function stopAuto() {
  if (autoTimer) {
    clearInterval(autoTimer);
    autoTimer = null;
  }
  autoBtn.textContent = '自动战斗';
}

canvas.addEventListener('click', (event) => {
  const rect = canvas.getBoundingClientRect();
  const x = ((event.clientX - rect.left) / rect.width) * canvas.width;
  const y = ((event.clientY - rect.top) / rect.height) * canvas.height;
  const padX = 44;
  const padY = 42;
  const cw = (canvas.width - padX * 2) / GRID.cols;
  const ch = (canvas.height - padY * 2) / GRID.rows;
  let best = null;
  for (const ship of sim.ships) {
    const cx = padX + ship.position.x * cw + cw / 2;
    const cy = padY + ship.position.y * ch + ch / 2;
    const d = Math.hypot(cx - x, cy - y);
    if (d < 46 && (!best || d < best.d)) best = { ship, d };
  }
  if (best) selectShip(best.ship.id);
});

stepBtn.addEventListener('click', stepOnce);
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
    sim.step();
    render();
  }, 420);
});
resetBtn.addEventListener('click', () => {
  stopAuto();
  sim = createFleetDemoSim();
  selectedId = 'A-1';
  render();
});

if (new URLSearchParams(location.search).has('auto')) {
  let guard = 0;
  while (!sim.result && guard < 400) {
    sim.step();
    guard += 1;
  }
}

render();
window.__battleBooted = true;
