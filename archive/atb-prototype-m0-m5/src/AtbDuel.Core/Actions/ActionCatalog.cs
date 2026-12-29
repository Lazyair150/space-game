using System.Collections.Immutable;

namespace AtbDuel.Core.Actions;

/// <summary>动作占用的锁槽：整备锁或交战锁。</summary>
internal enum ActionLockSlot
{
    Prep,
    Combat,
}

/// <summary>计划中目标字段的携带策略：Forbidden 禁止携带；Required 必须携带；ViewDependent 由交战视角的目标模式决定。</summary>
internal enum ActionTargetPolicy
{
    Forbidden,
    Required,
    ViewDependent,
}

/// <summary>已注册动作的稳定元数据；只描述协议位置与结构约束，不承载具体结算算法。</summary>
internal sealed record ActionDefinition(
    string Id,
    ActionLockSlot LockSlot,
    bool IsNoOp,
    ActionTargetPolicy TargetPolicy,
    OperationKind? Operation,
    string Summary);

/// <summary>
/// 动作注册表：全部 PrepKind / CombatKind 的单一登记点。
/// 计划结构校验与结算分派都通过本表读取动作元数据；新增动作必须先在此登记并补齐回归测试。
/// </summary>
internal static class ActionCatalog
{
    public static readonly ImmutableArray<ActionDefinition> PrepActions =
    [
        new(
            "prep.none",
            ActionLockSlot.Prep,
            IsNoOp: true,
            ActionTargetPolicy.Forbidden,
            Operation: null,
            "不执行整备操作"),
        new(
            "prep.swap",
            ActionLockSlot.Prep,
            IsNoOp: false,
            ActionTargetPolicy.Required,
            OperationKind.Swap,
            "与相邻存活己方单位互换格位"),
        new(
            "prep.switch",
            ActionLockSlot.Prep,
            IsNoOp: false,
            ActionTargetPolicy.Forbidden,
            OperationKind.Switch,
            "当前武器与后备武器互换，并公开相关武器实例"),
    ];

    public static readonly ImmutableArray<ActionDefinition> CombatActions =
    [
        new(
            "combat.none",
            ActionLockSlot.Combat,
            IsNoOp: true,
            ActionTargetPolicy.Forbidden,
            Operation: null,
            "不执行交战操作"),
        new(
            "combat.attack",
            ActionLockSlot.Combat,
            IsNoOp: false,
            ActionTargetPolicy.ViewDependent,
            OperationKind.Attack,
            "使用交战视角的当前武器或徒手攻击"),
        new(
            "combat.skill",
            ActionLockSlot.Combat,
            IsNoOp: false,
            ActionTargetPolicy.ViewDependent,
            OperationKind.Skill,
            "消耗当前武器释放其类别技能"),
    ];

    public static readonly ImmutableArray<ActionDefinition> All = PrepActions.AddRange(CombatActions);

    public static bool TryPrep(PrepKind kind, out ActionDefinition definition)
    {
        definition = kind switch
        {
            PrepKind.None => PrepActions[0],
            PrepKind.Swap => PrepActions[1],
            PrepKind.Switch => PrepActions[2],
            _ => null!,
        };
        return definition is not null;
    }

    public static bool TryCombat(CombatKind kind, out ActionDefinition definition)
    {
        definition = kind switch
        {
            CombatKind.None => CombatActions[0],
            CombatKind.Attack => CombatActions[1],
            CombatKind.Skill => CombatActions[2],
            _ => null!,
        };
        return definition is not null;
    }

    public static ActionDefinition Prep(PrepKind kind) =>
        TryPrep(kind, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "未注册的整备操作。");

    public static ActionDefinition Combat(CombatKind kind) =>
        TryCombat(kind, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "未注册的交战操作。");

    public static ActionDefinition Operation(OperationKind kind)
    {
        foreach (var definition in All)
        {
            if (definition.Operation == kind)
                return definition;
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "未注册的操作种类。");
    }
}
