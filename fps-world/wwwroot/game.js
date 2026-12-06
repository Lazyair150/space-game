const canvas = document.querySelector("#arena");
const ctx = canvas.getContext("2d");
const $ = (selector) => document.querySelector(selector);
const world = { width: 2800, height: 1900 };
const game = {
  player: { x: 1400, y: 950, hp: 100, fireCooldown: 0, hurtCooldown: 0 },
  enemies: [], bullets: [], effects: [], particles: [],
  keys: new Set(), mouse: { x: 0, y: 0, worldX: 1400, worldY: 950 },
  selectedSkill: "pulse", spawnTimer: 1, elapsed: 0, cameraShake: 0,
  nearWorkbenchSlotId: null, interactingWorkbenchSlotId: null,
  nearResourceStation: false, interactingResourceStation: false, pendingKills: 0
};
const workbenchStations = [
  { slotId: "main", x: 1240, y: 950 },
  { slotId: "secondary", x: 1560, y: 950 }
];
const workbenchInteractRadius = 82;
const resourceStation = { x: 1400, y: 1220 };
let state = null;
let lastEventId = 0;
let selectedFlowFrameId = null;
let flowPlaybackTimer = null;
let lastFrame = performance.now();
let tickAccumulator = 0;
let apiBusy = false;
let toastTimer = 0;
let viewWidth = 0;
let viewHeight = 0;
const colors = { cyan: "#65d9e7", red: "#ff7780", amber: "#e9bd76", purple: "#c49aff" };

function resize() {
  const rect = canvas.getBoundingClientRect();
  const ratio = Math.min(window.devicePixelRatio || 1, 2);
  viewWidth = rect.width;
  viewHeight = rect.height;
  canvas.width = Math.round(rect.width * ratio);
  canvas.height = Math.round(rect.height * ratio);
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
}
window.addEventListener("resize", resize);
resize();

function screenToWorld(x, y) {
  return {
    x: game.player.x + x - viewWidth / 2,
    y: game.player.y + y - viewHeight / 2
  };
}
function updateMouse(event) {
  const rect = canvas.getBoundingClientRect();
  game.mouse.x = event.clientX - rect.left;
  game.mouse.y = event.clientY - rect.top;
  const point = screenToWorld(game.mouse.x, game.mouse.y);
  game.mouse.worldX = point.x;
  game.mouse.worldY = point.y;
}
canvas.addEventListener("pointermove", updateMouse);
canvas.addEventListener("pointerdown", (event) => {
  updateMouse(event);
  if (event.button === 0) fireBullet();
});
window.addEventListener("keydown", (event) => {
  if (event.code === "Escape" && (game.interactingWorkbenchSlotId || game.interactingResourceStation)) { closeWorkbenchInteraction(); return; }
  if (event.code === "KeyE" && !game.interactingWorkbenchSlotId && !game.interactingResourceStation && game.nearResourceStation) {
    event.preventDefault(); openResourceInteraction(); return;
  }
  if (event.code === "KeyE" && !game.interactingWorkbenchSlotId && !game.interactingResourceStation && game.nearWorkbenchSlotId) {
    event.preventDefault(); openWorkbenchInteraction(game.nearWorkbenchSlotId); return;
  }
  if ((game.interactingWorkbenchSlotId || game.interactingResourceStation) && ["KeyW","KeyA","KeyS","KeyD","Space"].includes(event.code)) {
    event.preventDefault(); return;
  }
  if (["KeyW","KeyA","KeyS","KeyD","Space"].includes(event.code)) event.preventDefault();
  game.keys.add(event.code);
  if (event.code === "Space") fireBullet();
});
window.addEventListener("keyup", (event) => game.keys.delete(event.code));
window.addEventListener("blur", () => game.keys.clear());

function fireBullet() {
  if (game.player.fireCooldown > 0) return;
  const angle = Math.atan2(game.mouse.worldY - game.player.y, game.mouse.worldX - game.player.x);
  game.bullets.push({
    x: game.player.x + Math.cos(angle) * 20,
    y: game.player.y + Math.sin(angle) * 20,
    vx: Math.cos(angle) * 720,
    vy: Math.sin(angle) * 720,
    life: 1.2,
    damage: 18
  });
  game.player.fireCooldown = 0.16;
  for (let i = 0; i < 3; i++) game.particles.push({
    x: game.player.x + Math.cos(angle) * 20,
    y: game.player.y + Math.sin(angle) * 20,
    vx: (Math.random() - .5) * 90,
    vy: (Math.random() - .5) * 90,
    life: .16
  });
}

function spawnEnemy() {
  if (game.enemies.length >= 14) return;
  const angle = Math.random() * Math.PI * 2;
  const distance = 520 + Math.random() * 190;
  const x = Math.max(35, Math.min(world.width - 35, game.player.x + Math.cos(angle) * distance));
  const y = Math.max(35, Math.min(world.height - 35, game.player.y + Math.sin(angle) * distance));
  const roll = Math.random();
  const kind = game.elapsed > 22 && roll < .18
    ? "brute"
    : game.elapsed > 8 && roll < .46
      ? "runner"
      : "stalker";
  const archetype = {
    stalker: { hp: 54, radius: 16, speed: 72, contactDamage: 9, cooldown: .7 },
    runner: { hp: 34, radius: 12, speed: 118, contactDamage: 6, cooldown: .52 },
    brute: { hp: 126, radius: 23, speed: 43, contactDamage: 17, cooldown: .95 }
  }[kind];
  game.enemies.push({
    kind, x, y, hp: archetype.hp, maxHp: archetype.hp,
    radius: archetype.radius, speed: archetype.speed,
    contactDamage: archetype.contactDamage,
    attackCooldown: 0, attackInterval: archetype.cooldown,
    phase: Math.random() * Math.PI * 2
  });
}

