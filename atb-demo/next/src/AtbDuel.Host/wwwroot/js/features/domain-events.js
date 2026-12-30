import { formatDamageOutcomes } from "../core/combat-semantics.js";

// Event timeline projection: owns only its filter state and event formatting.
export function createDomainEventsFeature(dependencies) {
  const { $, getState, htmlEscape, eventLabels, orderStageLabel, prepChannelName, unitRef, describeDamageBreakdown } = dependencies;

  const eventTimeline = {
    query: "",
    category: "all",
    followLatest: true,
  };

  const EVENT_TONES = {
    ActionStepExecuted: "action", ActionSkipped: "skip", DamageDealt: "damage",
    Healed: "heal", UnitDied: "death", WeaponSwitched: "weapon",
    WeaponConsumed: "weapon", OrderActionResolved: "order",
    OrderStageReached: "order-stage", AssemblyChanged: "private",
    TickAdvanced: "tick", GameEnded: "end",
  };

  const EVENT_CATEGORY_KINDS = {
    combat: new Set([
      "ActionConsumed", "ActionStepExecuted", "ActionSkipped", "DamageDealt", "Healed",
      "UnitDied", "UnitsSwapped", "UnitMoved", "UnitAdvanced", "WeaponSwitched", "WeaponConsumed",
    ]),
    orders: new Set([
      "OrderActionResolved", "OrderStageReached", "AssemblyChanged",
      "ProducerDeliveryBlocked", "WorkbenchRuntimeBlocked",
    ]),
  };

  const LOCK_SLOT_LABELS = { Prep: "整备锁", Combat: "交战锁" };

  function eventCategory(kind) {
    if (EVENT_CATEGORY_KINDS.combat.has(kind)) return "combat";
    if (EVENT_CATEGORY_KINDS.orders.has(kind)) return "orders";
    return "system";
  }

  function setEventQuery(value) { eventTimeline.query = value ?? ""; }
  function setEventCategory(value) { eventTimeline.category = value ?? "all"; }
  function setEventFollowLatest(value) { eventTimeline.followLatest = Boolean(value); }
  function resetEventFilters() {
    eventTimeline.query = "";
    eventTimeline.category = "all";
  }

  function formatDamageDetail(detail) {
    if (!detail || detail === "none") return detail || "—";
    return detail.split(";").map((part) => {
      const [channel, absorb, overflow, broke] = part.split(":");
      return `${prepChannelName(channel === "direct" ? "" : channel) || "直连"}:吸甲${absorb}/溢出${overflow}${broke === "1" ? "/破甲" : ""}`;
    }).join("；");
  }

  function formatEvent(event) {
    const parts = [];
    if (event.unitId != null) parts.push(unitRef(event.unitId));
    if (event.targetUnitId != null) parts.push(`→ ${unitRef(event.targetUnitId)}`);
    if (event.amount != null) parts.push(`数值 ${event.amount}`);
    if (event.beforeHp != null && event.afterHp != null) parts.push(`HP ${event.beforeHp}→${event.afterHp}`);
    if (event.fromCell != null && event.toCell != null) parts.push(`格位 ${event.fromCell}→${event.toCell}`);
    if (event.round != null) parts.push(`回合 ${event.round}`);
    if (event.worldTick != null) parts.push(`tick ${event.worldTick}`);
    if (event.actionId) parts.push(`动作 ${event.actionId}`);
    if (event.kind === "ActionStepExecuted" && event.detail) {
      parts.push(`锁槽 ${LOCK_SLOT_LABELS[event.detail] ?? event.detail}`);
    } else if (event.kind === "OrderStageReached") {
      parts.push(`阶段状态 ${orderStageLabel(event.outcome)}`);
    } else if (event.outcome) {
      parts.push(`结果 ${event.outcome}`);
    }
    if (event.kind === "DamageDealt") {
      const structured = formatDamageOutcomes(event.damageOutcomes);
      if (structured) parts.push(`逐通道结算 ${structured}`);
      else if (event.detail) parts.push(`承伤（兼容摘要）${formatDamageDetail(event.detail)}`);
    }
    if (event.orderId != null) parts.push(`订单 #${event.orderId}`);
    if (event.kind === "OrderActionResolved") {
      const owner = getState()?.view?.ownUnits?.find((unit) => unit.unitId === event.unitId);
      const readout = owner?.domain?.readouts?.find((item) => item.moduleId === event.orderId);
      if (readout?.skill) parts.push(`技能 ${readout.skill.name}`);
      if (event.outcome && event.outcome !== "Delivered") parts.push("未产生技能效果");
    }
    if (event.kind === "OrderStageReached") {
      if (event.schedulerTick != null) parts.push(`调度步 ${event.schedulerTick}`);
      if (event.stageIndex != null) parts.push(`阶段 ${event.stageIndex + 1} ${event.stageName ?? ""}${event.stageOk ? "（通过）" : "（未通过）"}`);
    }
    if (event.deliveredJars != null) parts.push(`交付 ${event.deliveredJars}/${event.totalJars ?? "?"}`);
    if (event.actualCost != null) parts.push(`实际消耗 ${event.actualCost}`);
    if (event.eventCount != null) parts.push(`宏内事件 ${event.eventCount}`);
    if (event.weaponId) parts.push(`武器 ${event.weaponId}`);
    if (event.otherWeaponId) parts.push(`备用 ${event.otherWeaponId}`);
    if (event.kind === "OrderActionResolved" && event.detail) {
      const failureLabels = {
        NotFeasible: "当前资源条件不可行",
        ReadoutStale: "订单读数已过期",
        ReadoutRequired: "缺少有效订单读数",
        Unavailable: "订单当前不可用",
        NotFound: "订单模块不存在",
        CharacterDomainUnavailable: "角色资源域不可用",
      };
      parts.push("执行原因 " + (failureLabels[event.detail] ?? event.detail));
    } else if (event.detail && event.kind !== "ActionStepExecuted") {
      const detailLabels = {
        RandomTie: "满格并列随机裁决",
        Order: "按行动条顺序",
        ExternalCommand: "外部指令",
        PendingActorChanged: "待行动者变化",
        ActionResolved: "行动结算",
        RoundStarted: "回合开始",
        TickAdvanced: "时间推进",
        UnitDied: "单位倒下",
        TargetChanged: "目标变化",
      };
      parts.push(detailLabels[event.detail] ?? event.detail);
    }
    if (event.rejectCode) parts.push(`拒绝 ${event.rejectCode}`);
    if (event.fromVersion != null && event.toVersion != null) parts.push(`版本 ${event.fromVersion}→${event.toVersion}`);
    if (event.causeSequence != null) parts.push(`起因 #${event.causeSequence}`);
    return parts.join(" · ");
  }

  function renderEvents({ stateUpdated = false } = {}) {
    const state = getState();
    const timeline = eventTimeline;
    const log = $("eventLog");
    const previousScrollTop = log?.scrollTop ?? 0;
    const pill = $("eventCountPill");
    const events = state?.events ?? [];
    const query = timeline.query.trim().toLocaleLowerCase();
    const recent = query ? events : events.slice(-200);
    const filtered = recent.filter((event) => {
      if (timeline.category !== "all" && eventCategory(event.kind) !== timeline.category) return false;
      if (!query) return true;
      const searchable = [
        eventLabels[event.kind] ?? event.kind,
        formatEvent(event),
        event.sequence,
        event.revision,
        event.round,
        event.worldTick,
        event.unitId,
        event.targetUnitId,
      ].filter(value => value != null).join(" ").toLocaleLowerCase();
      return searchable.includes(query);
    });
    if (pill) {
      pill.textContent = query || timeline.category !== "all"
        ? `${filtered.length} / ${recent.length} 条`
        : `${events.length} 条`;
      pill.setAttribute("aria-label", `当前显示 ${filtered.length} 条，最近事件 ${recent.length} 条，总计 ${events.length} 条`);
    }
    if (!log) return;
    if (!recent.length) {
      log.innerHTML = `<div class="empty-state">暂无事件。准备锁定、翻开、tick 与战斗行动会按时间顺序记录在这里。</div>`;
      return;
    }
    if (!filtered.length) {
      log.innerHTML = `<div class="empty-state">没有符合当前条件的事件。试试其他关键词或切换事件类型。</div>`;
      return;
    }
    log.innerHTML = filtered.map((event) => {
      const tone = EVENT_TONES[event.kind] ? ` ${EVENT_TONES[event.kind]}` : "";
      const cause = event.causeSequence != null
        ? ` <button type="button" class="cause-link" data-cause-sequence="${event.causeSequence}" aria-label="定位起因事件 ${event.causeSequence}">起因 #${event.causeSequence}</button>`
        : "";
      const meta = [`Rev ${event.revision}`];
      if (event.round != null) meta.push(`回合 ${event.round}`);
      if (event.worldTick != null) meta.push(`Tick ${event.worldTick}`);
      const settlement = event.kind === "DamageDealt" && Array.isArray(event.damageOutcomes)
        ? `<details class="settlement-detail"><summary>展开伤害结算链路（攻击方 → 伤害包 → 目标防御 → 结果）</summary><pre>${htmlEscape(describeDamageBreakdown(event, (id) => id))}</pre></details>`
        : "";
      const skillTrace = event.skillInstanceId
        ? ` <button type="button" class="trace-link" data-skill-trace="${htmlEscape(event.skillInstanceId)}" aria-label="按技能实例 ${htmlEscape(event.skillInstanceId)} 追溯">追溯技能 ${htmlEscape(event.skillInstanceId)}</button>`
        : "";
      return `<article class="event-item${tone}" id="event-${event.sequence}" data-event-category="${eventCategory(event.kind)}" tabindex="-1">
        <div class="event-heading">
          <span class="event-seq">#${event.sequence}</span>
          <span class="event-kind">${htmlEscape(eventLabels[event.kind] ?? event.kind)}</span>
          <span class="event-meta">${htmlEscape(meta.join(" · "))}</span>
        </div>
        <div class="event-text">${htmlEscape(formatEvent(event))}${cause}${skillTrace}</div>
        ${settlement}
      </article>`;
    }).join("");
    if (stateUpdated && timeline.followLatest) log.scrollTop = log.scrollHeight;
    else log.scrollTop = previousScrollTop;
  }

  return { renderEvents, setEventQuery, setEventCategory, setEventFollowLatest, resetEventFilters, formatEvent, formatDamageDetail, eventCategory };
}
