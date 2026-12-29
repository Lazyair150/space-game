// Pure presentation helpers shared by preparation and battle projections.
// All gameplay values are supplied by Host/Authority; this module never calculates damage.
const DAMAGE_FIXED_SCALE = 10000;
const CHANNEL_NAMES = { Strike:"打击", Slash:"斩击", Wood:"木", Fire:"火", Earth:"土", Metal:"金", Water:"水" };
function fixedAmount(value) {
  const amount = Number(value ?? 0) / DAMAGE_FIXED_SCALE;
  return Number.isFinite(amount) ? amount.toFixed(2).replace(/\.?0+$/, "") : "—";
}
function multiplierPercent(value) {
  const amount = Number(value ?? 10000) / 100;
  return Number.isFinite(amount) ? amount.toFixed(2).replace(/\.?0+$/, "") + "%" : "—";
}
export function formatDamageOutcomes(outcomes) {
  if (!Array.isArray(outcomes) || outcomes.length === 0) return "";
  return outcomes.map(outcome => {
    const channel = outcome.channel ? (CHANNEL_NAMES[outcome.channel] ?? outcome.channel) : "直连 HP";
    const facts = [
      `原始 ${fixedAmount(outcome.rawDamageFixed)}` ,
      `抵甲需求 ${fixedAmount(outcome.armorConsumptionFixed)}` ,
      `实际耗甲 ${fixedAmount(outcome.armorSpentFixed)}` ,
      `HP 溢出 ${fixedAmount(outcome.overflowFixed)}` ,
    ];
    if (outcome.bypassedArmor) facts.push("绕过护甲");
    if (outcome.brokeArmor) facts.push("击穿护甲");
    return `${channel}：${facts.join(" · ")}`;
  }).join("；");
}
const AFFECTED_LABELS = { Enemy: "敌方", Ally: "己方", Both: "敌友双方" };

export function patternAffectedLabel(value) {
  return AFFECTED_LABELS[value] ?? null;
}

export function describePatternSemantics(item) {
  if (!item) return "";
  const width = Math.max(1, Number(item.patternWidth ?? 1));
  const affected = patternAffectedLabel(item.affected) ?? AFFECTED_LABELS.Enemy;
  const parts = [`形式宽度 ${width}`, `作用 ${affected}`];
  if (item.centerAnchored === true) parts.push("中心格锚定");
  if (item.requiresOccupant === false) parts.push("可施放空格");
  parts.push(item.blocker === "FirstUnit" ? "首个占位单位阻拦射线（友军/冻结亦阻挡，尸体不挡；首个不受影响则停止）"
    : item.canSelectTargetsBehindUnits === false ? "前排遮挡后排" : "允许越过前排");
  return parts.join(" · ");
}

// Compact single-source presentation for battle option labels and preparation tier lists.
// Both callers consume Host/Authority projections; neither recomputes gameplay semantics.
export function describePatternSummary(item) {
  if (!item) return "";
  const parts = [];
  if (item.centerAnchored === true) parts.push("中心格锚定");
  if (Math.max(1, Number(item.patternWidth ?? 1)) > 1) parts.push(`形式宽度 ${item.patternWidth}`);
  if (item.affected === "Both") parts.push("友伤");
  if (item.requiresOccupant === false) parts.push("可施放空格");
  parts.push(item.blocker === "FirstUnit" || item.canSelectTargetsBehindUnits === false
    ? "首个占位单位阻拦" : "允许越过前排");
  return parts.join(" · ");
}

export function describeWeaponSemantics(weapon) {
  if (!weapon) return "";
  const magic = weapon.attackKind === "Magic";
  const kind = magic ? "法术攻击" : "物理攻击";
  const grade = weapon.attributeGrade ? `等级 ${weapon.attributeGrade}` : "未指定等级";
  const coefficient = magic ? weapon.magicCoefficientBasisPoints : weapon.physicalCoefficientBasisPoints;
  const count = Math.max(1, Number(weapon.hitCount ?? 1));
  const values = Array.isArray(weapon.segmentMultipliersBasisPoints) && weapon.segmentMultipliersBasisPoints.length
    ? weapon.segmentMultipliersBasisPoints : Array(count).fill(10000);
  const segments = values.map((v,i) => `第${i+1}段 ${multiplierPercent(v)}`).join(" / ");
  return `${kind} · ${grade} · 属性系数 ${Number(coefficient ?? 0)}bp · ${count} 段（${segments}） · ${describePatternSemantics(weapon)}`;
}
export function describeSkillTier(tier) {
  if (!tier) return "";
  const heal = tier.effect === "Heal";
  const source = heal
    ? "固定治疗，不缩放攻击属性"
    : tier.attackKind
      ? `${tier.attackKind === "Magic" ? "法术属性" : "物理属性"} · 等级 ${tier.attributeGrade ?? "—"} · 系数 ${Number(tier.attributeCoefficientBasisPoints ?? 0)}bp`
      : "固定伤害";
  if (heal) return `${source} · ${describePatternSemantics(tier)}`;
  const count = Math.max(1, Number(tier.hitCount ?? 1));
  const values = Array.isArray(tier.segmentMultipliersBasisPoints) && tier.segmentMultipliersBasisPoints.length
    ? tier.segmentMultipliersBasisPoints : Array(count).fill(10000);
  const segments = values.map((v,i) => `第${i+1}段 ${multiplierPercent(v)}`).join(" / ");
  return `${source} · ${count} 段（${segments}） · ${describePatternSemantics(tier)}`;
}
