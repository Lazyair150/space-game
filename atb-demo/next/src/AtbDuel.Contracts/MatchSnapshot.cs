namespace AtbDuel.Contracts;

/// <summary>
/// Read-only projection of a match at one revision. Owned by the projection layer,
/// never by the rules kernel; hidden facts are omitted according to the information
/// classification rules.
/// </summary>
public sealed record MatchSnapshot
{
    public required string ApiVersion { get; init; }
    public required long Revision { get; init; }
    /// <summary>
    /// Current phase node id declared by the match's phase graph environment concept.
    /// The standard graph uses "Setup", "Battle" and "GameOver"; a replacement graph may
    /// declare different phase ids without changing the snapshot contract.
    /// </summary>
    public required string Phase { get; init; }
    public required MatchOutcome Outcome { get; init; }
    public required int Round { get; init; }
    public required int WorldTick { get; init; }
    public int? StopTick { get; init; }
    public int? Horizon { get; init; }
    public int? PendingUnitId { get; init; }
    public required IReadOnlyList<UnitSnapshot> Units { get; init; }
    /// <summary>Independent battlefield positions and their current occupant relationships.</summary>
    public IReadOnlyList<BattlePositionSnapshot> Positions { get; init; } = [];
}

public sealed record BattlePositionSnapshot
{
    public required string Id { get; init; }
    public required PlayerSide Side { get; init; }
    public required int Slot { get; init; }
    public required int Cell { get; init; }
    public int? OccupantUnitId { get; init; }
    public required IReadOnlyList<string> AdjacentPositionIds { get; init; }
}

/// <summary>
/// Public battlefield facts of a unit. Current weapon identity is public; the reserve weapon
/// identity stays hidden until the rules reveal it (only its existence may be indicated).
/// </summary>
public sealed record UnitSnapshot
{
    public required int UnitId { get; init; }
    public required PlayerSide Side { get; init; }
    public required int Cell { get; init; }
    public required int Hp { get; init; }
    public required int MaxHp { get; init; }
    public int PhysicalArmor { get; init; }
    public int MaxPhysicalArmor { get; init; }
    public int MagicArmor { get; init; }
    public int MaxMagicArmor { get; init; }
    public int PhysicalAttack { get; init; }
    public int MagicAttack { get; init; }
    public IReadOnlyList<ProjectedChannelResistance> ChannelResistances { get; init; } = [];
    public required bool Dead { get; init; }
    public required bool Acted { get; init; }
    public required int Progress { get; init; }
    public required int TickTarget { get; init; }
    public string? RoleId { get; init; }
    public string? RoleName { get; init; }
    public string? CurrentWeaponId { get; init; }
    public required bool HasHiddenReserve { get; init; }
    public required IReadOnlyList<string> RevealedWeaponIds { get; init; }
}
