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
/// Kernel-facing snapshot of one concrete weapon individual's template attributes. Skills are
/// not embedded here: the unit's explicit current/reserve weapon skill-slot instance ids carry
/// the installed skills, and the weapon instance itself is owned by the seat inventory.
/// </summary>
public sealed record DuelWeaponDefinition(
    string Id,
    string CategoryId = "blade",
    int TickModifier = 0,
    int DamagePerHit = 2,
    int HitCount = 1,
    int Range = 1,
    DuelAttackMode AttackMode = DuelAttackMode.Single,
    int SkillSlotCapacity = 2);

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
    /// <summary>Stable identity of the owned character individual across separate matches.</summary>
    public string? RoleInstanceId { get; init; }
    /// <summary>Stable identities of the two owned weapon individuals across separate matches.</summary>
    public string? CurrentWeaponInstanceId { get; init; }
    public string? ReserveWeaponInstanceId { get; init; }
    public DuelWeaponDefinition? CurrentWeapon { get; init; }
    public DuelWeaponDefinition? ReserveWeapon { get; init; }
    public required CharacterDomainSetup Domain { get; init; }
    public ICharacterDomainBackendFactory BackendFactory { get; init; } = V3DomainBackendFactory.Default;
    /// <summary>
    /// Fresh lifecycle policy factory per CharacterDomain. A factory (not a shared instance) is
    /// required so that replaying history into a rebuilt draft branch yields an independent policy
    /// state instead of leaking state across branches.
    /// </summary>
    public Func<IOrderLifecyclePolicy>? LifecycleFactory { get; init; }

    /// <summary>Concrete skill individuals installed in this character's character-skill slots.</summary>
    public IReadOnlyList<SkillInstanceId>? CharacterSkillInstanceIds { get; init; } = [];

    /// <summary>Concrete skill individuals installed in the current weapon's skill slots.</summary>
    public IReadOnlyList<SkillInstanceId>? CurrentWeaponSkillInstanceIds { get; init; } = [];

    /// <summary>Concrete skill individuals installed in the reserve weapon's skill slots (preserved, not currently available).</summary>
    public IReadOnlyList<SkillInstanceId>? ReserveWeaponSkillInstanceIds { get; init; } = [];
}

public sealed record AuthoritySetup
{
    public required ulong Seed { get; init; }
    public required IReadOnlyList<AuthorityUnitSetup> Units { get; init; }
    public int OrderSchedulerBudget { get; init; } = 64;
    public int CellsPerSide { get; init; } = 3;

    /// <summary>Shared skill definitions supplied by the composition root.</summary>
    public IReadOnlyDictionary<string, SkillDefinition> Skills { get; init; } =
        new Dictionary<string, SkillDefinition>();

    /// <summary>All concrete skill individuals referenced by the compiled units' skill slots.</summary>
    public SkillLibrary? SkillInventory { get; init; }
}
