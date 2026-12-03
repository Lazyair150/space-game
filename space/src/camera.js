/* ==========================================================================
   摄像机：平移 / 滚轮缩放 / 适合窗口
   ========================================================================== */

import { TILE, WORLD_W, WORLD_H } from './config.js';
import { camera, state, view } from './state.js';
import { clamp } from './util.js';

const MIN_ZOOM = 0.6;
const MAX_ZOOM = 1.8;

function clampCamera() {
  const vw = view.w / camera.zoom;
  const vh = view.h / camera.zoom;
  camera.x = vw >= WORLD_W ? (WORLD_W - vw) / 2 : clamp(camera.x, 0, WORLD_W - vw);
  camera.y = vh >= WORLD_H ? (WORLD_H - vh) / 2 : clamp(camera.y, 0, WORLD_H - vh);
}

export function centerCameraOn(r, c) {
  camera.x = (c + 0.5) * TILE - view.w / (2 * camera.zoom);
  camera.y = (r + 0.5) * TILE - view.h / (2 * camera.zoom);
  clampCamera();
}

export function fitCamera(showAll = false) {
  const pad = showAll ? 24 : Math.min(WORLD_W, WORLD_H) * 0.06;
  const zx = (view.w - pad * 2) / WORLD_W;
  const zy = (view.h - pad * 2) / WORLD_H;
  camera.zoom = clamp(Math.min(zx, zy), MIN_ZOOM, MAX_ZOOM);
  if (showAll || !state.player) {
    camera.x = 0;
    camera.y = 0;
  } else {
    centerCameraOn(state.player.r, state.player.c);
  }
  clampCamera();
}

export function screenToWorld(sx, sy) {
  return { x: camera.x + sx / camera.zoom, y: camera.y + sy / camera.zoom };
}

export function worldToScreen(wx, wy) {
  return { x: (wx - camera.x) * camera.zoom, y: (wy - camera.y) * camera.zoom };
}

export function worldToTile(wx, wy) {
  return { r: Math.floor(wy / TILE), c: Math.floor(wx / TILE) };
}

export function setZoom(newZoom, anchorScreen) {
  const before = screenToWorld(anchorScreen.x, anchorScreen.y);
  camera.zoom = clamp(newZoom, MIN_ZOOM, MAX_ZOOM);
  const after = screenToWorld(anchorScreen.x, anchorScreen.y);
  camera.x += before.x - after.x;
  camera.y += before.y - after.y;
  clampCamera();
}

export function panByScreen(dx, dy) {
  camera.x -= dx / camera.zoom;
  camera.y -= dy / camera.zoom;
  clampCamera();
}
