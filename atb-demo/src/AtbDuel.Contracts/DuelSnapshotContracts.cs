namespace AtbDuel.Contracts;

/// <summary>
/// 武器实例快照。Revealed 反映该实例的公开状态；对手视角下未公开的后备武器
/// 不会出现在快照中（对应单位只给出 HasHiddenReserve = true）。
/// </summary>
public sealed record DuelWeaponSnapshot(string Id, string DefId, bool Revealed);

public sealed record DuelUnitSnapshot(
    string Id,
    DuelSide Owner,
    string CharacterId,
    int Cell,
    int Hp,
    int MaxHp,
    bool Dead,
    int Progress,
    int TickCap,
    bool Acted,
    DuelWeaponSnapshot? CurrentWeapon,
    DuelWeaponSnapshot? ReserveWeapon,
    bool HasHiddenReserve);

/// <summary>
/// 玩家视角数据。Hand 始终公开；Setup 只对所有者本人返回，
/// 对手（及未锁定时的自己）为 null，避免通过准备配置泄漏后备武器。
/// </summary>
public sealed record DuelPlayerSnapshot(
    DuelSide Side,
    IReadOnlyList<string> Hand,
    bool SetupLocked,
    DuelSetupSubmission? Setup);

/// <summary>
/// 某一视角的完整只读快照。快照由 Core 唯一状态新鲜投影得出，不缓存第二份玩家状态；
/// 未公开信息在投影阶段直接省略，而不是仅靠界面隐藏。
/// </summary>
public sealed record DuelSnapshot(
    DuelSide Viewer,
    string ContentVersion,
    string ContentHash,
    DuelRuleset Ruleset,
    DuelPhase Phase,
    int Round,
    int TickCount,
    int Revision,
    DuelWinner Winner,
    IReadOnlyList<DuelPlayerSnapshot> Players,
    IReadOnlyList<DuelUnitSnapshot> Units,
    string? PendingUnitId);
