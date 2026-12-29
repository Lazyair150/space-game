using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// 编译边界的只读快照：聚合复制内部集合后交给编译计划构建器，
/// 协作者无法读取或改写仍在变化的聚合内部 Dictionary/Array。
/// </summary>
internal sealed record PreparationCompileSnapshot(
    ulong Seed,
    ContentPackV2 Content,
    BattlefieldDefinition Battlefield,
    PhaseGraphDefinition PhaseGraph,
    TempoDefinition Tempo,
    VisibilityDefinition Visibility,
    RuleSetDefinition RuleSet,
    IReadOnlyDictionary<string, RoleCoreDefinition> Roles,
    IReadOnlyDictionary<string, WeaponDefinition> Weapons,
    IReadOnlyDictionary<string, ArmorDefinition> Armors,
    IReadOnlyDictionary<string, SkillDefinition> Skills,
    IReadOnlyList<int> SeatCapacity,
    IReadOnlyList<int> SeatUnitOffset,
    IReadOnlyList<PreparationCompileSeatSnapshot> Seats,
    IReadOnlyList<SkillLibrary> SkillInventories,
    ICharacterDomainBackendFactory? BackendFactory);

internal sealed record PreparationCompileSeatSnapshot(
    IReadOnlyList<string?> Deployments,
    IReadOnlyList<int?> Positions,
    IReadOnlyDictionary<string, PreparationSession.Composition> Compositions,
    IReadOnlyDictionary<string, CharacterInstanceProfile> CharacterProfiles,
    IReadOnlyDictionary<string, PreparationSession.ArmorProfileRegistration> ArmorProfiles,
    IReadOnlyDictionary<string, WeaponInstanceProfile> WeaponProfiles,
    SkillLibrary SkillInventory);

internal sealed record PreparationCompilePlan(
    AuthoritySetup Setup,
    IReadOnlyList<PreparationUnitModulePlan> ModulePlans);
