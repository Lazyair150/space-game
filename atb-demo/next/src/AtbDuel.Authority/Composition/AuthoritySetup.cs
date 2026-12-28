using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// One unit composed by the authority: public battle seed values + its optional character-domain
/// setup (embedded backend factory, lifecycle policy, initial module instances created via host API).
/// </summary>
public sealed record AuthorityUnitSetup
{
    public required int UnitId { get; init; }
    public required PlayerSide Side { get; init; }
    /// <summary>Deployment cell on the battlefield concept; not a role attribute.</summary>
    public required int Cell { get; init; }
    /// <summary>Optional initial HP override; absence uses the role template's MaxHp.</summary>
    public int? Hp { get; init; }
    /// <summary>Stable identity of the owned character individual across separate matches.</summary>
    public CharacterInstanceId? RoleInstanceId { get; init; }
    /// <summary>
    /// Concrete weapon individuals wielded by this character, as a composition relation with a
    /// current pointer. <see cref="WeaponComposition.Empty"/> means unarmed (legal absence).
    /// <see cref="WeaponCompiler"/> is the single point compiling this into kernel-facing handles.
    /// </summary>
    public WeaponComposition Weapons { get; init; } = WeaponComposition.Empty;
    /// <summary>Owned resource domain setup; null when the character has no resource system.</summary>
    public CharacterDomainSetup? Domain { get; init; }

    /// <summary>
    /// Role template for units without an embedded resource domain. When <see cref="Domain"/> is
    /// present its role is authoritative; a unit must carry one of the two.
    /// </summary>
    public RoleCoreDefinition? Role { get; init; }
    public ICharacterDomainBackendFactory? BackendFactory { get; init; }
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

    /// <summary>
    /// Worn armor individuals as composition relations (empty = unarmored). Defense totals are
    /// derived from this composition by <see cref="ArmorComposition"/>; the setup never carries
    /// flattened armor scalars.
    /// </summary>
    public IReadOnlyList<ArmorEquipment> EquippedArmors { get; init; } = [];
}

public sealed record AuthoritySetup
{
    public required ulong Seed { get; init; }
    public required IReadOnlyList<AuthorityUnitSetup> Units { get; init; }
    /// <summary>Backend adapter selected by the outer composition root.</summary>
    public ICharacterDomainBackendFactory? BackendFactory { get; init; }
    public int OrderSchedulerBudget { get; init; } = 64;

    /// <summary>
    /// Battlefield environment concept this match runs on (seat arrangement, position topology,
    /// adjacency and distance operators). Defaults to the symmetric three-seat line; replacing
    /// this concept changes the arena shape without changing kernel or authority flow.
    /// </summary>
    public BattlefieldDefinition Battlefield { get; init; } = BattlefieldDefinition.Standard;

    /// <summary>
    /// Phase graph environment concept this match runs on (phase nodes, capability ports and
    /// trigger-keyed transitions). Defaults to the standard Setup → Battle → GameOver graph;
    /// replacing this concept changes the encounter's stage structure without changing kernel
    /// or authority flow.
    /// </summary>
    public PhaseGraphDefinition PhaseGraph { get; init; } = PhaseGraphDefinition.Standard;

    /// <summary>
    /// Tempo environment concept this match runs on (charge progress per tick, tie-break order
    /// and whether mid-round rescheduling is allowed). Defaults to the standard pace; replacing
    /// this concept changes pacing without changing kernel or authority flow.
    /// </summary>
    public TempoDefinition Tempo { get; init; } = TempoDefinition.Standard;

    /// <summary>
    /// Visibility environment concept this match runs on (initial public weapon knowledge and
    /// reveal triggers). Defaults to the standard disclosure rules; replacing this concept
    /// changes information disclosure without changing kernel or authority flow.
    /// </summary>
    public VisibilityDefinition Visibility { get; init; } = VisibilityDefinition.Standard;

    /// <summary>
    /// Rule strategy concepts injected into this encounter (victory criterion, damage settlement
    /// and round-end movement). Defaults to the standard rules; replacing any strategy changes
    /// kernel behaviour without touching command, action or settlement flow.
    /// </summary>
    public RuleSetDefinition RuleSet { get; init; } = RuleSetDefinition.Standard;

    /// <summary>Shared skill definitions supplied by the composition root.</summary>
    public IReadOnlyDictionary<string, SkillDefinition> Skills { get; init; } =
        new Dictionary<string, SkillDefinition>();

    /// <summary>All concrete skill individuals referenced by the compiled units' skill slots.</summary>
    public SkillLibrary? SkillInventory { get; init; }
}
