using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 档案载入入口与迁移目标适配。schema 解析、逐级迁移和跨库存一致性修复
/// 统一由 <see cref="PlayerCollectionMigrator"/> 负责，避免两套迁移实现漂移。
/// </summary>
internal sealed partial class PlayerCharacterCollectionStore
{
    private void Load() => PlayerCollectionMigrator.Load(this);

    private void PreserveArchive(string reason)
    {
        _archivePreserved = true;
        LoadWarning ??= reason;
    }

    private void SeedStarterCharacters() => PlayerCollectionMigrator.SeedStarterCharacters(this);

    string? IPlayerCollectionMigrationTarget.ArchivePath => _path;
    IReadOnlyDictionary<string, RoleCoreDefinition> IPlayerCollectionMigrationTarget.Roles => _roles;
    IReadOnlyDictionary<string, SkillDefinition> IPlayerCollectionMigrationTarget.SkillDefinitions => _skillDefinitions;
    IReadOnlyDictionary<string, WeaponDefinition> IPlayerCollectionMigrationTarget.WeaponDefinitions => _weaponDefinitions;
    IReadOnlyDictionary<string, ArmorDefinition> IPlayerCollectionMigrationTarget.ArmorDefinitions => _armorDefinitions;
    IReadOnlyCollection<string> IPlayerCollectionMigrationTarget.WeaponCategoryIds => _weaponCategoryIds;
    ShapeCatalog IPlayerCollectionMigrationTarget.Shapes => _shapes;
    PlayerCharacterInventory IPlayerCollectionMigrationTarget.CharacterInventory => _characterInventory;
    PlayerCharacterCompositionStore IPlayerCollectionMigrationTarget.CharacterCompositions => _characterCompositions;
    PlayerSkillInventory IPlayerCollectionMigrationTarget.SkillInventory => _skillInventory;
    PlayerWeaponInventory IPlayerCollectionMigrationTarget.WeaponInventory => _weaponInventory;
    PlayerArmorInventory IPlayerCollectionMigrationTarget.ArmorInventory => _armorInventory;
    bool IPlayerCollectionMigrationTarget.ArchivePreserved => _archivePreserved;

    void IPlayerCollectionMigrationTarget.PreserveArchive(string reason) => PreserveArchive(reason);
    void IPlayerCollectionMigrationTarget.Save() => Save();

    void IPlayerCollectionMigrationTarget.RebuildWeaponInventory(
        PlayerSide owner,
        IEnumerable<WeaponInstanceSeed> seeds)
        => RebuildWeaponInventory(owner, seeds);

    PreparationSlotSelection IPlayerCollectionMigrationTarget.EnsureWeaponInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds)
        => EnsureWeaponInstances(owner, characterInstanceId, selection, migrateLegacyIds);

    PreparationSlotSelection IPlayerCollectionMigrationTarget.EnsureArmorInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds)
        => EnsureArmorInstances(owner, characterInstanceId, selection, migrateLegacyIds);

    void IPlayerCollectionMigrationTarget.MigrateWeaponSkillSlotsFromCompositions()
        => MigrateWeaponSkillSlotsFromCompositions();
}
