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

export function channelLabel(channel) {
  return CHANNEL_NAMES[channel] ?? (channel ? String(channel) : "直连 HP");
}

export function describeDamagePanelComponents(components) {
  if (!Array.isArray(components) || components.length === 0) return "—";
  return components.map((part) => `${channelLabel(part.channel)} ${part.amount}`).join(" + ");
}

function segmentMultipliers(item) {
  const count = Math.max(1, Number(item?.hitCount ?? 1));
  const values = Array.isArray(item?.segmentMultipliersBasisPoints) && item.segmentMultipliersBasisPoints.length
    ? item.segmentMultipliersBasisPoints : Array(count).fill(10000);
  return values.map((value, index) => `第${index + 1}段 ${multiplierPercent(value)}`);
}

/**
 * 把服务端投影的攻击属性、武器/技能面板与分段倍率组织为玩家可读的攻击构成。
 * 此函数只解释数据，不计算伤害数值；结算仍以服务端 DamageDealt 事件为准。
 */
export function attackContributionRows(actor, weapon, skill) {
  if (!actor && !weapon && !skill) return [];
  const magic = (skill?.attackKind ?? weapon?.attackKind) === "Magic";
  const attribute = magic ? "魔法攻击" : "物理攻击";
  const attackValue = magic ? actor?.magicAttack : actor?.physicalAttack;
  const coefficient = skill
    ? skill.attributeCoefficientBasisPoints ?? 0
    : magic ? weapon?.magicCoefficientBasisPoints ?? 0 : weapon?.physicalCoefficientBasisPoints ?? 0;
  const grade = skill?.attributeGrade ?? weapon?.attributeGrade;
  const sourceText = skill?.effect === "Heal"
    ? "固定治疗（不缩放攻击属性）"
    : `${attribute}${attackValue == null ? "" : ` ${attackValue}`}${grade ? ` · 等级 ${grade}` : ""} · 系数 ${Number(coefficient ?? 0)}bp`;
  const panel = skill
    ? (skill.effects?.length ? skill.effects : [])
    : (weapon?.damagePanel ?? []);
  const mode = skill?.targetMode ?? weapon?.targetMode ?? "Single";
  const modeText = mode === "Group" ? "群体（每段重算覆盖目标）"
    : mode === "Random" ? "随机（每段重选候选并逐槽抽取）" : "单体（指定目标）";
  const blocker = skill?.blocker === "FirstUnit" || weapon?.blocker === "FirstUnit"
    ? "首个占位单位截断射线（友军/冻结亦阻挡，尸体不挡）"
    : "允许越过前排";
  const range = skill?.range ?? weapon?.range;
  const pattern = skill ?? weapon;
  return [
    { label: "攻击属性来源", text: sourceText },
    { label: "武器 / 技能面板", text: describeDamagePanelComponents(panel) },
    { label: "分段倍率", text: segmentMultipliers(skill ?? weapon).join(" / ") },
    { label: "目标模式", text: modeText },
    { label: "射程与阻挡", text: `${range == null ? "—" : `射程 ${range}`} · ${blocker}` },
    { label: "覆盖形式", text: pattern ? describePatternSemantics(pattern) : "—" },
  ];
}

/** 把服务端给出的合法目标 / 阻挡单位 / 射线格序解释为一段可读说明。 */
export function describeTargetingExplanation(explanation, unitName = (id) => `单位 #${id}`) {
  if (!explanation) return "";
  const parts = [`来源 ${explanation.source ?? "当前武器"}`];
  if (Array.isArray(explanation.patternCells) && explanation.patternCells.length) {
    parts.push(`覆盖格 ${explanation.patternCells.join("、")}`);
  }
  if (explanation.direction !== 0 && Array.isArray(explanation.rayCells) && explanation.rayCells.length) {
    parts.push(`射线 ${explanation.direction > 0 ? "→" : "←"} ${explanation.rayCells.join("→")}`);
  }
  if (explanation.blockerUnitId != null) {
    parts.push(`阻挡单位 ${unitName(explanation.blockerUnitId)}（首个占位单位截断射线）`);
  }
  if (Array.isArray(explanation.blockedUnitIds) && explanation.blockedUnitIds.length) {
    parts.push(`受阻目标 ${explanation.blockedUnitIds.map(unitName).join("、")}`);
  }
  if (Array.isArray(explanation.legalUnitIds) && explanation.legalUnitIds.length) {
    parts.push(`可命中 ${explanation.legalUnitIds.map(unitName).join("、")}`);
  }
  return parts.join(" · ");
}

