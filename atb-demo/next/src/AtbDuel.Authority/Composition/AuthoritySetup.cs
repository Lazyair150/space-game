using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;

namespace AtbDuel.Authority;

public enum DuelAttackMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

/// <summary>
/// Host-supplied weapon profile values for the kernel's R1.4 profile shape. Content integration
/// will replace these fixture-style values in R5; authority never invents rules from them.
/// </summary>
public sealed record DuelWeaponDefinition(
    string Id,
    string CategoryId = "blade",
    int TickModifier = 0,
    int DamagePerHit = 2,
    int HitCount = 1,
    int Range = 1,
    DuelAttackMode AttackMode = DuelAttackMode.Single);

/// <summary>
/// One unit composed by the authority: public battle seed values + its character-domain setup
/// (embedded backend factory, lifecycle policy, initial module instances created via host API).
/// </summary>
public sealed record AuthorityUnitSetup
{
    public required int UnitId { get; init; }
    public required PlayerSide Side { get; init; }
    public required int Cell { get; init; }
    public required int BaseTick { get; init; }
    public required int MaxHp { get; init; }
    public int? Hp { get; init; }
    public string? RoleId { get; init; }
    public string? RoleName { get; init; }
    public DuelWeaponDefinition? CurrentWeapon { get; init; }
    public DuelWeaponDefinition? ReserveWeapon { get; init; }
    public required CharacterDomainSetup Domain { get; init; }
    public ICharacterDomainBackendFactory BackendFactory { get; init; } = V3DomainBackendFactory.Default;
    public IOrderLifecyclePolicy? Lifecycle { get; init; }
}

public sealed record AuthoritySetup
{
    public required ulong Seed { get; init; }
    public required IReadOnlyList<AuthorityUnitSetup> Units { get; init; }
    public int OrderSchedulerBudget { get; init; } = 64;
}
