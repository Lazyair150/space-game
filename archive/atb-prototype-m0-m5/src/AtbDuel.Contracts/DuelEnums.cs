namespace AtbDuel.Contracts;

/// <summary>对局方。Player0 是玩家一（近端/格位 1–3），Player1 是玩家二（远端/格位 4–6）。</summary>
public enum DuelSide
{
    Player0 = 0,
    Player1 = 1,
}

public enum DuelPhase
{
    Setup,
    Reveal,
    Battle,
    GameOver,
}

public enum DuelWinner
{
    None,
    Player0,
    Player1,
    Draw,
}

public enum DuelTargetMode
{
    Single,
    Group,
    Random,
}

public enum DuelEffectKind
{
    Damage,
    Heal,
}

public enum DuelTargetSide
{
    Enemy,
    Ally,
}

public enum DuelActionOrder
{
    PrepFirst,
    CombatFirst,
}

public enum DuelPrepKind
{
    None,
    Swap,
    Switch,
}

public enum DuelCombatKind
{
    None,
    Attack,
    Skill,
}

public enum DuelOperationKind
{
    Swap,
    Switch,
    Attack,
    Skill,
}

public enum DuelSkipReason
{
    TargetUnavailable,
    TargetNotAdjacent,
    NoReserveWeapon,
    NoCurrentWeapon,
    SkillUnavailable,
    NoValidTarget,
    TargetInvalid,
}

public enum DuelRandomPurpose
{
    ReadyTieBreak,
    RandomAttackTarget,
    RandomSkillTarget,
}

public enum DuelErrorCode
{
    // 命令与规则拒绝
    InvalidPhase,
    WrongSide,
    SetupAlreadySubmitted,
    InvalidSetup,
    NoPendingAction,
    InvalidPlan,
    NoValidSwapTarget,
    NoReserveWeapon,
    TargetRequired,
    TargetNotAllowed,
    TargetInvalid,
    SkillUnavailable,
    NoSkillTarget,
    CannotAdvanceTick,

    // 内容校验
    ContentInvalid,
    ContentInvalidJson,
    ContentMissingVersion,
    ContentInvalidRuleset,
    ContentInvalidCategory,
    ContentInvalidCharacter,
    ContentInvalidWeapon,
    ContentInvalidSkill,
    ContentDuplicateId,
    ContentUnknownReference,
    ContentDuplicateSkillForCategory,
    ContentInvalidSkillTargeting,
    ContentTooFewCharacters,
    ContentInfeasibleEquipment,

    // 回放
    ReplayInvalid,
    ReplayContentMismatch,
}
