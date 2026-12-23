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
/// Host-supplied configuration for one concrete weapon instance. Skill defaults and plan grants
/// are materialized into fresh owner-scoped SkillInstances for this weapon instance; additional
/// skills can be configured here without mutating the shared weapon content definition.
/// </summary>
public sealed record DuelWeaponDefinition(
    string Id,
    string CategoryId = "blade",
    int TickModifier = 0,
    int DamagePerHit = 2,
    int HitCount = 1,
    int Range = 1,
    DuelAttackMode AttackMode = DuelAttackMode.Single,
    IReadOnlyList<string>? DefaultSkillIds = null,
    IReadOnlyList<SkillOrderPlanGrantDefinition>? DefaultSkillOrderPlans = null,
    IReadOnlyList<string>? AdditionalSkillIds = null,
    int SkillSlotCapacity = 4);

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

    /// <summary>Skills intrinsically owned by this character instance.</summary>
    public IReadOnlyList<SkillInstance> CharacterSkills { get; init; } = [];

    /// <summary>Explicit role-slot references into AuthoritySetup.SkillInventory. Null means legacy default materialization.</summary>
    public IReadOnlyList<SkillInstanceId>? CharacterSkillInstanceIds { get; init; }

    /// <summary>Explicit current-weapon slot references into AuthoritySetup.SkillInventory.</summary>
    public IReadOnlyList<SkillInstanceId>? CurrentWeaponSkillInstanceIds { get; init; }

    /// <summary>Explicit reserve-weapon slot references into AuthoritySetup.SkillInventory.</summary>
    public IReadOnlyList<SkillInstanceId>? ReserveWeaponSkillInstanceIds { get; init; }
}

public sealed record AuthoritySetup
{
    public required ulong Seed { get; init; }
    public required IReadOnlyList<AuthorityUnitSetup> Units { get; init; }
    public int OrderSchedulerBudget { get; init; } = 64;
    public int CellsPerSide { get; init; } = 3;

    /// <summary>
    /// Shared skill definitions supplied by the composition root. The authority materializes
    /// owner-scoped SkillInstances from role and weapon grants; the Kernel receives resolved
    /// neutral profiles keyed by those stable instance ids.
    /// </summary>
    public IReadOnlyDictionary<string, SkillDefinition> Skills { get; init; } =
        new Dictionary<string, SkillDefinition>();

    /// <summary>Public match inventory containing the original skill instances referenced by role/weapon slots.</summary>
    public SkillLibrary? SkillInventory { get; init; }
}