function update(dt) {
  game.elapsed += dt;
  const p = game.player;
  updateWorkbenchProximity();
  const dx = (game.keys.has("KeyD") ? 1 : 0) - (game.keys.has("KeyA") ? 1 : 0);
  const dy = (game.keys.has("KeyS") ? 1 : 0) - (game.keys.has("KeyW") ? 1 : 0);
  const magnitude = Math.hypot(dx, dy) || 1;
  p.x = Math.max(24, Math.min(world.width - 24, p.x + dx / magnitude * 245 * dt));
  p.y = Math.max(24, Math.min(world.height - 24, p.y + dy / magnitude * 245 * dt));
  p.fireCooldown = Math.max(0, p.fireCooldown - dt);
  p.hurtCooldown = Math.max(0, p.hurtCooldown - dt);
  game.spawnTimer -= dt;
  if (game.spawnTimer <= 0) {
    spawnEnemy();
    game.spawnTimer = Math.max(.8, 2.15 - game.elapsed / 100);
  }

  for (const enemy of game.enemies) {
    const angle = Math.atan2(p.y - enemy.y, p.x - enemy.x);
    enemy.phase += dt * (enemy.kind === "runner" ? 8 : 3);
    const sway = enemy.kind === "runner" ? Math.sin(enemy.phase) * 32 : 0;
    const side = angle + Math.PI / 2;
    enemy.x += (Math.cos(angle) * enemy.speed + Math.cos(side) * sway) * dt;
    enemy.y += (Math.sin(angle) * enemy.speed + Math.sin(side) * sway) * dt;
    enemy.attackCooldown = Math.max(0, enemy.attackCooldown - dt);
    if (Math.hypot(p.x - enemy.x, p.y - enemy.y) < enemy.radius + 16 && enemy.attackCooldown <= 0) {
      if (p.hurtCooldown <= 0) {
        p.hp = Math.max(0, p.hp - enemy.contactDamage);
        p.hurtCooldown = .55;
        game.cameraShake = enemy.kind === "brute" ? 10 : 7;
        if (p.hp <= 0) {
          p.hp = 100;
          game.enemies = game.enemies.filter(item => Math.hypot(item.x - p.x, item.y - p.y) > 130);
          showToast("装甲重启 · 战斗继续");
        }
      }
      enemy.attackCooldown = enemy.attackInterval;
    }
  }

  for (const bullet of game.bullets) {
    bullet.x += bullet.vx * dt;
    bullet.y += bullet.vy * dt;
    bullet.life -= dt;
    for (const enemy of game.enemies) {
      if (enemy.hp > 0 && Math.hypot(enemy.x - bullet.x, enemy.y - bullet.y) < enemy.radius + 5) {
        enemy.hp -= bullet.damage;
        bullet.life = 0;
        burst(bullet.x, bullet.y, colors.amber, 5);
        break;
      }
    }
  }
  game.bullets = game.bullets.filter(b => b.life > 0 && b.x > 0 && b.y > 0 && b.x < world.width && b.y < world.height);
  game.enemies = game.enemies.filter(enemy => {
    if (enemy.hp <= 0) { burst(enemy.x, enemy.y, colors.red, 12); game.pendingKills++; return false; }
    return true;
  });
  for (const particle of game.particles) {
    particle.x += particle.vx * dt; particle.y += particle.vy * dt; particle.life -= dt;
  }
  game.particles = game.particles.filter(particle => particle.life > 0);
  for (const effect of game.effects) effect.age += dt;
  game.effects = game.effects.filter(effect => effect.age < effect.duration);
  game.cameraShake = Math.max(0, game.cameraShake - dt * 25);
  tickAccumulator += dt;
  if (tickAccumulator >= .1) {
    tickAccumulator -= .1;
    hostTick();
  }
  updateHud();
}

function burst(x, y, color, count) {
  for (let i = 0; i < count; i++) {
    const angle = Math.random() * Math.PI * 2;
    const speed = 35 + Math.random() * 150;
    game.particles.push({ x, y, vx: Math.cos(angle) * speed, vy: Math.sin(angle) * speed, life: .25 + Math.random() * .3, color });
  }
}

function applySkillEffect(event) {
  if (event.kind !== "SkillReleased") return;
  if (event.skillId === "pulse") {
    game.effects.push({ type: "pulse", x: event.x, y: event.y, age: 0, duration: .65, radius: event.radius });
    for (const enemy of game.enemies) {
      if (Math.hypot(enemy.x - event.x, enemy.y - event.y) <= event.radius) enemy.hp -= event.damage;
    }
    burst(event.x, event.y, colors.cyan, 32);
    game.cameraShake = 4;
    showToast("V3 订单交付 · 脉冲爆发已释放");
  } else if (event.skillId === "beam") {
    const dx = event.x - event.originX, dy = event.y - event.originY;
    const distance = Math.hypot(dx, dy) || 1;
    const length = Math.min(distance, event.length);
    const ux = dx / distance, uy = dy / distance;
    const endX = event.originX + ux * length, endY = event.originY + uy * length;
    game.effects.push({ type: "beam", x1: event.originX, y1: event.originY, x2: endX, y2: endY, age: 0, duration: .42, width: event.width });
    for (const enemy of game.enemies) {
      const ex = enemy.x - event.originX, ey = enemy.y - event.originY;
      const projection = Math.max(0, Math.min(length, ex * ux + ey * uy));
      const nearestX = event.originX + ux * projection, nearestY = event.originY + uy * projection;
      if (Math.hypot(enemy.x - nearestX, enemy.y - nearestY) <= event.width / 2 + enemy.radius) enemy.hp -= event.damage;
    }
    burst(endX, endY, colors.purple, 24);
    game.cameraShake = 5;
    showToast("V3 订单交付 · 定向光束已释放");
  }
}

function draw() {
  ctx.clearRect(0, 0, viewWidth, viewHeight);
  ctx.fillStyle = "#08121c";
  ctx.fillRect(0, 0, viewWidth, viewHeight);
  const shakeX = game.cameraShake ? (Math.random() - .5) * game.cameraShake : 0;
  const shakeY = game.cameraShake ? (Math.random() - .5) * game.cameraShake : 0;
  ctx.save();
  ctx.translate(viewWidth / 2 - game.player.x + shakeX, viewHeight / 2 - game.player.y + shakeY);
  drawWorld();
  drawEffects();
  drawEnemies();
  drawBullets();
  drawPlayer();
  drawParticles();
  drawPreview();
  ctx.restore();
  drawCrosshair();
}

