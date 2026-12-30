export const API = Object.freeze({
  meta: "/api/meta",
  state: "/api/state",
  newGame: "/api/new",
  intent: "/api/intent",
  draft: "/api/draft",
  preparation: "/api/preparation",
  concepts: "/api/concepts",
  createCharacter: "/api/collection/create",
  updateCharacterProfile: "/api/collection/profile",
  transferCharacter: "/api/collection/transfer",
  createWeaponInstance: "/api/collection/weapon/create",
  deleteWeaponInstance: "/api/collection/weapon/delete",
  updateWeaponProfile: "/api/collection/weapon/profile",
  createArmorInstance: "/api/collection/armor/create",
  deleteArmorInstance: "/api/collection/armor/delete",
  updateArmorProfile: "/api/collection/armor/profile",
  createSkillInstance: "/api/collection/skill/create",
  deleteSkillInstance: "/api/collection/skill/delete",
  replay: "/api/replay",
  handoff: "/api/handoff",
  exportTranscript: "/api/session/export",
  importTranscript: "/api/session/import",
});

const WRITE_REJECT_LABELS = Object.freeze({
  StaleRevision: "编成状态已变化，请按最新显示重试",
});

export function writeRejectText(reject) {
  if (!reject) return "未知原因";
  const label = WRITE_REJECT_LABELS[reject];
  return label ? `${label}（${reject}）` : String(reject);
}

export async function requestJson(url, body) {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body ?? {}),
    cache: "no-store",
  });
  if (!response.ok) {
    let detail = "HTTP " + response.status;
    try {
      const error = await response.json();
      if (error?.error) detail += " · " + error.error;
    } catch {
      // 保留仅包含状态信息的错误提示。
    }
    throw new Error(detail);
  }
  return response.json();
}

export async function fetchReadOnlyReplay() {
  const response = await fetch(API.replay, { cache: "no-store" });
  if (response.ok) return response.json();
  let detail = "HTTP " + response.status;
  try {
    const error = await response.json();
    if (error?.error) detail += " · " + error.error;
  } catch {
    // 保留仅包含状态信息的错误提示。
  }
  throw new Error(detail);
}
