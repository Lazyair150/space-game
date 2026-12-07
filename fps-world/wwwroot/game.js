const canvas = document.querySelector("#arena");
const ctx = canvas.getContext("2d");
const $ = (selector) => document.querySelector(selector);
const world = { width: 2800, height: 1900 };
const game = {
  player: { x: 1400, y: 950, hp: 100, fireCooldown: 0, hurtCooldown: 0, invulnerability: 0 },
  enemies: [], bullets: [], enemyShots: [], effects: [], particles: [], jarMarbles: [], jarMarbleIndex: new Map(),
  lives: 3, gameOver: false,
  keys: new Set(), mouse: { x: 0, y: 0, worldX: 1400, worldY: 950 },
  selectedSkill: "pulse", spawnTimer: 1, elapsed: 0, cameraShake: 0,
  wave: { number: 1, phase: "briefing", phaseTimer: 2.5, spawnTimer: 0, spawnQueue: [], initialized: false },
  interactingWorkbenchSlotId: null, innerWorldOpen: false, pendingKills: 0
};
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
  if (state?.isLaunched && /^Digit[1-9]$/.test(event.code)) {
    const slotIndex = Number(event.code.slice(5)) - 1;
    const skillId = state.skillSlotAssignments?.[slotIndex];
    if (skillId) { event.preventDefault(); startSkill(skillId); return; }
  }
  if (event.code === "Escape" && (game.interactingWorkbenchSlotId || game.innerWorldOpen)) { closeWorkbenchInteraction(); return; }
  if (event.code === "KeyI" && !game.interactingWorkbenchSlotId && !game.innerWorldOpen) {
    event.preventDefault(); openInnerWorldInteraction(); return;
  }
  if ((game.interactingWorkbenchSlotId || game.innerWorldOpen) && ["KeyW","KeyA","KeyS","KeyD","Space"].includes(event.code)) {
    event.preventDefault(); return;
  }
  if (["KeyW","KeyA","KeyS","KeyD","Space"].includes(event.code)) event.preventDefault();
  game.keys.add(event.code);
  if (event.code === "Space") fireBullet();
});
window.addEventListener("keyup", (event) => game.keys.delete(event.code));
window.addEventListener("blur", () => game.keys.clear());