function drawWorld() {
  ctx.fillStyle = "#0a1722";
  ctx.fillRect(0, 0, world.width, world.height);
  ctx.strokeStyle = "#183044";
  ctx.lineWidth = 1;
  const step = 80;
  const left = Math.max(0, Math.floor((game.player.x - viewWidth / 2) / step) * step);
  const right = Math.min(world.width, game.player.x + viewWidth / 2 + step);
  const top = Math.max(0, Math.floor((game.player.y - viewHeight / 2) / step) * step);
  const bottom = Math.min(world.height, game.player.y + viewHeight / 2 + step);
  ctx.beginPath();
  for (let x = left; x <= right; x += step) { ctx.moveTo(x, top); ctx.lineTo(x, bottom); }
  for (let y = top; y <= bottom; y += step) { ctx.moveTo(left, y); ctx.lineTo(right, y); }
  ctx.stroke();
  ctx.strokeStyle = "#29475b";
  ctx.lineWidth = 4;
  ctx.strokeRect(12, 12, world.width - 24, world.height - 24);
  for (let i = 0; i < 18; i++) {
    const x = 180 + (i * 317) % (world.width - 360);
    const y = 140 + (i * 193) % (world.height - 280);
    if (Math.hypot(x - game.player.x, y - game.player.y) < 220) continue;
    ctx.fillStyle = "#132534";
    ctx.strokeStyle = "#284153";
    ctx.lineWidth = 2;
    ctx.beginPath(); ctx.roundRect(x - 24, y - 18, 48, 36, 7); ctx.fill(); ctx.stroke();
    ctx.fillStyle = "#35556a";
    ctx.fillRect(x - 12, y - 2, 24, 3);
  }
  drawWorkbenchStations();
  drawResourceStation();
  for (let i = 0; i < 6; i++) {
    const x = 240 + i * 420;
    ctx.fillStyle = "#c5a16a22";
    ctx.beginPath(); ctx.arc(x, 90, 5, 0, Math.PI * 2); ctx.fill();
  }
}

function drawResourceStation() {
  const nearby = game.nearResourceStation;
  ctx.save(); ctx.translate(resourceStation.x, resourceStation.y);
  ctx.fillStyle = nearby ? "#3a3020" : "#29251c";
  ctx.strokeStyle = nearby ? "#f0c77b" : "#9c8050"; ctx.lineWidth = nearby ? 3 : 2;
  ctx.beginPath(); ctx.roundRect(-48, -34, 96, 68, 10); ctx.fill(); ctx.stroke();
  ctx.strokeStyle = "#e4bd78"; ctx.lineWidth = 3;
  ctx.beginPath(); ctx.arc(0, 0, 17, 0, Math.PI * 2); ctx.stroke();
  ctx.fillStyle = "#e4bd78"; ctx.font = "10px 'DM Mono'"; ctx.textAlign = "center";
  ctx.fillText("RESOURCE", 0, -43);
  ctx.fillStyle = "#b7a17c"; ctx.font = "8px 'DM Mono'";
  ctx.fillText("JAR / LIQUID", 0, 48);
  if (nearby) { ctx.strokeStyle = "#e8c47b88"; ctx.setLineDash([5,5]); ctx.beginPath(); ctx.arc(0,0,workbenchInteractRadius,0,Math.PI*2); ctx.stroke(); ctx.setLineDash([]); }
  ctx.restore();
}

