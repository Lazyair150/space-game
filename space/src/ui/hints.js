// 提示栏：默认提示、临时提示、瞄准预估、敌机悬停
import { state } from '../state.js';
import { el } from './shared.js';
import { previewTargets, estimateDamage } from '../combat.js';
import { costLabel } from '../skills.js';

let hintTimer = 0;
let flashingHint = false;

export function clearHintFlash() {
  flashingHint = false;
  clearTimeout(hintTimer);
}

export function resetHint() {
  flashingHint = false;
  clearTimeout(hintTimer);
  if (el.hint) el.hint.classList.remove('warn');
}

/* ---------------- 提示 ---------------- */

export function setDefaultHint() {
  const p = state.player;
  if (!p || state.phase === 'GAME_OVER') return;
  if (state.phase === 'ENEMY_TURN') {
    setHint('敌机正在行动…');
  } else if (state.phase === 'SKILL_PHASE' && state.selectedSkill) {
    updateAimHint();
  } else if (state.hasActed) {
    setHint('本回合已行动，空格结束回合。');
  } else {
    setHint('点击地砖移动 · 选技能后点击目标施放 · F 切换形态 · G 戒备 · R 激光刀 · 空格结束回合');
  }
}

export function flashHint(text, warn = false) {
  el.hint.textContent = text;
  el.hint.classList.toggle('warn', warn);
  flashingHint = true;
  clearTimeout(hintTimer);
  hintTimer = setTimeout(() => {
    flashingHint = false;
    el.hint.classList.remove('warn');
    setDefaultHint();
  }, 2600);
}

function setHint(text) {
  el.hint.textContent = text;
  el.hint.classList.remove('warn');
}

/** 瞄准中：把「高亮地砖」翻译成玩家能直接决策的信息 */
export function updateAimHint() {
  const skill = state.selectedSkill;
  const p = state.player;
  if (!skill || !p || state.phase !== 'SKILL_PHASE') return;
  if (!state.aim) {
    setHint(`${skill.name}：把鼠标移到要打的方向 · Esc 取消`);
    return;
  }
  if (state.applicationSkillPreview) {
    const effects = state.applicationSkillPreview.targetEffects ?? [];
    const damage = effects.reduce((total, effect) => total + (effect.damage ?? 0), 0);
    const detail = effects.length
      ? `可命中 ${effects.length} 个可见目标 · 预计造成 ${damage} 点伤害`
      : `空放（消耗 ${costLabel(skill)}）`;
    setHint(`${skill.name}：${detail} · 左键施放 · Esc 取消`);
    return;
  }
  const targets = previewTargets(p, skill, state.coveredTiles);
  if (!targets.length) {
    setHint(`${skill.name}：空放（消耗 ${costLabel(skill)}）· 左键施放 · Esc 取消`);
    return;
  }
  const kills = targets.filter((t) => t.kill).length;
  const parts = targets.map(({ enemy, damage, kill }) => `${enemy.name} −${damage}${kill ? '（击毁）' : ''}`);
  const summary = `可命中 ${targets.length} 个${kills ? ` · 击杀 ${kills}` : ''}`;
  setHint(`${skill.name}：${summary} · ${parts.join('，')} · 左键施放 · Esc 取消`);
}

/** 移动阶段悬停敌机：它下回合要做什么、会打你多少 */
export function updateHoverHint() {
  if (flashingHint && el.hint.classList.contains('warn')) return;
  const p = state.player;
  if (!p || state.phase !== 'MOVE_PHASE') return;
  const hover = state.hoverTile;
  const enemy = hover && state.enemies.find((e) => e.alive !== false && e.r === hover.r && e.c === hover.c);
  if (!enemy) { if (!flashingHint) setDefaultHint(); return; }
  const visible = state.visible[enemy.r] && state.visible[enemy.r][enemy.c];
  if (!visible) { setDefaultHint(); return; }
  const it = enemy.intent;
  if (!it || !it.skill) {
    setHint(`${enemy.name}：本回合没有攻击意图。`);
    return;
  }
  const dmg = Number.isFinite(it.damage) ? it.damage : estimateDamage(enemy, it.skill, p);
  const damageText = Number.isFinite(dmg) ? `预计 ${dmg} 伤害` : '已锁定攻击范围';
  setHint(`${enemy.name} · 下回合「${it.skill.name}」${damageText} · 红色地砖 = 锁定范围`);
}

export function setHintText(text) { setHint(text); }