function fireBullet() {
  if (game.gameOver || game.player.fireCooldown > 0) return;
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

function spawnEnemy(kind = "stalker") {
  if (game.gameOver || game.enemies.length >= 14) return false;
  const angle = Math.random() * Math.PI * 2;
  const distance = 520 + Math.random() * 190;
  const x = Math.max(35, Math.min(world.width - 35, game.player.x + Math.cos(angle) * distance));
  const y = Math.max(35, Math.min(world.height - 35, game.player.y + Math.sin(angle) * distance));
  const archetype = {
    stalker: { hp: 54, radius: 16, speed: 72, contactDamage: 9, cooldown: .7 },
    runner: { hp: 34, radius: 12, speed: 118, contactDamage: 6, cooldown: .52 },
    brute: { hp: 126, radius: 23, speed: 43, contactDamage: 17, cooldown: .95 },
    spitter: { hp: 46, radius: 15, speed: 52, contactDamage: 5, cooldown: 1.65 }
  }[kind];
  game.enemies.push({
    kind, x, y, hp: archetype.hp, maxHp: archetype.hp,
    radius: archetype.radius, speed: archetype.speed,
    contactDamage: archetype.contactDamage,
    attackCooldown: 0, attackInterval: archetype.cooldown,
    phase: Math.random() * Math.PI * 2
  });
  return true;
}

const encounterPlans = {
  1: ["stalker", "stalker", null, "stalker", "stalker"],
  2: ["stalker", "runner", null, "spitter", "runner"],
  3: ["runner", "spitter", null, "brute", "spitter"]
};

function beginEncounterWave(number) {
  game.wave.number = number;
  game.wave.phase = "briefing";
  game.wave.phaseTimer = number === 1 ? 2.5 : 2.2;
  game.wave.spawnTimer = 0;
  game.wave.spawnQueue = (encounterPlans[number] || []).slice();
  game.wave.initialized = true;
  showToast("遭遇阶段 " + number + " / 3 · " + (number === 1 ? "接敌训练" : number === 2 ? "混合压制" : "重型收束"));
}

function updateEncounterDirector(dt) {
  const mission = state?.mission;
  if (!mission) return;
  if (mission.completed) {
    game.wave.phase = "complete";
    game.wave.spawnQueue = [];
    return;
  }

  const confirmedWave = mission.wave || 1;
  if (!game.wave.initialized) beginEncounterWave(confirmedWave);

  if (confirmedWave > game.wave.number) {
    if (game.enemies.length > 0 || game.wave.spawnQueue.length > 0) return;
    if (game.wave.phase !== "intermission") {
      game.wave.phase = "intermission";
      game.wave.phaseTimer = 4.5;
      showToast("第 " + game.wave.number + " 波已清除 · 整备时间 4.5 秒");
      return;
    }
    game.wave.phaseTimer -= dt;
    if (game.wave.phaseTimer <= 0) beginEncounterWave(confirmedWave);
    return;
  }

  if (game.wave.phase === "briefing") {
    game.wave.phaseTimer -= dt;
    if (game.wave.phaseTimer <= 0) game.wave.phase = "spawning";
    return;
  }

  if (game.wave.phase === "spawning") {
    game.wave.spawnTimer -= dt;
    if (game.wave.spawnTimer <= 0 && game.wave.spawnQueue.length > 0) {
      const next = game.wave.spawnQueue.shift();
      if (next === null) {
        game.wave.spawnTimer = 1.25;
      } else if (spawnEnemy(next)) {
        game.wave.spawnTimer = .62;
      } else {
        game.wave.spawnQueue.unshift(next);
        game.wave.spawnTimer = .35;
      }
    }
    if (game.wave.spawnQueue.length === 0) game.wave.phase = "combat";
    return;
  }

  if (game.wave.phase === "combat" && game.enemies.length === 0) {
    game.wave.phase = "awaiting_confirmation";
  }
}

function update(dt) {
  if (!state?.isLaunched) { updateHud(); return; }
  if (game.gameOver) { updateHud(); return; }
  game.elapsed += dt;
  const p = game.player;
  const dx = (game.keys.has("KeyD") ? 1 : 0) - (game.keys.has("KeyA") ? 1 : 0);
  const dy = (game.keys.has("KeyS") ? 1 : 0) - (game.keys.has("KeyW") ? 1 : 0);
  const magnitude = Math.hypot(dx, dy) || 1;
  p.x = Math.max(24, Math.min(world.width - 24, p.x + dx / magnitude * 245 * dt));
  p.y = Math.max(24, Math.min(world.height - 24, p.y + dy / magnitude * 245 * dt));
  p.fireCooldown = Math.max(0, p.fireCooldown - dt);
  p.hurtCooldown = Math.max(0, p.hurtCooldown - dt);
  p.invulnerability = Math.max(0, p.invulnerability - dt);
  const machineX = game.player.x - 115, machineY = game.player.y + 15;
  for (const marble of game.jarMarbles) {
    marble.age += dt;
    marble.originX = machineX; marble.originY = machineY;
    if (marble.fading) {
      marble.fadeAge += dt;
      continue;
    }
    if (!marble.settled) {
      marble.vy += 300 * dt;
      marble.x += marble.vx * dt;
      marble.y += marble.vy * dt;
      if (marble.pegCooldown > 0) marble.pegCooldown -= dt;
      if (marble.pegCooldown <= 0) {
        for (let row = 0; row < 5; row++) {
          for (let col = 0; col < 3; col++) {
            const pegX = machineX + 22 + col * 32 + (row % 2 ? 16 : 0);
            const pegY = machineY + 31 + row * 21;
            const dx = marble.x - pegX, dy = marble.y - pegY;
            if (dx * dx + dy * dy < 95) {
              marble.vx = (dx < 0 ? -1 : 1) * (75 + Math.random() * 55);
              marble.vy = Math.max(55, Math.abs(marble.vy) * .62);
              marble.pegCooldown = .075;
              break;
            }
          }
          if (marble.pegCooldown > 0) break;
        }
      }
      if (marble.x < machineX + 10 || marble.x > machineX + 102) marble.vx *= -.72;
      if (marble.y >= machineY + 133) marble.settled = true;
    }
    if (marble.settled) {
      const target = marbleSlotTarget(marble);
      marble.x += (target.x - marble.x) * Math.min(1, dt * 9);
      marble.y += (target.y - marble.y) * Math.min(1, dt * 9);
    }
  }
  const fadingMarbles = game.jarMarbles.filter(marble => marble.fading && marble.fadeAge > 0.45);
  for (const marble of fadingMarbles) burst(marble.x, marble.y, marble.color, 5);
  game.jarMarbles = game.jarMarbles.filter(marble => !fadingMarbles.includes(marble));
  updateEncounterDirector(dt);

  for (const enemy of game.enemies) {
    const dxToPlayer = p.x - enemy.x, dyToPlayer = p.y - enemy.y;
    const distanceToPlayer = Math.hypot(dxToPlayer, dyToPlayer) || 1;
    const angle = Math.atan2(dyToPlayer, dxToPlayer);
    enemy.phase += dt * (enemy.kind === "runner" ? 8 : 3);
    const speed = enemy.speed * slowFactorAt(enemy.x, enemy.y);
    if (enemy.kind === "spitter") {
      const direction = distanceToPlayer > 390 ? 1 : distanceToPlayer < 285 ? -1 : 0;
      enemy.x += Math.cos(angle) * speed * direction * dt;
      enemy.y += Math.sin(angle) * speed * direction * dt;
      enemy.attackCooldown = Math.max(0, enemy.attackCooldown - dt);
      if (distanceToPlayer < 680 && enemy.attackCooldown <= 0) {
        const shotAngle = Math.atan2(p.y - enemy.y, p.x - enemy.x);
        game.enemyShots.push({
          x: enemy.x, y: enemy.y,
          vx: Math.cos(shotAngle) * 285, vy: Math.sin(shotAngle) * 285,
          life: 2.6, damage: 11
        });
        enemy.attackCooldown = enemy.attackInterval;
      }
    } else {
      const sway = enemy.kind === "runner" ? Math.sin(enemy.phase) * 32 : 0;
      const side = angle + Math.PI / 2;
      enemy.x += (Math.cos(angle) * speed + Math.cos(side) * sway) * dt;
      enemy.y += (Math.sin(angle) * speed + Math.sin(side) * sway) * dt;
      enemy.attackCooldown = Math.max(0, enemy.attackCooldown - dt);
      if (distanceToPlayer < enemy.radius + 16 && enemy.attackCooldown <= 0) {
        damagePlayer(enemy.contactDamage, enemy.kind === "brute" ? 10 : 7);
        enemy.attackCooldown = enemy.attackInterval;
      }
    }
  }

  for (const shot of game.enemyShots) {
    shot.x += shot.vx * dt; shot.y += shot.vy * dt; shot.life -= dt;
    if (shot.life > 0 && Math.hypot(shot.x - p.x, shot.y - p.y) < 19 && p.hurtCooldown <= 0) {
      damagePlayer(shot.damage, 6);
      shot.life = 0;
      burst(shot.x, shot.y, colors.red, 6);
    }
  }
  game.enemyShots = game.enemyShots.filter(shot =>
    shot.life > 0 && shot.x > 0 && shot.y > 0 && shot.x < world.width && shot.y < world.height);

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
  // Active skill effects are synchronized from the authoritative Host Tick state.
  game.cameraShake = Math.max(0, game.cameraShake - dt * 25);
  tickAccumulator += dt;
  if (tickAccumulator >= .1) {
    tickAccumulator -= .1;
    hostTick();
  }
  updateHud();
}

function damagePlayer(damage, shake) {
  const p = game.player;
  if (p.invulnerability > 0 || p.hurtCooldown > 0 || game.gameOver) return;
  p.hp = Math.max(0, p.hp - damage);
  p.hurtCooldown = .55;
  game.cameraShake = shake;
  if (p.hp > 0) return;
  game.lives = Math.max(0, game.lives - 1);
  if (game.lives === 0) {
    game.gameOver = true;
    game.keys.clear();
    showToast("任务失败 · 按右上角重置世界重新开始");
    return;
  }
  p.hp = 100;
  p.invulnerability = 2.4;
  p.hurtCooldown = 1.2;
  game.enemyShots = [];
  game.enemies = game.enemies.filter(enemy => Math.hypot(enemy.x - p.x, enemy.y - p.y) > 220);
  showToast("装甲重启 · 剩余生命 " + game.lives);
}

function burst(x, y, color, count) {
  for (let i = 0; i < count; i++) {
    const angle = Math.random() * Math.PI * 2;
    const speed = 35 + Math.random() * 150;
    game.particles.push({ x, y, vx: Math.cos(angle) * speed, vy: Math.sin(angle) * speed, life: .25 + Math.random() * .3, color });
  }
}

function elementColor(element) {
  return element === "火" ? "#ff9b54" : element === "电" ? "#70d8ff" : element === "冰" ? "#b7eaff" : "#c8a6ff";
}

function applySkillEffect(event) {
  if (event.kind !== "SkillReleased") return;
  burst(event.x, event.y, elementColor(event.element), 24);
  game.cameraShake = event.skillId === "pulse" ? 4 : event.skillId === "skill.chain-lightning" ? 7 : 5;
  const name = state?.skills?.find(skill => skill.id === event.skillId)?.name || event.skillId;
  showToast("V3 Delivered · " + (event.element || "未知") + "元素「" + name + "」已启动");
}

function beamSegment(originX, originY, targetX, targetY, maxLength) {
  const dx = targetX - originX, dy = targetY - originY;
  const distance = Math.hypot(dx, dy);
  const safeDistance = distance || 1;
  const length = Math.min(distance, maxLength);
  const ux = dx / safeDistance, uy = dy / safeDistance;
  return {
    x1: originX, y1: originY,
    x2: originX + ux * length, y2: originY + uy * length,
    ux, uy, length, halfWidth: 0
  };
}

function distanceToSegment(x, y, segment) {
  const dx = segment.x2 - segment.x1, dy = segment.y2 - segment.y1;
  const lengthSquared = dx * dx + dy * dy;
  const t = lengthSquared === 0 ? 0 : Math.max(0, Math.min(1,
    ((x - segment.x1) * dx + (y - segment.y1) * dy) / lengthSquared));
  return Math.hypot(x - (segment.x1 + dx * t), y - (segment.y1 + dy * t));
}

// 扇形齐射：固定夹角，预览与命中都调用这一个函数，避免两套几何。
const FAN_STEP_RAD = 0.16;
function fanSegments(skill, originX, originY, targetX, targetY) {
  const count = Math.max(1, skill.fanCount || 5);
  const baseAngle = Math.atan2(targetY - originY, targetX - originX);
  const segments = [];
  for (let i = 0; i < count; i += 1) {
    const angle = baseAngle + (i - (count - 1) / 2) * FAN_STEP_RAD;
    const endX = originX + Math.cos(angle) * skill.length;
    const endY = originY + Math.sin(angle) * skill.length;
    const segment = beamSegment(originX, originY, endX, endY, skill.length);
    segment.ux = Math.cos(angle); segment.uy = Math.sin(angle);
    segments.push(segment);
  }
  return segments;
}

// 链式：从目标点开始逐跳找最近的未命中单位，最多 maxJumps 个。
function chainTargets(x, y, radius, maxJumps) {
  const remaining = [...game.enemies];
  const hits = [];
  let cursorX = x, cursorY = y;
  while (hits.length < maxJumps && remaining.length) {
    let best = null, bestDistance = Infinity;
    for (const enemy of remaining) {
      const distance = Math.hypot(enemy.x - cursorX, enemy.y - cursorY);
      if (distance <= radius && distance < bestDistance) { best = enemy; bestDistance = distance; }
    }
    if (!best) break;
    hits.push({ x: best.x, y: best.y, enemy: best });
    remaining.splice(remaining.indexOf(best), 1);
    cursorX = best.x; cursorY = best.y;
  }
  return hits;
}

// 减速只来自已交付的控制场；离开范围立即恢复，不写回任何领域状态。
function slowFactorAt(x, y) {
  let factor = 1;
  for (const effect of game.effects) {
    if (effect.type !== "frost" || !effect.slowPercent) continue;
    if (Math.hypot(x - effect.x, y - effect.y) <= effect.radius)
      factor = Math.min(factor, 1 - effect.slowPercent / 100);
  }
  return factor;
}

function applyEffectDamage(effect) {
  if (effect.type === "pulse" || effect.type === "frost") {
    // The preview circle and hit test share the same radius. Enemy sprite size
    // does not silently enlarge the advertised skill coverage.
    for (const enemy of game.enemies) {
      if (Math.hypot(enemy.x - effect.x, enemy.y - effect.y) <= effect.radius)
        enemy.hp -= effect.damagePerTick;
    }
    burst(effect.x, effect.y, elementColor(effect.element), 3);
    return;
  }
  if (effect.type === "fan") {
    for (const segment of effect.segments) {
      for (const enemy of game.enemies) {
        if (distanceToSegment(enemy.x, enemy.y, segment) <= effect.width / 2)
          enemy.hp -= effect.damagePerTick;
      }
      burst(segment.x2, segment.y2, elementColor(effect.element), 1);
    }
    return;
  }
  if (effect.type === "chain") return; // 链式伤害在创建时一次性结算。
  const segment = {
    x1: effect.x1, y1: effect.y1, x2: effect.x2, y2: effect.y2
  };
  for (const enemy of game.enemies) {
    // The visible beam width is the exact full hit width; use the same
    // capsule distance for its rounded visual end caps and combat test.
    if (distanceToSegment(enemy.x, enemy.y, segment) <= effect.width / 2)
      enemy.hp -= effect.damagePerTick;
  }
  burst(effect.x2, effect.y2, elementColor(effect.element), 2);
}

// 效果种类来自技能定义（Host 契约面），前端不按 SkillId 硬编码分支。
function createEffect(item) {
  const skill = state?.skills?.find(candidate => candidate.id === item.skillId) || {};
  const kind = skill.effectKind || (item.skillId === "pulse" ? "Circle" : "Beam");
  const seconds = (item.durationTicks ?? 0) / 10;
  if (kind === "Chain") {
    const hits = chainTargets(item.x, item.y, item.radius || skill.radius || 0, 3);
    hits.forEach((hit, index) => { hit.enemy.hp -= Math.round(item.damage * Math.pow(0.85, index)); });
    const points = [{ x: item.originX, y: item.originY }, { x: item.x, y: item.y }, ...hits.map(hit => ({ x: hit.x, y: hit.y }))];
    for (const point of points) burst(point.x, point.y, elementColor(item.element), 4);
    return { id: item.id, type: "chain", element: item.element, points, age: 0, duration: seconds, maxTicks: 0, damageTicksApplied: 0, damagePerTick: 0, tickInterval: 1 };
  }
  if (kind === "Fan") {
    return { id: item.id, type: "fan", element: item.element, segments: fanSegments(skill, item.originX, item.originY, item.x, item.y), width: item.width, age: 0, duration: seconds, maxTicks: 8, damageTicksApplied: 0, damagePerTick: item.damage / 8, tickInterval: 2 };
  }
  if (kind === "Frost") {
    return { id: item.id, type: "frost", element: item.element, x: item.x, y: item.y, radius: item.radius, slowPercent: skill.slowPercent || 0, age: 0, duration: seconds, maxTicks: 8, damageTicksApplied: 0, damagePerTick: item.damage / 8, tickInterval: Math.max(1, Math.floor((item.durationTicks || 40) / 8)) };
  }
  if (kind === "Beam") {
    const segment = beamSegment(item.originX, item.originY, item.x, item.y, item.length);
    return { id: item.id, type: "beam", element: item.element, x1: segment.x1, y1: segment.y1, x2: segment.x2, y2: segment.y2, width: item.width, age: 0, duration: seconds, maxTicks: 10, damageTicksApplied: 0, damagePerTick: item.damage / 10, tickInterval: 2 };
  }
  return { id: item.id, type: "pulse", element: item.element, x: item.x, y: item.y, radius: item.radius, age: 0, duration: seconds, maxTicks: 6, damageTicksApplied: 0, damagePerTick: item.damage / 6, tickInterval: 5 };
}

function syncActiveEffects(activeEffects) {
  const activeIds = new Set();
  for (const item of activeEffects ?? []) {
    activeIds.add(item.id);
    let effect = game.effects.find(candidate => candidate.id === item.id);
    if (!effect) {
      effect = createEffect(item);
      game.effects.push(effect);
    }
    const elapsedTicks = item.durationTicks - item.remainingTicks;
    effect.age = elapsedTicks / 10;
    const dueDamageTicks = Math.min(effect.maxTicks, Math.ceil(elapsedTicks / effect.tickInterval));
    while (effect.damageTicksApplied < dueDamageTicks) {
      applyEffectDamage(effect);
      effect.damageTicksApplied++;
    }
  }
  game.effects = game.effects.filter(effect => activeIds.has(effect.id));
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
  drawEnemyShots();
  drawPlayer();
  drawParticles();
  drawJarMarbles();
  drawPreview();
  ctx.restore();
  drawCrosshair();
  if (game.gameOver) drawGameOver();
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
  for (let i = 0; i < 6; i++) {
    const x = 240 + i * 420;
    ctx.fillStyle = "#c5a16a22";
    ctx.beginPath(); ctx.arc(x, 90, 5, 0, Math.PI * 2); ctx.fill();
  }
}

function drawPlayer() {
  const p = game.player;
  const angle = Math.atan2(game.mouse.worldY - p.y, game.mouse.worldX - p.x);
  if (p.invulnerability > 0 && Math.floor(p.invulnerability * 12) % 2 === 0) return;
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
    const style = enemy.kind === "spitter"
      ? { fill: "#183b43", stroke: "#72d8ce", eye: "#d2fff4" }
      : enemy.kind === "runner"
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
function drawEnemyShots() {
  for (const shot of game.enemyShots) {
    ctx.fillStyle = "#ff7d78";
    ctx.shadowBlur = 12; ctx.shadowColor = "#ff625f";
    ctx.beginPath(); ctx.arc(shot.x, shot.y, 6, 0, Math.PI * 2); ctx.fill();
    ctx.shadowBlur = 0;
  }
}
function drawGameOver() {
  ctx.save();
  ctx.fillStyle = "#050b12bb"; ctx.fillRect(0, 0, viewWidth, viewHeight);
  ctx.textAlign = "center";
  ctx.fillStyle = "#ff9290"; ctx.font = "700 34px 'Barlow Condensed'";
  ctx.fillText("RUN FAILED", viewWidth / 2, viewHeight / 2 - 12);
  ctx.fillStyle = "#d2e1eb"; ctx.font = "12px 'DM Mono'";
  ctx.fillText("点击右上角「重置世界」再次出击", viewWidth / 2, viewHeight / 2 + 20);
  ctx.restore();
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
    if (effect.type === "pulse" || effect.type === "frost") {
      // The field edge is the actual damage radius; only opacity pulses over time.
      ctx.globalAlpha = Math.max(.28, 1 - progress * .62);
      ctx.fillStyle = elementColor(effect.element) + "22"; ctx.strokeStyle = elementColor(effect.element);
      ctx.lineWidth = 3 + Math.sin(effect.age * 12) * 1.2;
      ctx.beginPath(); ctx.arc(effect.x, effect.y, effect.radius, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
      ctx.setLineDash([7, 6]); ctx.lineWidth = 1;
      ctx.beginPath(); ctx.arc(effect.x, effect.y, effect.radius * .94, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]);
      if (effect.type === "frost") {
        ctx.fillStyle = "#b7eaff"; ctx.font = "10px 'DM Mono'";
        ctx.fillText("减速 " + effect.slowPercent + "%", effect.x - 26, effect.y - effect.radius - 8);
      }
      ctx.globalAlpha = 1;
      continue;
    }
    if (effect.type === "chain") {
      ctx.globalAlpha = 1 - progress;
      ctx.strokeStyle = elementColor(effect.element); ctx.lineWidth = 2.4;
      ctx.shadowBlur = 18; ctx.shadowColor = elementColor(effect.element);
      ctx.beginPath();
      effect.points.forEach((point, index) => index ? ctx.lineTo(point.x, point.y) : ctx.moveTo(point.x, point.y));
      ctx.stroke(); ctx.shadowBlur = 0;
      ctx.fillStyle = "#fff2cf";
      for (const point of effect.points) { ctx.beginPath(); ctx.arc(point.x, point.y, 4, 0, Math.PI * 2); ctx.fill(); }
      ctx.globalAlpha = 1;
      continue;
    }
    if (effect.type === "fan") {
      ctx.globalAlpha = 1 - progress;
      ctx.strokeStyle = elementColor(effect.element); ctx.lineWidth = effect.width; ctx.lineCap = "round";
      ctx.shadowBlur = 18; ctx.shadowColor = elementColor(effect.element);
      for (const segment of effect.segments) {
        ctx.beginPath(); ctx.moveTo(segment.x1, segment.y1); ctx.lineTo(segment.x2, segment.y2); ctx.stroke();
      }
      ctx.shadowBlur = 0;
      ctx.globalAlpha = 1;
      continue;
    }
    ctx.globalAlpha = 1 - progress;
    ctx.strokeStyle = elementColor(effect.element); ctx.lineWidth = effect.width;
    ctx.lineCap = "round"; ctx.shadowBlur = 24; ctx.shadowColor = elementColor(effect.element);
    ctx.beginPath(); ctx.moveTo(effect.x1, effect.y1); ctx.lineTo(effect.x2, effect.y2); ctx.stroke();
    ctx.shadowBlur = 0; ctx.lineWidth = 3; ctx.strokeStyle = "#f0e8ff";
    ctx.beginPath(); ctx.moveTo(effect.x1, effect.y1); ctx.lineTo(effect.x2, effect.y2); ctx.stroke();
    ctx.globalAlpha = 1;
  }
}
function marbleSlotTarget(marble) {
  const perRow = 6;
  const row = Math.floor((marble.slot ?? 0) / perRow);
  const col = (marble.slot ?? 0) % perRow;
  return { x: marble.originX + 16 + col * 15, y: marble.originY + 140 - row * 16 };
}

function marbleColor(element) {
  return element === "冰" ? "#8dd9ff" : element === "电" ? "#e7c5ff" : "#ffcf79";
}

// 快照决定"有哪些弹珠、在哪个槽"；JarId 是唯一身份，下标只是显示槽位。
// Jar 从快照消失表示被转移/交付/消耗：播放消耗动画，而不是让弹珠凭空落底消失。
function reconcileJarMarbles(next) {
  const visible = new Map();
  for (const jar of (next?.resourceJars ?? [])) {
    if (!jar.jarId) continue;
    visible.set(jar.jarId, { slot: jar.index ?? 0, element: jar.element, type: jar.type });
  }
  const index = game.jarMarbleIndex;
  for (const [jarId, info] of visible) {
    let marble = index.get(jarId);
    if (!marble) {
      marble = {
        jarId, slot: info.slot, color: marbleColor(info.element),
        x: game.player.x - 59, y: game.player.y + 30,
        originX: game.player.x - 115, originY: game.player.y + 15,
        vx: (Math.random() - .5) * 24, vy: 45, age: 0, pegCooldown: 0,
        settled: false, fading: false, fadeAge: 0
      };
      index.set(jarId, marble);
      game.jarMarbles.push(marble);
    } else {
      marble.slot = info.slot;
      marble.color = marbleColor(info.element);
    }
  }
  for (const [jarId, marble] of [...index]) {
    if (visible.has(jarId)) continue;
    index.delete(jarId);
    marble.fading = true;
    marble.fadeAge = 0;
    burst(marble.x, marble.y, marble.color, 6);
  }
}

function drawJarMachine(left, top) {
  ctx.save();
  ctx.fillStyle = "#0a1724dd"; ctx.strokeStyle = "#4d8796"; ctx.lineWidth = 2;
  ctx.beginPath(); ctx.roundRect(left, top, 112, 154, 9); ctx.fill(); ctx.stroke();
  ctx.fillStyle = "#80cbd5"; ctx.font = "9px 'DM Mono'"; ctx.fillText("JAR FOUNDRY", left + 13, top + 14);
  for (let row = 0; row < 5; row++) {
    for (let col = 0; col < 3; col++) {
      const pegX = left + 22 + col * 32 + (row % 2 ? 16 : 0);
      const pegY = top + 31 + row * 21;
      ctx.fillStyle = "#527286"; ctx.strokeStyle = "#a1c5d1"; ctx.lineWidth = 1;
      ctx.beginPath(); ctx.arc(pegX, pegY, 3.3, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    }
  }
  ctx.fillStyle = "#142f3c"; ctx.strokeStyle = "#69c9d6"; ctx.lineWidth = 2;
  ctx.beginPath(); ctx.roundRect(left + 7, top + 133, 98, 14, 4); ctx.fill(); ctx.stroke();
  ctx.restore();
}

function drawJarMarbles() {
  if (!game.jarMarbles.length) return;
  const drawnMachines = new Set();
  for (const marble of game.jarMarbles) {
    const key = marble.originX + ":" + marble.originY;
    if (!drawnMachines.has(key)) {
      drawnMachines.add(key);
      drawJarMachine(marble.originX, marble.originY);
    }
  }
  for (const marble of game.jarMarbles) {
    ctx.save();
    if (marble.fading) ctx.globalAlpha = Math.max(0, 1 - marble.fadeAge / 0.45);
    ctx.shadowBlur = 18; ctx.shadowColor = marble.color;
    ctx.fillStyle = marble.color;
    ctx.beginPath(); ctx.arc(marble.x, marble.y, 8 + Math.sin(marble.age * 18) * 1.5, 0, Math.PI * 2); ctx.fill();
    ctx.shadowBlur = 0; ctx.strokeStyle = "#e8fbff"; ctx.lineWidth = 1.5;
    ctx.beginPath(); ctx.arc(marble.x, marble.y, 11, 0, Math.PI * 2); ctx.stroke();
    ctx.fillStyle = "#ffffffbb"; ctx.beginPath(); ctx.arc(marble.x - 2.5, marble.y - 3, 2, 0, Math.PI * 2); ctx.fill();
    ctx.restore();
  }
}

function drawPreview() {
  const skill = state?.skills?.find(item => item.id === game.selectedSkill);
  if (!skill) return;
  const target = screenToWorld(game.mouse.x, game.mouse.y);
  const kind = skill.effectKind || "Circle";
  if (kind === "Circle" || kind === "Frost") {
    ctx.fillStyle = "#61d8e817"; ctx.strokeStyle = "#76e5efaa"; ctx.lineWidth = 2;
    ctx.setLineDash([8, 6]); ctx.beginPath(); ctx.arc(target.x, target.y, skill.radius, 0, Math.PI * 2); ctx.fill(); ctx.stroke(); ctx.setLineDash([]);
    ctx.strokeStyle = "#a5edf0aa"; ctx.lineWidth = 1;
    ctx.beginPath(); ctx.moveTo(target.x, target.y); ctx.lineTo(target.x + skill.radius, target.y); ctx.stroke();
    ctx.fillStyle = "#a5edf0"; ctx.font = "12px 'DM Mono'";
    ctx.fillText((kind === "Frost" ? "减速场 R " : "半径 R ") + skill.radius, target.x + skill.radius + 9, target.y - 5);
    return;
  }
  if (kind === "Chain") {
    ctx.strokeStyle = "#e9bd76aa"; ctx.lineWidth = 2; ctx.setLineDash([6, 6]);
    ctx.beginPath(); ctx.arc(target.x, target.y, skill.radius, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]);
    ctx.fillStyle = "#e9bd76"; ctx.font = "12px 'DM Mono'";
    ctx.fillText("首跳搜索 R " + skill.radius + " · 共 3 跳", target.x + skill.radius + 9, target.y - 5);
    return;
  }
  if (kind === "Fan") {
    const segments = fanSegments(skill, game.player.x, game.player.y, target.x, target.y);
    for (const segment of segments) {
      ctx.strokeStyle = "#c49aff1f"; ctx.lineWidth = skill.width; ctx.lineCap = "round";
      ctx.beginPath(); ctx.moveTo(segment.x1, segment.y1); ctx.lineTo(segment.x2, segment.y2); ctx.stroke();
      ctx.strokeStyle = "#d2b5ff88"; ctx.lineWidth = 1.2; ctx.setLineDash([6, 5]);
      ctx.beginPath(); ctx.moveTo(segment.x1, segment.y1); ctx.lineTo(segment.x2, segment.y2); ctx.stroke(); ctx.setLineDash([]);
    }
    ctx.fillStyle = "#d9c5ff"; ctx.font = "12px 'DM Mono'";
    ctx.fillText("扇形 " + (skill.fanCount || 5) + " 向 · 单条 W" + skill.width + " / L" + skill.length, target.x + 9, target.y - 5);
    return;
  }
  const segment = beamSegment(game.player.x, game.player.y, target.x, target.y, skill.length);
  const nx = -segment.uy, ny = segment.ux;
  ctx.strokeStyle = "#c49aff22"; ctx.lineWidth = skill.width; ctx.lineCap = "round";
  ctx.beginPath(); ctx.moveTo(segment.x1, segment.y1); ctx.lineTo(segment.x2, segment.y2); ctx.stroke();
  ctx.strokeStyle = "#d2b5ffbb"; ctx.lineWidth = 1.5; ctx.setLineDash([7, 5]); ctx.lineCap = "butt";
  ctx.beginPath();
  ctx.moveTo(segment.x1 + nx * skill.width / 2, segment.y1 + ny * skill.width / 2);
  ctx.lineTo(segment.x2 + nx * skill.width / 2, segment.y2 + ny * skill.width / 2);
  ctx.moveTo(segment.x1 - nx * skill.width / 2, segment.y1 - ny * skill.width / 2);
  ctx.lineTo(segment.x2 - nx * skill.width / 2, segment.y2 - ny * skill.width / 2);
  ctx.stroke(); ctx.setLineDash([]);
  ctx.fillStyle = "#d9c5ff"; ctx.font = "12px 'DM Mono'";
  ctx.fillText("全宽 W " + skill.width + " / 最大长度 L " + skill.length, segment.x2 + 9, segment.y2 - 8);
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
  $("#life-count").textContent = game.lives;
  $("#enemy-count").textContent = game.enemies.length;
  $("#local-time").textContent = new Date(game.elapsed * 1000).toISOString().slice(14, 19);
}

function renderState(next) {
  if (state && next.tick < state.tick) lastEventId = 0;
  state = next;
  reconcileJarMarbles(state);
  document.body.classList.toggle("precombat", !state.isLaunched);
  const characterLabels = { "ranger-01": "RANGER-01", "storm-02": "STORM-02", "frost-03": "FROST-03" };
  $("#player-unit-name").textContent = characterLabels[state.characterId] || state.characterId.toUpperCase();
  renderLoadoutSkillSlots(state);
  $("#world-clock").textContent = "T" + String(state.tick).padStart(4, "0");
  const activeEffects = state.activeEffects ?? [];
  $("#active-effects").textContent = activeEffects.length
    ? activeEffects.map(effect => (state.skills.find(skill => skill.id === effect.skillId)?.name || effect.skillId) + " · 剩余 " + effect.remainingTicks + " Tick").join(" / ")
    : "当前没有持续效果";
  const affinities = (state.innateAttributes ?? []).map(value => value === "Yin" ? "阴" : value === "Yang" ? "阳" : value);
  $("#innate-attributes").textContent = affinities.join(" / ") || "未定义";
  $("#free-jars").textContent = state.freeJars;
  $("#reserved-jars").textContent = state.reservedJars;
  $("#available-liquid").textContent = state.availableLiquid;
  $("#world-version").textContent = state.worldVersion;
  $("#scheduler-events").textContent = state.scheduler?.events ?? 0;
  $("#scheduler-waiting").textContent = state.scheduler?.waiting ?? 0;
  $("#scheduler-state").textContent = state.scheduler?.blocked ? "BLOCKED" : state.scheduler?.events ? "ADVANCING" : "IDLE";

  renderSkillList(state);
  renderWorkbenchPanel(state);
  if (game.interactingWorkbenchSlotId) renderWorkbenchInteraction(state, game.interactingWorkbenchSlotId);
  if (game.innerWorldOpen) renderInnerWorldResources(state);
  const resourceLiquids = (state.resourceLiquids ?? []).filter(item => item.count > 0);
  const activeLiquid = resourceLiquids[0] ?? null;
  $("#liquid-count").textContent = activeLiquid?.count ?? 0;
  $("#liquid-type").textContent = "液体槽 · " + (activeLiquid?.type === "Yin" ? "阴液" : activeLiquid?.type === "Yang" ? "阳液" : "空");
  $("#available-liquid").textContent = state.availableResourceLiquid ?? 0;
  renderJarInventory(state.resourceJars);
  const selected = state.skills.find(skill => skill.id === game.selectedSkill);
  if (selected) {
    $("#preview-description").textContent = "「" + selected.name + "」" + skillGeometryText(selected)
      + "；需求 " + skillDemandText(selected) + "。预览只读世界状态，不改变 V3。";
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
    // JarProduced 只作为生成提示；弹珠实体由 reconcileJarMarbles 按 JarId 从快照建立。
    if (event.kind === "SkillStoneUnlocked") showToast("任务完成 · 获得定向光束技能石与第二技能槽");
  }
  syncActiveEffects(state.activeEffects);
}
const skillSymbols = { pulse: "◎", beam: "⌁", "skill.chain-lightning": "⚡", "skill.frost-field": "❄", "skill.star-barrage": "✶" };
const tierNames = { Low: "低级", Mid: "中级", High: "高级" };
const polarityNames = { Neutral: "中性", Positive: "阳性", Negative: "阴性" };
const polarityColors = { Positive: "#e9bd76", Negative: "#c49aff", Neutral: "#65d9e7" };

// 订单卡的几何描述必须与预览、命中使用同一组 Host 参数（docs/06 §4、§8）。
function skillGeometryText(skill) {
  const seconds = ((skill.durationTicks ?? 0) / 10).toFixed(1);
  switch (skill.effectKind) {
    case "Fan": return "扇形 " + (skill.fanCount || 5) + " 向 · 单条 W" + skill.width + " / L" + skill.length + " · " + seconds + " 秒";
    case "Chain": return "链式 3 跳 · 每跳 R" + skill.radius + " · " + seconds + " 秒";
    case "Frost": return "控制场 R" + skill.radius + " · 减速 " + (skill.slowPercent || 0) + "% · " + seconds + " 秒";
    case "Beam": return "覆盖带 W" + skill.width + " / L" + skill.length + " · " + seconds + " 秒";
    default: return "领域 R" + skill.radius + " · " + seconds + " 秒";
  }
}
function skillDemandText(skill) {
  const lines = skill.demand ?? [];
  return lines.length
    ? lines.map(line => line.shape + "/" + line.liquid + " ×" + line.count).join(" + ")
    : "—";
}
// 需求说"要什么形状"，库存说"现在有什么形状"：两者必须能一眼对上。
function skillStockText(skill, counts) {
  const shapes = [...new Set((skill.demand ?? []).map(line => line.shape))];
  if (!shapes.length) return "";
  const parts = shapes.map(shape => shape + "×" + (counts.get(shape) || 0));
  const missing = shapes.filter(shape => !counts.get(shape));
  return "库存 " + parts.join(" · ") + (missing.length ? " · 缺 " + missing.join("、") : "");
}
function renderSkillList(snapshot) {
  const host = $("#skill-list");
  if (!host || !snapshot) return;
  const assignments = snapshot.skillSlotAssignments ?? [];
  const counts = new Map();
  for (const jar of snapshot.resourceJars ?? []) {
    const shape = jar.shape || String(jar.type || "").split("/")[0];
    counts.set(shape, (counts.get(shape) || 0) + 1);
  }
  const assigned = assignments.filter(Boolean);
  if (assigned.length && !assigned.includes(game.selectedSkill)) game.selectedSkill = assigned[0];
  host.innerHTML = assignments.map((id, slotIndex) => {
    if (!id) {
      return `<div class="skill-card empty"><span class="skill-hotkey">${slotIndex + 1}</span><span class="skill-symbol">·</span><span class="skill-copy"><b>空槽</b><small>在战前构筑中装配订单</small></span></div>`;
    }
    const skill = snapshot.skills.find(item => item.id === id);
    if (!skill) return "";
    const status = !skill.unlocked ? "未解锁" : skill.running ? "执行中" : skill.feasible ? "可运行" : "等待资源";
    // 代价分两套口径：预计来自计划（预测），实际来自执行事件（事实），不得互相冒充（ADR-0008 V8）。
    const costLabel = "预计 " + (skill.predictedCost || 0) + " · 实际 " + (skill.actualCost || 0);
    const progress = !skill.unlocked ? "完成任务获得技能石"
      : skill.running ? "STEP " + skill.stepCount + " · EVT " + skill.eventCount + " · " + costLabel
      : skill.feasible ? "READY · " + costLabel : "SOLVING";
    const classes = ["skill-card"];
    if (skill.feasible) classes.push("ready");
    if (skill.running) classes.push("running");
    if (!skill.unlocked) classes.push("locked");
    const disabled = !skill.unlocked || (!skill.feasible && !skill.running);
    return `<button class="${classes.join(" ")}" data-skill="${escapeHtml(skill.id)}" ${disabled ? "disabled" : ""}>
      <span class="skill-hotkey">${slotIndex + 1}</span>
      <span class="skill-symbol" style="color:${polarityColors[skill.polarity] || polarityColors.Neutral}">${skillSymbols[skill.id] || "◇"}</span>
      <span class="skill-copy"><b>${escapeHtml(skill.name)}</b><small>${tierNames[skill.tier] || skill.tier} · ${polarityNames[skill.polarity] || skill.polarity} · ${skillGeometryText(skill)}</small><em class="skill-demand">需求 ${escapeHtml(skillDemandText(skill))}</em><em class="skill-stock">${escapeHtml(skillStockText(skill, counts))}</em></span>
      <span class="skill-state"><b class="skill-status">${status}</b><small class="skill-progress">${progress}</small></span>
    </button>`;
  }).join("");
}
// 资源面板要说清楚"当前角色手里有哪些 Jar"，而不是只给一个总数。
function renderJarInventory(jars) {
  const host = $("#jar-inventory");
  if (!host) return;
  const groups = new Map();
  for (const jar of jars ?? []) {
    const shape = jar.shape || String(jar.type || "").split("/")[0];
    const entry = groups.get(shape) || { count: 0, element: jar.element || "" };
    entry.count++;
    groups.set(shape, entry);
  }
  host.innerHTML = '<span class="jar-inventory-label">当前 Jar</span>' + (groups.size
    ? [...groups].map(([shape, entry]) =>
        `<b class="jar-chip" style="--chip:${elementColor(entry.element)}">${escapeHtml(shape)} ×${entry.count}<i>${escapeHtml(entry.element)}</i></b>`).join("")
    : '<b class="jar-empty">尚无 · 等待 V3 生产入账</b>');
}

function renderMission(mission) {
  if (!mission) return;
  $("#mission-title").textContent = mission.title;
  $("#mission-description").textContent = mission.description;
  $("#mission-wave").textContent = "第 " + mission.wave + " 波 / " + mission.waveCount + " · " + mission.waveKills + " / " + mission.waveKillGoal;
  const phaseLabels = {
    briefing: "接敌准备", spawning: "敌人入场", combat: "清除敌人",
    awaiting_confirmation: "等待战果确认", intermission: "波间整备", complete: "遭遇完成"
  };
  $("#mission-wave-phase").textContent = phaseLabels[game.wave.phase] || "准备中";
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
function renderLiquidStockSummary(stocks) {
  if (!stocks?.length) return '<b>暂无液体</b>';
  return stocks.map(item => '<b>' + escapeHtml(item.type === 'Yin' ? '阴液' : item.type === 'Yang' ? '阳液' : item.type) + ' × ' + Number(item.count || 0) + '</b>').join('');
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
      <div class="flow-node"><small>RESOURCE ZONE</small><b>Jar × ${frame.resourceJarCount}</b>${renderLiquidStockSummary(frame.resourceLiquids)}</div>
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
      <div><small>资源区阴/阳液</small><b>${renderLiquidStockSummary(frame.resourceLiquids)}</b></div>
      <div><small>主功法区 Jar</small><b>${frame.mainJarCount}（占用 ${frame.mainOccupiedJarCount}）</b></div>
      <div><small>主功法区内元</small><b>${frame.mainStoredLiquid}（预留 ${frame.mainReservedLiquid} / 可用 ${frame.mainAvailableLiquid}）</b></div>
      <div><small>主功法队列</small><b>${frame.mainQueueCount}</b></div>
      <div><small>次级功法区库存</small><b>Jar ${frame.secondaryJarCount} · 液 ${frame.secondaryStoredLiquid}</b></div>
    </div>
    ${frame.commitId ? `<div class="flow-commit-detail">
      <header><b>V3 Commit #${frame.commitId}</b><span>${escapeHtml(frame.transition || "")} · World v${frame.worldVersion}</span></header>
      <p>Execution：${frame.executionId ?? "—"} · Facts：${(frame.facts ?? []).map(escapeHtml).join("、") || "无"}</p>
      ${frame.deliveredJars?.length ? `<p><b>交付产物（已从世界库存移出）：</b>${frame.deliveredJars.map(jar => `${escapeHtml(jar.element)}元素·${escapeHtml(jar.shape)}${jar.liquid !== "空" ? "·" + escapeHtml(jar.liquid) : ""}`).join("、")}</p>` : ""}
      ${frame.snapshotCaptureFailed ? '<strong class="flow-snapshot-error">快照捕获失败；该帧不能用于资源状态验证</strong>' : (frame.zones ?? []).map(zone => `<section class="flow-zone-detail">
        <b>${escapeHtml(zone.name)} · v${zone.zoneVersion}</b>
        <span>Jar：${zone.jars.length ? zone.jars.map(jar => `${escapeHtml(jar.element)}元素·${escapeHtml(jar.shape)}${jar.liquid !== "空" ? "·" + escapeHtml(jar.liquid) : ""}${jar.executionId !== null ? " [锁定 E" + jar.executionId + "]" : ""}`).join("、") : "空"}</span>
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

function openWorkbenchInteraction(slotId) {
  if (!state) return;
  game.interactingWorkbenchSlotId = slotId; game.innerWorldOpen = false;
  game.keys.clear();
  renderWorkbenchInteraction(state, slotId); $("#workbench-interaction").hidden = false;
}
function openInnerWorldInteraction() {
  if (!state) return;
  game.innerWorldOpen = true; game.interactingWorkbenchSlotId = null;
  game.keys.clear();
  renderInnerWorldResources(state); $("#workbench-interaction").hidden = false;
}
function closeWorkbenchInteraction() {
  game.interactingWorkbenchSlotId = null; game.innerWorldOpen = false;
  $("#workbench-interaction").hidden = true;
}
function renderInnerWorldResources(current) {
  $("#interaction-title").textContent = "角色内功 · 内部资源区";
  const jarRows = (current.resourceJars ?? []).map(jar =>
    `<div class="resource-transfer-row"><span>${escapeHtml(jar.element)}元素 Jar ${jar.index + 1} · ${escapeHtml(jar.type)} · ID ${escapeHtml(String(jar.jarId ?? "").slice(0, 8))}</span>
      <div><button class="workbench-action" data-resource-transfer="jar" data-jar-id="${escapeHtml(jar.jarId ?? "")}" data-type="${escapeHtml(jar.type)}" data-slot="main">转入主功法槽</button>
      <button class="workbench-action" data-resource-transfer="jar" data-jar-id="${escapeHtml(jar.jarId ?? "")}" data-type="${escapeHtml(jar.type)}" data-slot="secondary">转入次级功法槽</button></div></div>`).join("");
  const liquidStocks = (current.resourceLiquids ?? []).filter(item => item.count > 0);
  const liquidCount = current.resourceLiquidCount ?? 0;
  const liquidRows = liquidStocks.map(item => {
    const label = item.type === "Yin" ? "阴液" : item.type === "Yang" ? "阳液" : item.type;
    return `<div class="resource-transfer-row"><span>${label} × ${item.count}</span>
      <div><button class="workbench-action" data-resource-transfer="liquid" data-type="${escapeHtml(item.type)}" data-slot="main">向主功法槽转入 1 份</button>
      <button class="workbench-action" data-resource-transfer="liquid" data-type="${escapeHtml(item.type)}" data-slot="secondary">向从功法槽转入 1 份</button></div></div>`;
  }).join("");
  $("#interaction-content").innerHTML = `
    <div class="inner-resource-summary">
      <div>内生元素 Jar：<b>${current.resourceJars?.length ?? 0}</b></div>
      <div>阴/阳液总量：<b>${liquidCount}</b></div>
      <div>资源区可用液体：<b>${current.availableResourceLiquid ?? 0}</b></div>
    </div>
    <h3 class="resource-section-title">转移 Jar</h3>
    ${jarRows || '<p class="interaction-empty">资源区当前没有可转移的 Jar。</p>'}
    <h3 class="resource-section-title">转移阴阳液</h3>
    ${liquidRows || '<p class="interaction-empty">资源区当前没有散装液。</p>'}
    <p class="interaction-footnote">阴液与阳液分别计量、按类型转移。资源由角色自身的 V3 World 生产和持有，不存在地图补给站；转移、预留、锁定和消耗均由 V3 World 执行。</p>`;
}
function renderWorkbenchInteraction(current, slotId) {
  const slot = current.workbenchSlots.find(item => item.id === slotId);
  if (!slot) return;
  const wb = slot.workbenchId ? current.workbenches.find(item => item.id === slot.workbenchId) : null;
  const slotLabel = slotId === "main" ? "主功法槽" : "次级功法槽";
  $("#interaction-title").textContent = "功法 · " + slotLabel + (wb ? " · 已装配" : " · 空槽");
  const detached = current.workbenches.filter(item => !item.slotId);
  $("#interaction-content").innerHTML = wb
    ? `<div class="interaction-instance"><div class="interaction-instance-id"><b>${escapeHtml(wb.name)}</b> · 实例 ID <b>${escapeHtml(wb.id.slice(0, 12))}</b></div>
      <p class="micro-copy">${escapeHtml(wb.description)}</p>
      <div class="interaction-stats"><span>主形：${escapeHtml(wb.mainShapes.join(" / "))}</span><span>附加形：${escapeHtml(wb.extraShapes.join(" / ") || "无")}</span>
      <span>Jar：${wb.jarCount} / ${wb.jarCapacity}</span><span>液体：${wb.storedLiquidCount} / ${wb.liquidCapacity}</span>
      <span>预留液体：${wb.reservedLiquidCount}</span><span>运行队列：${wb.queueCount}</span></div>
      <button class="workbench-action danger interaction-action" data-workbench-action="detach" data-slot-id="${slotId}">卸载功法</button></div>`
    : `<div class="interaction-empty"><p>该槽位当前为空。空槽不会接收资源，也不会参与订单处理。</p>
      ${detached.length ? detached.map(item => `<button class="workbench-action interaction-action" data-workbench-action="attach" data-slot-id="${slotId}" data-workbench-id="${item.id}">装配「${escapeHtml(item.name)}」· ${escapeHtml(item.mainShapes.join("/"))} · ${escapeHtml(item.id.slice(0,8))}</button>`).join("") : "<small>当前没有可装配的卸载实例。</small>"}</div>`;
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
          <div class="workbench-identity"><b>${escapeHtml(workbench.name)}</b><span>实例 ${escapeHtml(workbench.id.slice(0, 12))}</span></div>
           <p class="micro-copy">${escapeHtml(workbench.description)}</p>
          <div class="workbench-stats">
            <span>Jar ${workbench.jarCount}/${workbench.jarCapacity}</span>
            <span>液体 ${workbench.storedLiquidCount}/${workbench.liquidCapacity}</span>
            <span>预留 ${workbench.reservedLiquidCount}</span>
            <span>队列 ${workbench.queueCount}</span>
          </div>
          <div class="workbench-capabilities">主形状：${escapeHtml(workbench.mainShapes.join(" / "))} · 附加：${escapeHtml(workbench.extraShapes.join(" / ") || "无")}</div>
        </div>`
      : `<div class="workbench-empty">
          <span>该功法槽当前为空。空槽不参与技能订单路线。</span>
          ${detached.length ? '<small>在角色内功界面装配已学功法</small>' : '<small>尚无可装配的已学功法</small>'}
        </div>`;
    return `<article class="workbench-slot">
      <div class="workbench-slot-heading"><b>${slot.id === "main" ? "主功法槽" : "次级功法槽"}</b><span class="${workbench ? "occupied" : "empty"}">${workbench ? "已装配" : "空槽"}</span></div>
      <div class="workbench-generation">装配代次 ${slot.generation}</div>
      ${workbenchInfo}
      <button class="workbench-action" data-open-workbench="${slot.id}">管理功法</button>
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
    ? { jarId: button.dataset.jarId, expectedType: button.dataset.type, slotId }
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
$("#open-inner-world").addEventListener("click", openInnerWorldInteraction);
$("#workbench-list").addEventListener("click", event => {
  const button = event.target.closest("[data-open-workbench]");
  if (button) openWorkbenchInteraction(button.dataset.openWorkbench);
});
$("#flow-panel").addEventListener("click", event => {
  const row = event.target.closest("[data-flow-id]");
  if (row) { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; selectedFlowFrameId = Number(row.dataset.flowId); renderFlowTimeline(); return; }
  const action = event.target.closest("[data-flow-action]")?.dataset.flowAction;
  if (action === "prev") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; moveFlowPlayback(-1); }
  if (action === "next") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; moveFlowPlayback(1); }
  if (action === "live") { stopFlowPlayback(); $("#flow-play").textContent = "自动播放"; selectedFlowFrameId = state?.flowFrames?.at(-1)?.id ?? null; renderFlowTimeline(); }
  if (action === "play") toggleFlowPlayback();
});

document.querySelector("#skill-list").addEventListener("click", event => {
  const card = event.target.closest("[data-skill]");
  if (card && !card.disabled) startSkill(card.dataset.skill);
});
document.querySelector("#skill-list").addEventListener("mouseover", event => {
  const card = event.target.closest("[data-skill]");
  if (card) game.selectedSkill = card.dataset.skill;
});
document.querySelector("#skill-list").addEventListener("focusin", event => {
  const card = event.target.closest("[data-skill]");
  if (card) game.selectedSkill = card.dataset.skill;
});
const characterDescriptions = {
  "ranger-01": ["火元素圆形 Jar 生产；液体槽激活阳液。", "阳液"],
  "storm-02": ["电元素方形 Jar 生产；液体槽激活阴液。", "阴液"],
  "frost-03": ["冰元素长形 Jar 生产；液体槽激活阴液。", "阴液"]
};
$("#loadout-character").addEventListener("change", () => {
  const characterId = $("#loadout-character").value;
  const [description, liquid] = characterDescriptions[characterId] || [];
  $("#loadout-character-info").textContent = description;
  $("#loadout-liquid-preview").textContent = liquid + " · 单一液种";
  const yin = characterId !== "ranger-01";
  $("#loadout-main").value = characterId === "frost-03" ? "yin-wide-main" : yin ? "yin-main" : "starter-main";
  $("#loadout-secondary").value = yin ? "yin-secondary" : "starter-secondary";
});
function renderLoadoutSkillSlots(snapshot) {
  const host = $("#loadout-skill-slots");
  if (!host || !snapshot) return;
  const slotCount = Math.max(1, snapshot.mission?.unlockedSkillSlots ?? 1);
  const signature = slotCount + "|" + snapshot.skills.map(skill => skill.id + (skill.unlocked ? "+" : "-")).join(",");
  if (host.dataset.signature !== signature) {
    host.dataset.signature = signature;
    const choices = snapshot.skills.map(skill =>
      `<option value="${escapeHtml(skill.id)}" ${skill.unlocked ? "" : "disabled"}>${escapeHtml(skill.name)} · ${skill.unlocked ? "已拥有" : "尚未拥有"}</option>`).join("");
    host.innerHTML = Array.from({ length: slotCount }, (_, index) =>
      `<div class="loadout-skill-slot"><kbd>${index + 1}</kbd><select data-slot-index="${index}"><option value="">空槽 · 卸下技能</option>${choices}</select></div>`).join("");
    host.querySelectorAll("select").forEach(select => select.addEventListener("change", () => {
      syncLoadoutSkillChoices();
      updateLoadoutValidation();
    }));
  }
  const assignments = snapshot.skillSlotAssignments ?? [];
  [...host.querySelectorAll("select")].forEach((select, index) => {
    if (document.activeElement !== select) select.value = assignments[index] ?? "";
  });
  syncLoadoutSkillChoices();
  updateLoadoutValidation();
}
// 同一技能不能装配到两个槽位（docs/14 §5.2）：已占用的选项在其它槽位禁用。
function syncLoadoutSkillChoices() {
  const host = $("#loadout-skill-slots");
  if (!host) return;
  const selects = [...host.querySelectorAll("select")];
  const taken = new Map();
  for (const select of selects) if (select.value) taken.set(select.value, select);
  for (const select of selects) {
    for (const option of select.options) {
      if (!option.value) continue;
      option.disabled = taken.has(option.value) && taken.get(option.value) !== select;
    }
  }
}
function currentLoadoutSkills() {
  const host = $("#loadout-skill-slots");
  if (!host) return ["pulse"];
  return [...host.querySelectorAll("select")].map(select => select.value);
}
function updateLoadoutValidation() {
  const slots = currentLoadoutSkills();
  const valid = slots.includes("pulse");
  const slotCount = slots.length;
  const hasBeam = !!state?.skills.find(skill => skill.id === "beam")?.unlocked;
  $("#launch-mission").disabled = !valid;
  $("#loadout-validation").textContent = !valid
    ? "当前任务要求至少装配 Pulse；可将它放在任意快捷栏位置。"
    : hasBeam
      ? "已获得 Beam 技能石与全部技能槽，可自由装卸和调整顺序。"
      : `当前拥有 ${slotCount} 个技能槽：Pulse 为任务必需，其余位置可装配已拥有订单；完成任务可再解锁一个槽位与 Beam。`;
}
$("#launch-mission").addEventListener("click", async () => {
  const button = $("#launch-mission"); button.disabled = true;
  const skillSlots = currentLoadoutSkills();
  try {
    const response = await fetch("/api/launch", {
      method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        characterId: $("#loadout-character").value,
        mainWorkbenchPresetId: $("#loadout-main").value,
        secondaryWorkbenchPresetId: $("#loadout-secondary").value,
        skillSlotAssignments: skillSlots
      })
    });
    const payload = await response.json();
    if (!response.ok) throw new Error(payload.error || "战前构筑校验失败");
    game.enemies = []; game.bullets = []; game.enemyShots = []; game.effects = []; game.particles = []; game.jarMarbles = [];
    game.pendingKills = 0; game.elapsed = 0; game.player.hp = 100; game.player.invulnerability = 0;
    game.lives = 3; game.gameOver = false; game.player.x = 1400; game.player.y = 950;
    game.wave = { number: 1, phase: "briefing", phaseTimer: 2.5, spawnTimer: 0, spawnQueue: [], initialized: false };
    renderState(payload); showToast("战前构筑已冻结 · V3 World 已初始化");
  } catch (error) { showToast(error.message); }
  finally { button.disabled = false; }
});
$("#reset-world").addEventListener("click", async () => {
  try {
    const response = await fetch("/api/reset", { method: "POST" });
    renderState(await response.json());
    game.enemies = []; game.bullets = []; game.enemyShots = []; game.effects = []; game.particles = []; game.jarMarbles = []; game.jarMarbleIndex = new Map(); game.pendingKills = 0;
    game.elapsed = 0; game.player.hp = 100; game.player.invulnerability = 0;
    game.lives = 3; game.gameOver = false; game.spawnTimer = 1; game.player.x = 1400; game.player.y = 950;
    game.wave = { number: 1, phase: "briefing", phaseTimer: 2.5, spawnTimer: 0, spawnQueue: [], initialized: false };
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