function drawWorkbenchStations() {
  for (const station of workbenchStations) {
    const slot = state?.workbenchSlots?.find(item => item.id === station.slotId);
    const workbench = slot?.workbenchId ? state?.workbenches?.find(item => item.id === slot.workbenchId) : null;
    const nearby = game.nearWorkbenchSlotId === station.slotId;
    ctx.save(); ctx.translate(station.x, station.y);
    ctx.fillStyle = nearby ? "#183d49" : "#122735"; ctx.strokeStyle = nearby ? "#72e0e8" : "#426477"; ctx.lineWidth = nearby ? 3 : 2;
    ctx.beginPath(); ctx.roundRect(-43, -31, 86, 62, 9); ctx.fill(); ctx.stroke();
    ctx.fillStyle = "#07121c"; ctx.beginPath(); ctx.roundRect(-30, -19, 60, 38, 5); ctx.fill();
    ctx.strokeStyle = workbench ? "#77d9ba" : "#d4aa6b"; ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(0, 0, 13, 0, Math.PI * 2); ctx.stroke();
    ctx.fillStyle = workbench ? "#9be8c8" : "#d7b47c"; ctx.beginPath(); ctx.arc(0, 0, 5, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = "#b9d2df"; ctx.font = "10px 'DM Mono'"; ctx.textAlign = "center"; ctx.fillText(station.slotId === "main" ? "MAIN" : "SECONDARY", 0, -40);
    ctx.fillStyle = workbench ? "#8fe0b7" : "#e6bd80"; ctx.font = "8px 'DM Mono'"; ctx.fillText(workbench ? workbench.mainShapes.join("/") : "EMPTY SLOT", 0, 45);
    if (nearby) { ctx.strokeStyle = "#74dce877"; ctx.lineWidth = 1; ctx.setLineDash([5,5]); ctx.beginPath(); ctx.arc(0,0,workbenchInteractRadius,0,Math.PI*2); ctx.stroke(); ctx.setLineDash([]); }
    ctx.restore();
  }
}

function drawPlayer() {
  const p = game.player;
  const angle = Math.atan2(game.mouse.worldY - p.y, game.mouse.worldX - p.x);
  ctx.save();
  ctx.translate(p.x, p.y);
  ctx.rotate(angle);
  ctx.fillStyle = "#153d4b";
  ctx.strokeStyle = "#78e3ec";
  ctx.lineWidth = 2;
  ctx.beginPath(); ctx.arc(0, 0, 17, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
  ctx.fillStyle = "#b8f7f5";
  ctx.fillRect(3, -5, 23, 10);
  ctx.fillStyle = "#65d9e7";
  ctx.beginPath(); ctx.arc(-3, 0, 5, 0, Math.PI * 2); ctx.fill();
  ctx.restore();
  if (p.hurtCooldown > 0) {
    ctx.strokeStyle = "#ff7b7b88"; ctx.lineWidth = 3;
    ctx.beginPath(); ctx.arc(p.x, p.y, 26, 0, Math.PI * 2); ctx.stroke();
  }
}

function drawEnemies() {
  for (const enemy of game.enemies) {
    const style = enemy.kind === "runner"
      ? { fill: "#49351c", stroke: "#f2c36f", eye: "#fff0b8" }
      : enemy.kind === "brute"
        ? { fill: "#332449", stroke: "#bd9bff", eye: "#e5d8ff" }
        : { fill: "#411e2b", stroke: "#ff7780", eye: "#ffc0a5" };
    ctx.save(); ctx.translate(enemy.x, enemy.y);
    ctx.fillStyle = style.fill; ctx.strokeStyle = style.stroke; ctx.lineWidth = enemy.kind === "brute" ? 3 : 2;
    ctx.beginPath();
    if (enemy.kind === "runner") {
      ctx.moveTo(0, -enemy.radius - 2); ctx.lineTo(enemy.radius + 2, 0);
      ctx.lineTo(0, enemy.radius + 2); ctx.lineTo(-enemy.radius - 2, 0); ctx.closePath();
    } else if (enemy.kind === "brute") {
      ctx.roundRect(-enemy.radius, -enemy.radius, enemy.radius * 2, enemy.radius * 2, 6);
    } else {
      ctx.arc(0, 0, enemy.radius, 0, Math.PI * 2);
    }
    ctx.fill(); ctx.stroke();
    ctx.fillStyle = style.eye;
    ctx.beginPath(); ctx.arc(4, -3, enemy.kind === "brute" ? 4 : 3, 0, Math.PI * 2); ctx.fill();
    const barWidth = enemy.radius * 2.4;
    ctx.fillStyle = "#273441"; ctx.fillRect(-barWidth / 2, -enemy.radius - 10, barWidth, 4);
    ctx.fillStyle = style.stroke; ctx.fillRect(-barWidth / 2, -enemy.radius - 10, barWidth * Math.max(0, enemy.hp / enemy.maxHp), 4);
    ctx.restore();
  }
}

function drawBullets() {
  ctx.fillStyle = "#f5d39a";
  for (const bullet of game.bullets) {
    ctx.beginPath(); ctx.arc(bullet.x, bullet.y, 4, 0, Math.PI * 2); ctx.fill();
  }
}
function drawParticles() {
  for (const particle of game.particles) {
    ctx.globalAlpha = Math.max(0, particle.life * 2.2);
    ctx.fillStyle = particle.color || "#d8e8ef";
    ctx.beginPath(); ctx.arc(particle.x, particle.y, 2.5, 0, Math.PI * 2); ctx.fill();
  }
  ctx.globalAlpha = 1;
}
function drawEffects() {
  for (const effect of game.effects) {
    const progress = effect.age / effect.duration;
    if (effect.type === "pulse") {
      const radius = effect.radius * (.35 + progress * .65);
      ctx.fillStyle = "#63d9e722"; ctx.strokeStyle = "#8cecf2";
      ctx.lineWidth = 5 * (1 - progress) + 1;
      ctx.beginPath(); ctx.arc(effect.x, effect.y, radius, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    } else {
      ctx.globalAlpha = 1 - progress;
      ctx.strokeStyle = "#c8a6ff"; ctx.lineWidth = effect.width;
      ctx.lineCap = "round"; ctx.shadowBlur = 24; ctx.shadowColor = "#a779ff";
      ctx.beginPath(); ctx.moveTo(effect.x1, effect.y1); ctx.lineTo(effect.x2, effect.y2); ctx.stroke();
      ctx.shadowBlur = 0; ctx.lineWidth = 3; ctx.strokeStyle = "#f0e8ff";
      ctx.beginPath(); ctx.moveTo(effect.x1, effect.y1); ctx.lineTo(effect.x2, effect.y2); ctx.stroke();
      ctx.globalAlpha = 1;
    }
  }
}
function drawPreview() {
  const skill = state?.skills?.find(item => item.id === game.selectedSkill);
  if (!skill) return;
  const target = screenToWorld(game.mouse.x, game.mouse.y);
  if (skill.id === "pulse") {
    ctx.fillStyle = "#61d8e817"; ctx.strokeStyle = "#76e5efaa"; ctx.lineWidth = 2;
    ctx.setLineDash([8, 6]); ctx.beginPath(); ctx.arc(target.x, target.y, skill.radius, 0, Math.PI * 2); ctx.fill(); ctx.stroke(); ctx.setLineDash([]);
    ctx.fillStyle = "#a5edf0"; ctx.font = "12px 'DM Mono'"; ctx.fillText("R " + skill.radius, target.x + skill.radius + 9, target.y - 5);
  } else {
    const dx = target.x - game.player.x, dy = target.y - game.player.y;
    const distance = Math.hypot(dx, dy) || 1;
    const length = Math.min(distance, skill.length);
    const endX = game.player.x + dx / distance * length, endY = game.player.y + dy / distance * length;
    ctx.strokeStyle = "#c49aff22"; ctx.lineWidth = skill.width; ctx.lineCap = "butt";
    ctx.beginPath(); ctx.moveTo(game.player.x, game.player.y); ctx.lineTo(endX, endY); ctx.stroke();
    ctx.strokeStyle = "#d2b5ffbb"; ctx.lineWidth = 2; ctx.setLineDash([7, 5]);
    ctx.beginPath(); ctx.moveTo(game.player.x, game.player.y); ctx.lineTo(endX, endY); ctx.stroke(); ctx.setLineDash([]);
    ctx.fillStyle = "#d9c5ff"; ctx.font = "12px 'DM Mono'";
    ctx.fillText("W " + skill.width + " / L " + skill.length, endX + 9, endY - 8);
  }
}
function drawCrosshair() {
  const x = game.mouse.x, y = game.mouse.y;
  ctx.strokeStyle = "#d7f7f5cc"; ctx.lineWidth = 1;
  ctx.beginPath(); ctx.moveTo(x - 8, y); ctx.lineTo(x - 3, y); ctx.moveTo(x + 3, y); ctx.lineTo(x + 8, y);
  ctx.moveTo(x, y - 8); ctx.lineTo(x, y - 3); ctx.moveTo(x, y + 3); ctx.lineTo(x, y + 8); ctx.stroke();
}

function updateHud() {
  $("#health-fill").style.width = game.player.hp + "%";
  $("#health-value").textContent = Math.round(game.player.hp) + " / 100";
  $("#enemy-count").textContent = game.enemies.length;
  $("#local-time").textContent = new Date(game.elapsed * 1000).toISOString().slice(14, 19);
}

function renderState(next) {
  if (state && next.tick < state.tick) lastEventId = 0;
  state = next;
  $("#world-clock").textContent = "T" + String(state.tick).padStart(4, "0");
  $("#free-jars").textContent = state.freeJars;
  $("#reserved-jars").textContent = state.reservedJars;
  $("#liquid-count").textContent = state.storedLiquid;
  $("#available-liquid").textContent = state.availableLiquid;
  $("#world-version").textContent = state.worldVersion;
  $("#scheduler-events").textContent = state.scheduler?.events ?? 0;
  $("#scheduler-waiting").textContent = state.scheduler?.waiting ?? 0;
  $("#scheduler-state").textContent = state.scheduler?.blocked ? "BLOCKED" : state.scheduler?.events ? "ADVANCING" : "IDLE";

  for (const skill of state.skills) {
    const card = document.querySelector('[data-skill="' + skill.id + '"]');
    if (!card) continue;
    card.classList.toggle("ready", skill.feasible);
    card.classList.toggle("running", skill.running);
    card.classList.toggle("locked", !skill.unlocked);
    card.disabled = !skill.unlocked || (!skill.feasible && !skill.running);
    card.querySelector(".skill-status").textContent = !skill.unlocked ? "未解锁" : skill.running ? "执行中" : skill.feasible ? "可运行" : "等待资源";
    card.querySelector(".skill-progress").textContent = !skill.unlocked
      ? "完成任务获得技能石"
      : skill.running ? "STEP " + skill.stepCount + " · EVT " + skill.eventCount
      : skill.feasible ? "READY" : "SOLVING";
  }
  renderMission(state.mission);
  renderWorkbenchPanel(state);
  if (game.interactingWorkbenchSlotId) renderWorkbenchInteraction(state, game.interactingWorkbenchSlotId);
  if (game.interactingResourceStation) renderResourceInteraction(state);
  $("#liquid-count").textContent = state.resourceLiquidCount ?? 0;
  $("#available-liquid").textContent = state.availableResourceLiquid ?? 0;
  const selected = state.skills.find(skill => skill.id === game.selectedSkill);
  if (selected) {
    $("#preview-description").textContent = selected.id === "pulse"
      ? "脉冲覆盖圆：半径 " + selected.radius + "；点击可运行订单后等待交付。"
      : "光束覆盖带：宽度 " + selected.width + "、最大长度 " + selected.length + "；点击可运行订单后等待交付。";
  }
  const log = $("#event-log");
  log.innerHTML = state.log.length
    ? state.log.slice().reverse().map(line => {
        const parts = line.match(/^(T\d+) · (.*)$/);
        return '<p><span class="event-time">' + (parts?.[1] || "") + '</span>' + escapeHtml(parts?.[2] || line) + '</p>';
      }).join("")
    : '<p class="empty-log">等待世界事件…</p>';

  renderFlowTimeline();
  for (const event of state.events.slice().sort((a, b) => a.id - b.id)) {
    if (event.id <= lastEventId) continue;
    lastEventId = Math.max(lastEventId, event.id);
    if (event.kind === "SkillReleased") applySkillEffect(event);
  }
}
function renderMission(mission) {
  if (!mission) return;
  $("#mission-title").textContent = mission.title;
  $("#mission-description").textContent = mission.description;
  $("#mission-kills").textContent = mission.kills + " / " + mission.killGoal;
  $("#mission-kills-fill").style.width = (mission.kills / Math.max(1, mission.killGoal) * 100) + "%";
  $("#mission-pulse").textContent = mission.pulseDeliveries + " / " + mission.pulseGoal;
  $("#mission-pulse-fill").style.width = (mission.pulseDeliveries / Math.max(1, mission.pulseGoal) * 100) + "%";
  $("#mission-slots").textContent = mission.unlockedSkillSlots + " / 2";
  $("#mission-reward-text").textContent = mission.rewardClaimed
    ? "已获得：" + mission.reward + " · 第二技能槽已解锁"
    : "奖励：" + mission.reward + " · 完成目标后解锁";
  $("#mission-status").textContent = mission.completed ? "MISSION COMPLETE" : "ACTIVE OBJECTIVE";
  $("#mission-panel").classList.toggle("completed", mission.completed);
}

function flowKindLabel(kind) {
  const labels = { ResourceGenerated:"资源生成", ResourceTransferred:"资源转移", OrderBecameFeasible:"Monitor：订单可行", OrderBecameInfeasible:"Monitor：订单不可行", OrderStarted:"订单启动", "V3:Locked":"资源锁定", "V3:GateOpened":"路线放行", "V3:OperationApplied":"工作台操作", "V3:Delivered":"订单交付", "V3:Aborted":"执行中止", "V3:QueueEnqueued":"工作台队列入队", "V3:QueueResultConsumed":"工作台结果取走", "V3:WorkbenchAttached":"工作台装配", "V3:WorkbenchDetached":"工作台卸载", "V3Commit:JarAdd":"Jar 加入世界", "V3Commit:LiquidAdd":"液体加入世界", SkillReleased:"技能释放", OrderAborted:"订单中止" };
  return labels[kind] || kind;
}
function renderFlowTimeline() {
  const frames = state?.flowFrames ?? [];
  const host = $("#flow-timeline"), detail = $("#flow-detail");
  if (!host || !detail) return;
  if (!frames.length) {
    host.innerHTML = '<p class="empty-log">等待资源与订单事件…</p>';
    detail.innerHTML = '<p class="empty-log">发生事件后，这里会保存该时刻的资源快照。</p>';
    return;
  }
  let index = frames.findIndex(frame => frame.id === selectedFlowFrameId);
  if (index < 0) { index = frames.length - 1; selectedFlowFrameId = frames[index].id; }
  const frame = frames[index];
  host.innerHTML = frames.slice(-24).map(item =>
    `<button class="flow-event ${item.id === frame.id ? "selected" : ""}" data-flow-id="${item.id}">
      <span>T${String(item.tick).padStart(4,"0")}</span><b>${escapeHtml(flowKindLabel(item.kind))}</b><small>${escapeHtml(item.label)}</small>
    </button>`).join("");
  detail.innerHTML = `
    <div class="flow-selected-heading"><span>T${String(frame.tick).padStart(4,"0")} · ${escapeHtml(flowKindLabel(frame.kind))}</span><b>WORLD v${frame.worldVersion}</b></div>
    <p>${escapeHtml(frame.label)}</p>
    <div class="flow-path">
      <div class="flow-node"><small>RESOURCE ZONE</small><b>Jar × ${frame.resourceJarCount}</b><b>${escapeHtml(frame.resourceLiquidType)} × ${frame.resourceLiquidCount}</b></div>
      <span class="flow-arrow">→</span>
      <div class="flow-node"><small>MAIN WORKBENCH</small><b>Jar × ${frame.mainJarCount}</b><b>液体 × ${frame.mainStoredLiquid}</b><em>预留 ${frame.mainReservedLiquid}</em></div>
      <span class="flow-arrow">→</span>
      <div class="flow-node"><small>MONITOR / EXECUTION</small><b>可行性：${frame.monitorFeasible === null ? "待 Monitor 更新" : frame.monitorFeasible ? "可行" : "不可行"}</b><b>队列 × ${frame.mainQueueCount}</b><b>${escapeHtml(frame.executionState || "未启动")}</b></div>
      <span class="flow-arrow">→</span>
      <div class="flow-node skill-node"><small>SKILL</small><b>${frame.kind === "V3:Delivered" || frame.kind === "SkillReleased" ? "已交付" : "等待 Delivered"}</b></div>
    </div>
    <div class="flow-branch-node"><small>SECONDARY WORKBENCH</small><b>Jar × ${frame.secondaryJarCount} · 液体 × ${frame.secondaryStoredLiquid}</b></div>
    <div class="flow-snapshot-grid">
      <div><small>资源区 Jar</small><b>${frame.resourceJarCount}</b></div>
      <div><small>资源区散装液</small><b>${escapeHtml(frame.resourceLiquidType)} × ${frame.resourceLiquidCount}</b></div>
      <div><small>主工作台 Jar</small><b>${frame.mainJarCount}（占用 ${frame.mainOccupiedJarCount}）</b></div>
      <div><small>主工作台液体</small><b>${frame.mainStoredLiquid}（预留 ${frame.mainReservedLiquid} / 可用 ${frame.mainAvailableLiquid}）</b></div>
      <div><small>主工作台队列</small><b>${frame.mainQueueCount}</b></div>
      <div><small>从工作台库存</small><b>Jar ${frame.secondaryJarCount} · 液 ${frame.secondaryStoredLiquid}</b></div>
    </div>
    ${frame.commitId ? `<div class="flow-commit-detail">
      <header><b>V3 Commit #${frame.commitId}</b><span>${escapeHtml(frame.transition || "")} · World v${frame.worldVersion}</span></header>
      <p>Execution：${frame.executionId ?? "—"} · Facts：${(frame.facts ?? []).map(escapeHtml).join("、") || "无"}</p>
      ${frame.deliveredJars?.length ? `<p><b>交付产物（已从世界库存移出）：</b>${frame.deliveredJars.map(jar => `${escapeHtml(jar.shape)}${jar.liquid !== "空" ? "·" + escapeHtml(jar.liquid) : ""}`).join("、")}</p>` : ""}
      ${frame.snapshotCaptureFailed ? '<strong class="flow-snapshot-error">快照捕获失败；该帧不能用于资源状态验证</strong>' : (frame.zones ?? []).map(zone => `<section class="flow-zone-detail">
        <b>${escapeHtml(zone.name)} · v${zone.zoneVersion}</b>
        <span>Jar：${zone.jars.length ? zone.jars.map(jar => `${escapeHtml(jar.shape)}${jar.liquid !== "空" ? "·" + escapeHtml(jar.liquid) : ""}${jar.executionId !== null ? " [锁定 E" + jar.executionId + "]" : ""}`).join("、") : "空"}</span>
        <span>液体：${escapeHtml(zone.liquidType)} × ${zone.storedLiquidCount} · 预留 ${zone.reservedLiquidCount} · 可用 ${zone.availableLiquidCount}</span>
        ${zone.workbench ? `<span>队列：${zone.workbench.queue.length ? zone.workbench.queue.map(item => `E${item.executionId} ${escapeHtml(item.operation)} · ${escapeHtml(item.jarShape)}`).join("；") : "空"} · 未取结果 ${zone.workbench.pendingResultCount}</span>` : ""}
      </section>`).join("")}
    </div>` : ""}
    <div class="flow-step-footer">执行状态：${escapeHtml(frame.executionState || "无活动执行")} · 第 ${index + 1} / ${frames.length} 个事件快照</div>`;
  $("#flow-position").textContent = frame.commitId ? `C${frame.commitId} · ${index + 1} / ${frames.length}` : `${index + 1} / ${frames.length}`;
}
function moveFlowPlayback(delta) {
  const frames = state?.flowFrames ?? [];
  if (!frames.length) return;
  let index = frames.findIndex(frame => frame.id === selectedFlowFrameId);
  if (index < 0) index = frames.length - 1;
  index = Math.max(0, Math.min(frames.length - 1, index + delta));
  selectedFlowFrameId = frames[index].id; renderFlowTimeline();
}
function stopFlowPlayback() {
  if (flowPlaybackTimer) clearInterval(flowPlaybackTimer);
  flowPlaybackTimer = null;
}
function toggleFlowPlayback() {
  if (flowPlaybackTimer) { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; return; }
  const frames = state?.flowFrames ?? [];
  if (!frames.length) return;
  const index = frames.findIndex(frame => frame.id === selectedFlowFrameId);
  if (index >= frames.length - 1) selectedFlowFrameId = frames[0].id;
  $("#flow-play").textContent = "暂停";
  flowPlaybackTimer = setInterval(() => {
    const currentIndex = frames.findIndex(frame => frame.id === selectedFlowFrameId);
    if (currentIndex >= frames.length - 1) { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; return; }
    moveFlowPlayback(1);
  }, 1100);
}

function updateWorkbenchProximity() {
  if (game.interactingWorkbenchSlotId || game.interactingResourceStation) {
    game.nearWorkbenchSlotId = game.interactingWorkbenchSlotId;
    game.nearResourceStation = game.interactingResourceStation;
    $("#workbench-prompt").hidden = true; return;
  }
  let nearest = null, nearestDistance = workbenchInteractRadius;
  for (const station of workbenchStations) {
    const distance = Math.hypot(game.player.x - station.x, game.player.y - station.y);
    if (distance <= nearestDistance) { nearest = station; nearestDistance = distance; }
  }
  game.nearWorkbenchSlotId = nearest?.slotId ?? null;
  game.nearResourceStation = Math.hypot(game.player.x - resourceStation.x, game.player.y - resourceStation.y) <= workbenchInteractRadius;
  $("#workbench-prompt").hidden = !nearest && !game.nearResourceStation;
  if (game.nearResourceStation && (!nearest || Math.hypot(game.player.x-resourceStation.x,game.player.y-resourceStation.y) < nearestDistance)) {
    $("#workbench-prompt-text").textContent = "管理资源补给站";
  } else if (nearest) {
    const slot = state?.workbenchSlots?.find(item => item.id === nearest.slotId);
    const wb = slot?.workbenchId ? state?.workbenches?.find(item => item.id === slot.workbenchId) : null;
    $("#workbench-prompt-text").textContent = (wb ? "管理" : "装配") + "「" + (slot?.name ?? nearest.slotId) + "」";
  }
}
function openWorkbenchInteraction(slotId) {
  if (!state) return;
  game.interactingWorkbenchSlotId = slotId; game.interactingResourceStation = false;
  game.keys.clear(); $("#workbench-prompt").hidden = true;
  renderWorkbenchInteraction(state, slotId); $("#workbench-interaction").hidden = false;
}
function openResourceInteraction() {
  if (!state) return;
  game.interactingResourceStation = true; game.interactingWorkbenchSlotId = null;
  game.keys.clear(); $("#workbench-prompt").hidden = true;
  renderResourceInteraction(state); $("#workbench-interaction").hidden = false;
}
function closeWorkbenchInteraction() {
  game.interactingWorkbenchSlotId = null; game.interactingResourceStation = false;
  $("#workbench-interaction").hidden = true; updateWorkbenchProximity();
}
function renderResourceInteraction(current) {
  $("#interaction-title").textContent = "资源补给站";
  const jarRows = (current.resourceJars ?? []).map(jar =>
    `<div class="resource-transfer-row"><span>Jar ${jar.index + 1} · ${escapeHtml(jar.type)}</span>
      <div><button class="workbench-action" data-resource-transfer="jar" data-index="${jar.index}" data-type="${escapeHtml(jar.type)}" data-slot="main">转入主工作台</button>
      <button class="workbench-action" data-resource-transfer="jar" data-index="${jar.index}" data-type="${escapeHtml(jar.type)}" data-slot="secondary">转入从工作台</button></div></div>`).join("");
  const liquidCount = current.resourceLiquidCount ?? 0;
  const liquidType = current.resourceLiquidType ?? "Empty";
  $("#interaction-content").innerHTML = `
    <div class="resource-station-summary">
      <div>资源区 Jar：<b>${current.resourceJars?.length ?? 0}</b></div>
      <div>散装液：<b>${escapeHtml(liquidType)} × ${liquidCount}</b></div>
      <div>可用散装液：<b>${current.availableResourceLiquid ?? 0}</b></div>
    </div>
    <h3 class="resource-section-title">转移 Jar</h3>
    ${jarRows || '<p class="interaction-empty">资源区当前没有可转移的 Jar。</p>'}
    <h3 class="resource-section-title">转移散装液</h3>
    ${liquidCount > 0 ? `<div class="resource-transfer-row"><span>${escapeHtml(liquidType)} × ${liquidCount}</span>
      <div><button class="workbench-action" data-resource-transfer="liquid" data-type="${escapeHtml(liquidType)}" data-slot="main">向主工作台转入 1 份</button>
      <button class="workbench-action" data-resource-transfer="liquid" data-type="${escapeHtml(liquidType)}" data-slot="secondary">向从工作台转入 1 份</button></div></div>` : '<p class="interaction-empty">资源区当前没有散装液。</p>'}
    <p class="interaction-footnote">Jar 位置编号只对应当前资源快照，不是 Jar 的永久身份。每次转移由 V3 World 检查源区、目标区、占用状态与容量。</p>`;
}
function renderWorkbenchInteraction(current, slotId) {
  const slot = current.workbenchSlots.find(item => item.id === slotId);
  if (!slot) return;
  const wb = slot.workbenchId ? current.workbenches.find(item => item.id === slot.workbenchId) : null;
  $("#interaction-title").textContent = slot.name + (wb ? " · 已装配" : " · 空槽");
  const detached = current.workbenches.filter(item => !item.slotId);
  $("#interaction-content").innerHTML = wb
    ? `<div class="interaction-instance"><div class="interaction-instance-id">实例 ID <b>${escapeHtml(wb.id)}</b></div>
      <div class="interaction-stats"><span>主形：${escapeHtml(wb.mainShapes.join(" / "))}</span><span>附加形：${escapeHtml(wb.extraShapes.join(" / ") || "无")}</span>
      <span>Jar：${wb.jarCount} / ${wb.jarCapacity}</span><span>液体：${wb.storedLiquidCount} / ${wb.liquidCapacity}</span>
      <span>预留液体：${wb.reservedLiquidCount}</span><span>运行队列：${wb.queueCount}</span></div>
      <button class="workbench-action danger interaction-action" data-workbench-action="detach" data-slot-id="${slotId}">卸载工作台</button></div>`
    : `<div class="interaction-empty"><p>该槽位当前为空。空槽不会接收资源，也不会参与订单处理。</p>
      ${detached.length ? detached.map(item => `<button class="workbench-action interaction-action" data-workbench-action="attach" data-slot-id="${slotId}" data-workbench-id="${item.id}">装配 ${escapeHtml(item.mainShapes.join("/"))} 工作台 · ${escapeHtml(item.id.slice(0,8))}</button>`).join("") : "<small>当前没有可装配的卸载实例。</small>"}</div>`;
}
function renderWorkbenchPanel(current) {
  const host = $("#workbench-list");
  if (!host) return;
  const detached = current.workbenches.filter(workbench => !workbench.slotId);
  host.innerHTML = current.workbenchSlots.map(slot => {
    const workbench = current.workbenches.find(item => item.id === slot.workbenchId);
    const stateLabel = slot.state === "Occupied" ? "已装配" : "空槽";
    const workbenchInfo = workbench
      ? `<div class="workbench-instance">
          <div class="workbench-identity"><span>实例</span><b>${escapeHtml(workbench.id.slice(0, 12))}</b></div>
          <div class="workbench-stats">
            <span>Jar ${workbench.jarCount}/${workbench.jarCapacity}</span>
            <span>液体 ${workbench.storedLiquidCount}/${workbench.liquidCapacity}</span>
            <span>预留 ${workbench.reservedLiquidCount}</span>
            <span>队列 ${workbench.queueCount}</span>
          </div>
          <div class="workbench-capabilities">主形状：${escapeHtml(workbench.mainShapes.join(" / "))} · 附加：${escapeHtml(workbench.extraShapes.join(" / ") || "无")}</div>
        </div>`
      : `<div class="workbench-empty">
          <span>当前没有工作台；该槽位不接收资源，也不参与订单路线。</span>
          ${detached.length ? '<small>靠近设施并按 E 进行装配</small>' : '<small>没有可装配的已卸载实例</small>'}
        </div>`;
    return `<article class="workbench-slot">
      <div class="workbench-slot-heading"><b>${escapeHtml(slot.name)}</b><span class="${workbench ? "occupied" : "empty"}">${stateLabel}</span></div>
      <div class="workbench-generation">装配代次 ${slot.generation}</div>
      ${workbenchInfo}
    </article>`;
  }).join("");
}

function escapeHtml(value) {
  return String(value).replace(/[&<>"']/g, char => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[char]);
}
function showToast(message) {
  const toast = $("#toast");
  toast.textContent = message;
  toast.classList.add("show");
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toast.classList.remove("show"), 1900);
}

async function hostTick() {
  if (apiBusy) return;
  apiBusy = true;
  const reportedKills = game.pendingKills;
  try {
    const response = await fetch("/api/tick", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ combatKills: reportedKills })
    });
    if (!response.ok) throw new Error("世界时钟连接失败");
    game.pendingKills = Math.max(0, game.pendingKills - reportedKills);
    renderState(await response.json());
  } catch (error) {
    showToast(error.message);
  } finally {
    apiBusy = false;
  }
}

async function startSkill(id) {
  game.selectedSkill = id;
  const target = screenToWorld(game.mouse.x, game.mouse.y);
  try {
    const response = await fetch("/api/skills/" + id + "/start", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ x: target.x, y: target.y, originX: game.player.x, originY: game.player.y })
    });
    const payload = await response.json();
    if (payload.state) renderState(payload.state);
    if (!response.ok) showToast(payload.error || "订单启动失败");
    else showToast("订单已启动 · 等待 V3 交付");
  } catch (error) {
    showToast(error.message);
  }
}

