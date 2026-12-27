// Shared presentation formatters. These functions do not own feature state.
export function sideName(side) {
  return side === "Player0" ? "玩家一" : side === "Player1" ? "玩家二" : String(side ?? "");
}

export const ORDER_STAGE_LABELS = {
  Created: "已创建",
  Locked: "已锁罐",
  Ready: "就绪",
  WaitingBench: "等待工作台",
  Operating: "作业中",
  Gate: "门控",
  Delivered: "已交付",
  Aborted: "已中止",
  Failed: "失败",
  Faulted: "提交故障",
};

export function orderStageLabel(value) {
  if (value == null || value === "") return "-";
  return ORDER_STAGE_LABELS[value] ?? String(value);
}

export function liquidLabel(value) {
  return value === 1 ? "阴液" : value === 2 ? "阳液" : "无液";
}

export function producerOutputLabel(value) {
  return value === 2 || value === "EmptyJar" ? "空罐" : value === 1 || value === "Jar" ? "预装罐" : "散装液";
}

export function capacityLabel(value) {
  return value === 2147483647 ? "∞（未设限）" : String(value);
}

export function htmlEscape(value) {
  return String(value ?? "").replace(/[&<>"']/g, (ch) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
  }[ch]));
}


