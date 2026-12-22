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
    DuelAttackMode AttackMode = DuelAttackMode.Single,
    IReadOnlyList<string>? DefaultSkillIds = null,
    IReadOnlyList<SkillOrderPlanGrantDefinition>? DefaultSkillOrderPlans = null,
    IReadOnlyList<string>? AdditionalSkillIds = null);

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
    /// <summary>
    /// Fresh lifecycle policy factory per CharacterDomain. A factory (not a shared instance) is
    /// required so that replaying history into a rebuilt draft branch yields an independent policy
    /// state instead of leaking state across branches.
    /// </summary>
    public Func<IOrderLifecyclePolicy>? LifecycleFactory { get; init; }

    /// <summary>Skills intrinsically owned by this character instance.</summary>
    public IReadOnlyList<SkillInstance> CharacterSkills { get; init; } = [];

    /// <summary>Per-weapon-instance plan configuration keyed by skill definition id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<SkillOrderPlanDefinition>>? WeaponSkillOrderPlans { get; init; }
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
}