/**
 * 把同一起因事件下的逐段伤害/治疗事件串成多段攻击过程时间线。
 * 死亡事件按 CauseSequence 关联时也会插入，用于解释后续段目标重分配。
 */
export function buildHitTimeline(events, unitName = (id) => `单位 #${id}`) {
  const list = Array.isArray(events) ? events : [];
  const roots = new Map();
  for (const event of list) {
    const isHit = event.kind === "DamageDealt" || event.kind === "Healed";
    const isDeath = event.kind === "UnitDied";
    if (!isHit && !isDeath) continue;
    const key = event.causeSequence ?? event.revision ?? event.sequence;
    if (!roots.has(key)) roots.set(key, []);
    roots.get(key).push(event);
  }
  const result = [];
  for (const [key, group] of roots) {
    const hits = group.filter((event) => event.kind === "DamageDealt" || event.kind === "Healed");
    if (hits.length < 2 && !hits.some((event) => event.kind === "DamageDealt" && Array.isArray(event.damageOutcomes) && event.damageOutcomes.length > 1)) {
      continue;
    }
    const segments = group.map((event) => {
      const target = event.targetUnitId != null ? unitName(event.targetUnitId) : "—";
      const hp = event.beforeHp != null && event.afterHp != null
        ? `HP ${event.beforeHp}→${event.afterHp}` : "";
      const outcomes = formatDamageOutcomes(event.damageOutcomes);
      const text = event.kind === "UnitDied"
        ? `${target} 倒下，后续段重新解析存活目标`
        : `${event.kind === "Healed" ? "治疗" : "命中"} ${target}${hp ? ` · ${hp}` : ""}${outcomes ? ` · ${outcomes}` : ""}`;
      return { sequence: event.sequence, kind: event.kind, targetUnitId: event.targetUnitId, text };
    });
    result.push({ key, sequence: group[0].sequence, segments });
  }
  return result;
}

/** 展开一次伤害事件的「攻击方输入 → 伤害包 → 目标防御 → 最终结果」链路。 */
export function describeDamageBreakdown(event, weaponName = (id) => id) {
  if (!event) return "";
  const rows = [];
  const attacker = event.unitId != null ? `单位 #${event.unitId}` : "—";
  const weapon = event.weaponId ? weaponName(event.weaponId) : null;
  rows.push(`攻击方：${attacker}${weapon ? ` · 武器 ${weapon}` : ""} · 起因事件 #${event.causeSequence ?? "—"}`);
  const outcomes = Array.isArray(event.damageOutcomes) ? event.damageOutcomes : [];
  if (outcomes.length) {
    rows.push(`伤害包（按通道，目标无关）：${outcomes.map((o) => `${channelLabel(o.channel)} 原始 ${fixedAmount(o.rawDamageFixed)}`).join(" · ")}`);
    rows.push(`目标防御结算（当前护甲层与抗性）：${outcomes.map((o) => {
      const detail = [`抵甲需求 ${fixedAmount(o.armorConsumptionFixed)}`, `实际耗甲 ${fixedAmount(o.armorSpentFixed)}`];
      if (o.brokeArmor) detail.push("击穿护甲");
      if (o.bypassedArmor) detail.push("绕过护甲");
      return `${channelLabel(o.channel)} ${detail.join("/")}`;
    }).join(" · ")}`);
    rows.push(`最终结果：${outcomes.map((o) => `${channelLabel(o.channel)} HP 溢出 ${fixedAmount(o.overflowFixed)}`).join(" · ")}${event.beforeHp != null && event.afterHp != null ? ` · 目标 HP ${event.beforeHp}→${event.afterHp}` : ""}`);
  } else {
    rows.push(event.detail ? `兼容摘要：${formatDamageDetailLegacy(event.detail)}` : "无逐通道结算数据。");
  }
  return rows.join("\n");
}

function formatDamageDetailLegacy(detail) {
  if (!detail || detail === "none") return "—";
  return detail.split(";").map((part) => {
    const [channel, absorb, overflow, broke] = part.split(":");
    return `${channelLabel(channel === "direct" ? "" : channel)} 吸甲 ${absorb}/溢出 ${overflow}${broke === "1" ? "/破甲" : ""}`;
  }).join("；");
}

/** 按技能实例追溯其订单触发与结算事件，供准备/领域面板展示。 */
export function buildSkillTrace(events, skillInstanceId) {
  if (!skillInstanceId) return [];
  return (Array.isArray(events) ? events : []).filter((event) =>
    event.skillInstanceId === skillInstanceId
    || (event.kind === "OrderActionResolved" && event.detail && event.detail.includes(skillInstanceId)));
}
