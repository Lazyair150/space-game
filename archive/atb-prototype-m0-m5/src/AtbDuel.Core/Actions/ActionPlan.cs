using AtbDuel.Core.Content;

namespace AtbDuel.Core.Actions;

internal enum ActionOrder
{
    PrepFirst,
    CombatFirst,
}

internal enum PrepKind
{
    None,
    Swap,
    Switch,
}

internal enum CombatKind
{
    None,
    Attack,
    Skill,
}

internal enum OperationKind
{
    Swap,
    Switch,
    Attack,
    Skill,
}

internal sealed record PrepAction(PrepKind Kind, UnitId? TargetUnitId = null)
{
    public static PrepAction None { get; } = new(PrepKind.None);

    public static PrepAction Swap(UnitId target) => new(PrepKind.Swap, target);

    public static PrepAction Switch { get; } = new(PrepKind.Switch);
}

internal sealed record CombatAction(CombatKind Kind, UnitId? TargetUnitId = null)
{
    public static CombatAction None { get; } = new(CombatKind.None);

    public static CombatAction Attack(UnitId? target = null) => new(CombatKind.Attack, target);

    public static CombatAction Skill(UnitId? target = null) => new(CombatKind.Skill, target);
}

internal sealed record ActionPlan(ActionOrder Order, PrepAction Prep, CombatAction Combat)
{
    public static ActionPlan Empty { get; } = new(ActionOrder.PrepFirst, PrepAction.None, CombatAction.None);
}

internal sealed record ActionPreview(
    UnitId Unit,
    ActionOrder Order,
    int ViewCell,
    int AttackRange,
    WeaponDef? EffectiveWeapon,
    bool IsBarehand,
    SkillDef? Skill,
    IReadOnlyList<UnitId> AttackCandidates,
    IReadOnlyList<UnitId> SkillCandidates,
    bool ContainsRandom,
    WeaponInstanceId? SkillWeaponInstanceId,
    WeaponInstanceId? SkillPromotedWeaponInstanceId,
    IReadOnlyList<Observation.DuelEvent> DeterministicEvents);
