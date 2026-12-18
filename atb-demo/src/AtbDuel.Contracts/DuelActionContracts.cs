namespace AtbDuel.Contracts;

/// <summary>单名上场单位的锁定配置：3 名角色各配当前/后备两把不重复武器并占一个己方格位。</summary>
public sealed record DuelSetupUnit(
    string CharacterId,
    string CurrentWeaponDefId,
    string ReserveWeaponDefId,
    int Cell);

public sealed record DuelSetupSubmission(IReadOnlyList<DuelSetupUnit> Units);

/// <summary>整备锁操作：None / Swap(指定相邻己方单位) / Switch，三者互斥。</summary>
public sealed record DuelPrepAction(DuelPrepKind Kind, string? TargetUnitId = null);

/// <summary>交战锁操作：None / Attack / Skill，三者互斥。</summary>
public sealed record DuelCombatAction(DuelCombatKind Kind, string? TargetUnitId = null);

/// <summary>一次行动的两把锁计划；锁内至多一个操作，顺序由 Order 指定。</summary>
public sealed record DuelActionPlan(DuelActionOrder Order, DuelPrepAction Prep, DuelCombatAction Combat);

/// <summary>
/// 预览是对当前状态与计划的只读投影。确定性步骤的事件在 DeterministicEvents 中给出，
/// 其 Sequence 为 null（不是事件流中的事实）；随机步骤只标注 ContainsRandom 与候选。
/// </summary>
public sealed record DuelActionPreview(
    string UnitId,
    DuelActionOrder Order,
    int ViewCell,
    int AttackRange,
    string? EffectiveWeaponDefId,
    bool IsBarehand,
    string? SkillId,
    IReadOnlyList<string> AttackCandidates,
    IReadOnlyList<string> SkillCandidates,
    bool ContainsRandom,
    string? SkillWeaponInstanceId,
    string? SkillPromotedWeaponInstanceId,
    IReadOnlyList<DuelEvent> DeterministicEvents);
