/* ==========================================================================
   启动与主循环：开局 / 敌方回合调度 / 结果弹窗
   ========================================================================== */

import { state, camera } from './state.js';
import { initRenderer, render } from './render.js';
import {
  initUI, refreshUI, resetUIState, selectSkillById
} from './ui.js';
import { openLoadout, getSavedLoadout, openCodex } from './ui/panels.js';
import { setDefaultHint } from './ui/hints.js';
import { resetGame, finishEnemyPhase, beginUnitTurn, playerTileNote } from './battle.js';
import { endPlayerTurn, pushLog } from './combat.js';
import { executeSkill } from './actions.js';
import { planEnemyMove, pickEnemyAttack } from './ai.js';
import { computeIntents, clearIntents } from './intent.js';
import { centerCameraOn, fitCamera } from './camera.js';
import { updatePlayerVisibility, syncEnemyGhosts } from './vision.js';
import { DEFAULT_LOADOUT } from './skills.js';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

let aiRunning = false;
let resultShown = false;

function boot() {
  const saved = getSavedLoadout();
  state.playerSkillIds = (saved || DEFAULT_LOADOUT).slice();

  initRenderer(document.getElementById('game'));
  initUI({
    restart: (opts) => restartGame(opts),
    rebuild: () => restartGame({ fit: true }),
    editLoadout: () => openLoadout()
  });

  restartGame({ fit: true });

  if (!saved) openLoadout();

  requestAnimationFrame(frame);
}

function restartGame(opts = {}) {
  resetUIState();
  hideResult();
  aiRunning = false;
  state.skipPlayerTurn = false;

  resetGame((Date.now() % 100000) | 0);
  computeIntents();

  if (opts.fit === false) centerCameraOn(state.player.r, state.player.c);
  else fitCamera();

  refreshUI();
  setDefaultHint();
}

async function runEnemyTurn() {
  if (aiRunning || state.phase !== 'ENEMY_TURN') return;
  aiRunning = true;

  for (const enemy of state.enemies) {
    if (state.phase === 'GAME_OVER') break;
    if (enemy.alive === false) continue;

    beginUnitTurn(enemy);
    if (enemy.stunned) {
      enemy.stunned = false;
      enemy.stab = 1;
      pushLog(`${enemy.name} 维稳崩溃：停机一回合，跳过行动。`, 'warn');
      state.uiDirty = true;
      await sleep(320);
      continue;
    }
    if (enemy.intent) {
      // 提交式攻击：锁定红格之后不追人；玩家走开就真的打空
      const locked = enemy.intent;
      enemy.intent = null;
      const res = executeSkill(enemy, locked.skill, locked.aim);
      if (res.ok) await sleep(430);
      continue;
    }

    const plan = planEnemyMove(enemy);

    for (const step of plan.path) {
      if (state.phase === 'GAME_OVER') break;
      state.uiDirty = true;
      await sleep(150);
      enemy.r = step.r;
      enemy.c = step.c;
      updatePlayerVisibility();
      syncEnemyGhosts();
    }

    if (state.phase === 'GAME_OVER') break;

    // 不立即开火：所有火力都必须在敌方回合结束时锁定成红格，
    // 玩家下一回合有一整步的反应时间——这是 Into the Breach 式承诺。
    if (plan.intent === 'scan') await sleep(150);
  }

  if (state.phase !== 'GAME_OVER') {
    finishEnemyPhase();
    computeIntents();
    if (state.skipPlayerTurn) {
      await sleep(1000);
      if (state.phase === 'MOVE_PHASE') {
        clearIntents();
        endPlayerTurn();
      }
    }
  }

  aiRunning = false;
  refreshUI();
  setDefaultHint();
  maybeShowResult();
}

function frame(time) {
  const dt = Math.min(50, frame.last ? time - frame.last : 16);
  frame.last = time;

  render(time, dt);

  if (state.uiDirty) refreshUI();

  if (state.phase === 'ENEMY_TURN' && !aiRunning && !resultShown) {
    runEnemyTurn();
  }

  if (state.phase === 'GAME_OVER' && !resultShown) maybeShowResult();

  requestAnimationFrame(frame);
}

function maybeShowResult() {
  if (state.phase !== 'GAME_OVER' || resultShown) return;
  resultShown = true;
  const modal = document.getElementById('victory-modal');
  const title = document.getElementById('victory-title');
  const desc = document.getElementById('victory-desc');
  const win = state.result === 'win';
  title.textContent = win ? 'B-7 已清空' : '曙光号失联';
  desc.textContent = win
    ? '工程组进入货舱，反应堆重启。曙光号恢复航线——下一次，换一套战技再进来。'
    : '船体破损超过临界值。检查一下：是不是把电荷全花在了够不到的地方？';
  const stats = document.getElementById('victory-stats');
  if (stats) {
    const s = state.stats;
    const acc = s.shots ? Math.round((s.hits / s.shots) * 100) : 0;
    const lines = [
      `本局 ${state.turn} 回合 · 出手 ${s.shots} 次 · 命中 ${s.hits} 次（${acc}%）· 击杀 ${s.kills}`,
      `造成 ${s.damageDealt} · 承受 ${s.damageTaken} · 戒备 ${s.guards} 次 · 过热 ${s.overheat} 次`
    ];
    if (s.emptyShots) lines.push(`其中 ${s.emptyShots} 次空放——下一次先确认覆盖格再按左键。`);
    stats.textContent = lines.join('\n');
  }
  modal.classList.remove('hidden');
}

function hideResult() {
  resultShown = false;
  const modal = document.getElementById('victory-modal');
  if (modal) modal.classList.add('hidden');
}

// Writable debug surface is opt-in; normal players do not receive the live mutable state object.
if (new URLSearchParams(window.location.search).has('debug')) {
  window.__pt = {
    state,
    camera,
    restartGame,
    openLoadout,
    openCodex,
    refreshUI,
    selectSkillById,
    runEnemyTurn,
    fitCamera,
    centerCameraOn,
    playerTileNote,
    updateVisibility: updatePlayerVisibility,
    computeIntents
  };
}

boot();