async function performWorkbenchAction(button) {
  const action = button.dataset.workbenchAction, slotId = button.dataset.slotId;
  button.disabled = true;
  try {
    const response = await fetch("/api/workbenches/" + slotId + "/" + action, {
      method: "POST", headers: { "Content-Type": "application/json" },
      body: action === "attach" ? JSON.stringify({ workbenchId: button.dataset.workbenchId }) : undefined
    });
    const payload = await response.json();
    if (payload.state) renderState(payload.state); else renderState(payload);
    if (!response.ok) showToast(payload.error || "工作台操作被 V3 拒绝");
    else showToast(action === "attach" ? "工作台已装配" : "工作台已卸载；实例资源保留");
  } catch (error) { showToast(error.message); }
  finally { button.disabled = false; }
}
$("#workbench-interaction").addEventListener("click", async event => {
  if (event.target.id === "close-workbench-interaction") { closeWorkbenchInteraction(); return; }
  const transfer = event.target.closest("[data-resource-transfer]");
  if (transfer && !transfer.disabled) { await performResourceTransfer(transfer); return; }
  const button = event.target.closest("[data-workbench-action]");
  if (button && !button.disabled) await performWorkbenchAction(button);
});
async function performResourceTransfer(button) {
  button.disabled = true;
  const kind = button.dataset.resourceTransfer, slotId = button.dataset.slot;
  const payload = kind === "jar"
    ? { resourceIndex: Number(button.dataset.index), expectedType: button.dataset.type, slotId }
    : { liquidType: button.dataset.type, slotId };
  try {
    const response = await fetch(kind === "jar" ? "/api/resources/jars/transfer" : "/api/resources/liquid/transfer", {
      method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(payload)
    });
    const data = await response.json();
    if (data.state) renderState(data.state);
    if (!response.ok) showToast(data.error || "V3 拒绝资源转移");
    else showToast("资源已由 V3 转入" + (slotId === "main" ? "主" : "从") + "工作台");
  } catch (error) { showToast(error.message); }
  finally { button.disabled = false; }
}
$("#close-workbench-interaction").addEventListener("click", closeWorkbenchInteraction);
$("#flow-panel").addEventListener("click", event => {
  const row = event.target.closest("[data-flow-id]");
  if (row) { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; selectedFlowFrameId = Number(row.dataset.flowId); renderFlowTimeline(); return; }
  const action = event.target.closest("[data-flow-action]")?.dataset.flowAction;
  if (action === "prev") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; moveFlowPlayback(-1); }
  if (action === "next") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; moveFlowPlayback(1); }
  if (action === "live") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; selectedFlowFrameId = state?.flowFrames?.at(-1)?.id ?? null; renderFlowTimeline(); }
  if (action === "play") toggleFlowPlayback();
});

document.querySelectorAll(".skill-card").forEach(card => {
  card.addEventListener("mouseenter", () => { game.selectedSkill = card.dataset.skill; });
  card.addEventListener("focus", () => { game.selectedSkill = card.dataset.skill; });
  card.addEventListener("click", () => startSkill(card.dataset.skill));
});
$("#reset-world").addEventListener("click", async () => {
  try {
    const response = await fetch("/api/reset", { method: "POST" });
    renderState(await response.json());
    game.enemies = []; game.bullets = []; game.effects = []; game.particles = []; game.pendingKills = 0;
    game.elapsed = 0; game.player.hp = 100;
    showToast("战斗世界已重置");
  } catch (error) { showToast(error.message); }
});

async function initialize() {
  try {
    const response = await fetch("/api/state");
    renderState(await response.json());
  } catch (error) {
    showToast("无法连接 V3 宿主：" + error.message);
  }
}
function frame(now) {
  const dt = Math.min(.04, Math.max(0, (now - lastFrame) / 1000));
  lastFrame = now;
  update(dt);
  draw();
  requestAnimationFrame(frame);
}
initialize();
requestAnimationFrame(frame);
