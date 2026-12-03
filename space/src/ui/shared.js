// ui 子模块共享的 DOM 引用与外部回调（避免子模块互相 import 成环）
export const el = {};
export const handlers = { restart: null, rebuild: null, editLoadout: null };
