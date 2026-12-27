using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Character composition normalization and cross-inventory installation rules.
/// This boundary coordinates references but does not own persistence or archive recovery.
/// </summary>
internal sealed partial class PlayerCharacterCollectionStore
{
    private PlayerOwnedCharacterProfile WithComposition(PlayerOwnedCharacterProfile character)
    {
        if (!_characterCompositions.TryGet(character.CharacterInstanceId, out var selection))
            return character with { Loadout = null };
        return character with
        {
            Loadout = selection with
            {
                CurrentWeaponSkillInstanceIds = ResolveWeaponSkills(character.Owner, selection.CurrentWeaponInstanceId),
                ReserveWeaponSkillInstanceIds = ResolveWeaponSkills(character.Owner, selection.ReserveWeaponInstanceId),
            },
        };
    }

    private IReadOnlyList<string> ResolveWeaponSkills(PlayerSide owner, string? instanceId)
        => !string.IsNullOrWhiteSpace(instanceId)
            && _weaponInventory.Inventories[owner].TryGet(new WeaponInstanceId(instanceId), out var weapon)
                ? GetWeaponSkillIds(weapon)
                : [];

    private PreparationSlotSelection EnsureWeaponInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds = false)
    {
        string? Ensure(string? definitionId, string? instanceId, string slot)
        {
            if (string.IsNullOrWhiteSpace(definitionId))
            {
                if (!string.IsNullOrWhiteSpace(instanceId))
                    throw new InvalidOperationException("A weapon instance reference cannot exist without a weapon definition.");
                return null;
            }
            if (!_weaponDefinitions.TryGetValue(definitionId, out var definition))
                throw new InvalidOperationException($"Unknown weapon definition '{definitionId}'.");
            var id = migrateLegacyIds
                ? $"weapon:migrated:{owner}:{characterInstanceId}:{slot}:{definitionId}"
                : string.IsNullOrWhiteSpace(instanceId)
                    ? $"weapon:{Guid.NewGuid():N}"
                    : instanceId.Trim();
            var key = new WeaponInstanceId(id);
            if (_characterCompositions.Selections.Any(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
                && (pair.Value.CurrentWeaponInstanceId == id || pair.Value.ReserveWeaponInstanceId == id)))
                throw new InvalidOperationException($"Weapon instance '{id}' is already installed on another character.");
            if (_weaponInventory.Inventories[owner].TryGet(key, out var existing))
            {
                if (!string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Weapon instance '{id}' points to a different definition.");
            }
            else
            {
                _weaponInventory.Inventories[owner] = _weaponInventory.Inventories[owner].Add(
                    new WeaponInstance(key, definition, _skillInventory.WeaponRegistries[owner]));
            }
            return id;
        }

        var currentId = Ensure(selection.CurrentWeaponId, selection.CurrentWeaponInstanceId, "current");
        var reserveId = Ensure(selection.ReserveWeaponId, selection.ReserveWeaponInstanceId, "reserve");
        if (currentId is not null && currentId == reserveId)
            throw new InvalidOperationException("Current and reserve weapon slots must reference different weapon instances.");
        return selection with { CurrentWeaponInstanceId = currentId, ReserveWeaponInstanceId = reserveId };
    }

    private static IReadOnlyList<string> GetWeaponSkillIds(WeaponInstance instance)
        => instance.Skills.Slots
            .Where(slot => slot.InstalledSkillId is not null)
            .Select(slot => slot.InstalledSkillId!.Value.Value)
            .ToArray();

    private static IReadOnlyList<string?> GetWeaponSkillSlotIds(WeaponInstance instance)
        => instance.Skills.Slots
            .Select(slot => slot.InstalledSkillId?.Value)
            .ToArray();

    private WeaponInstance BuildWeaponInstance(
        PlayerSide owner,
        WeaponInstanceSeed seed,
        SkillInstallationRegistry registry,
        SkillLibrary inventory)
    {
        var instance = new WeaponInstance(seed.Id, seed.Definition, registry, seed.Profile);
        if (seed.SkillSlotInstanceIds.Count > instance.Skills.Capacity)
            throw new InvalidOperationException($"Weapon '{seed.Id}' has more skill assignments than its slot capacity.");
        for (var index = 0; index < seed.SkillSlotInstanceIds.Count; index++)
        {
            var rawId = seed.SkillSlotInstanceIds[index];
            if (rawId is null)
                continue;
            if (string.IsNullOrWhiteSpace(rawId))
                throw new InvalidOperationException($"Weapon '{seed.Id}' contains an empty skill instance reference.");
            var result = instance.Skills.Install(index, new SkillInstanceId(rawId), inventory);
            if (!result.Accepted)
                throw new InvalidOperationException($"Weapon '{seed.Id}' cannot install skill '{rawId}': {result.Reject}.");
        }
        return instance;
    }

    private void RebuildWeaponInventory(PlayerSide owner, IEnumerable<WeaponInstanceSeed> seeds)
    {
        var registry = new SkillInstallationRegistry();
        var inventory = GetSkillInventory(owner);
        var instances = seeds.Select(seed => BuildWeaponInstance(owner, seed, registry, inventory)).ToArray();
        _skillInventory.WeaponRegistries[owner] = registry;
        _weaponInventory.Inventories[owner] = new WeaponLibrary(instances);
    }

    private void ValidateCompositionSkillInstallation(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection)
    {
        var characterIds = selection.CharacterSkillInstanceIds ?? [];
        var currentWeaponIds = selection.CurrentWeaponSkillInstanceIds ?? [];
        var reserveWeaponIds = selection.ReserveWeaponSkillInstanceIds ?? [];
        var desired = characterIds.Concat(currentWeaponIds).Concat(reserveWeaponIds).ToArray();
        if (desired.Any(string.IsNullOrWhiteSpace)
            || desired.Distinct(StringComparer.Ordinal).Count() != desired.Length)
            throw new InvalidOperationException("A skill instance must be installed in at most one slot.");

        foreach (var rawId in characterIds)
        {
            if (!_skillInventory.Inventories[owner].Any(instance =>
                instance.Id.Value == rawId && instance.Kind == SkillKind.Character))
                throw new InvalidOperationException($"Character skill '{rawId}' is not a character skill held by {owner}.");
        }
        foreach (var rawId in currentWeaponIds.Concat(reserveWeaponIds))
        {
            if (!_skillInventory.Inventories[owner].Any(instance =>
                instance.Id.Value == rawId && instance.Kind == SkillKind.Weapon))
                throw new InvalidOperationException($"Weapon skill '{rawId}' is not a weapon skill held by {owner}.");
        }

        var installedOnOtherCharacters = _characterCompositions.Selections
            .Where(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
                && _characterInventory.TryGet(pair.Key, out var host)
                && host.Owner == owner)
            .SelectMany(pair => pair.Value.CharacterSkillInstanceIds ?? [])
            .ToHashSet(StringComparer.Ordinal);
        if (characterIds.Any(installedOnOtherCharacters.Contains)
            || currentWeaponIds.Concat(reserveWeaponIds).Any(installedOnOtherCharacters.Contains))
            throw new InvalidOperationException("A skill instance is already installed on another character.");

        var selectedWeapons = new HashSet<string>(StringComparer.Ordinal);
        if (selection.CurrentWeaponInstanceId is { } current) selectedWeapons.Add(current);
        if (selection.ReserveWeaponInstanceId is { } reserve) selectedWeapons.Add(reserve);
        var installedOnOtherWeapons = _weaponInventory.Inventories[owner].Instances
            .Where(instance => !selectedWeapons.Contains(instance.Id.Value))
            .SelectMany(GetWeaponSkillIds)
            .ToHashSet(StringComparer.Ordinal);
        if (desired.Any(installedOnOtherWeapons.Contains))
            throw new InvalidOperationException("A skill instance is already installed on another weapon individual.");
    }

    private void SetWeaponSkillSlots(PlayerSide owner, WeaponInstanceId weaponId, IReadOnlyList<string>? skillInstanceIds)
    {
        if (!_weaponInventory.Inventories[owner].TryGet(weaponId, out var target))
            throw new InvalidOperationException($"Weapon instance '{weaponId}' is not in the {owner} inventory.");
        var ids = (skillInstanceIds ?? []).Select(id => (string?)id).ToArray();
        if (ids.Length > target.Skills.Capacity)
            throw new InvalidOperationException($"Weapon instance '{weaponId}' has only {target.Skills.Capacity} skill slots.");

        var seeds = _weaponInventory.Inventories[owner].Instances.Select(instance =>
            new WeaponInstanceSeed(
                instance.Id,
                instance.Definition,
                instance.Id == weaponId ? ids : GetWeaponSkillSlotIds(instance), instance.Profile));
        RebuildWeaponInventory(owner, seeds);
    }

    private void MigrateWeaponSkillSlotsFromCompositions()
    {
        foreach (var pair in _characterCompositions.Selections.ToArray())
        {
            if (!_characterInventory.TryGet(pair.Key, out var host))
                continue;
            var selection = pair.Value;
            try
            {
                if ((selection.CurrentWeaponSkillInstanceIds?.Count ?? 0) > 0)
                {
                    if (string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId))
                        throw new InvalidOperationException("Current weapon skill assignments have no weapon instance reference.");
                    SetWeaponSkillSlots(host.Owner, new WeaponInstanceId(selection.CurrentWeaponInstanceId), selection.CurrentWeaponSkillInstanceIds);
                }
                if ((selection.ReserveWeaponSkillInstanceIds?.Count ?? 0) > 0)
                {
                    if (string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId))
                        throw new InvalidOperationException("Reserve weapon skill assignments have no weapon instance reference.");
                    SetWeaponSkillSlots(host.Owner, new WeaponInstanceId(selection.ReserveWeaponInstanceId), selection.ReserveWeaponSkillInstanceIds);
                }
                _characterCompositions.Selections[pair.Key] = selection with
                {
                    CurrentWeaponSkillInstanceIds = [],
                    ReserveWeaponSkillInstanceIds = [],
                };
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                _characterCompositions.Remove(pair.Key);
                PreserveArchive("archive.composition.weaponSkillsInvalid");
            }
        }
    }

    private PreparationSlotSelection EnsureArmorInstances(
        PlayerSide owner,
        string characterInstanceId,
        PreparationSlotSelection selection,
        bool migrateLegacyIds = false)
    {
        var requestedIds = migrateLegacyIds ? null : selection.ArmorInstanceIds;
        var definitions = requestedIds is not null
            ? requestedIds.Select(id => _armorInventory.Inventories[owner].TryGet(new ArmorInstanceId(id), out var existing) ? existing.Definition.Id : null).ToArray()
            : (selection.ArmorIds ?? _roles[selection.RoleId].Defaults?.ArmorIds ?? []).ToArray();
        var result = new List<string>(definitions.Length);
        var previousIds = _characterCompositions.TryGet(characterInstanceId, out var old)
            ? old.ArmorInstanceIds ?? [] : [];
        for (var index = 0; index < definitions.Length; index++)
        {
            var definitionId = definitions[index];
            if (string.IsNullOrWhiteSpace(definitionId))
                throw new InvalidOperationException("Armor instance references must resolve to a known armor definition.");
            if (!_armorDefinitions.TryGetValue(definitionId, out var definition))
                throw new InvalidOperationException($"Unknown armor definition '{definitionId}'.");
            string id;
            if (requestedIds is not null)
            {
                id = requestedIds[index];
                if (!_armorInventory.Inventories[owner].TryGet(new ArmorInstanceId(id), out var existing)
                    || !string.Equals(existing.Definition.Id, definitionId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Armor instance '{id}' is missing from the {owner} inventory or references a different definition.");
            }
            else if (index < previousIds.Count
                && _armorInventory.Inventories[owner].TryGet(new ArmorInstanceId(previousIds[index]), out var previous)
                && string.Equals(previous.Definition.Id, definitionId, StringComparison.Ordinal))
            {
                id = previous.Id.Value;
            }
            else
            {
                id = migrateLegacyIds
                    ? $"armor:migrated:{owner}:{characterInstanceId}:{index + 1}:{definitionId}"
                    : $"armor:{Guid.NewGuid():N}";
                var key = new ArmorInstanceId(id);
                if (_armorInventory.Inventories[owner].Contains(key))
                    throw new InvalidOperationException($"Armor migration generated duplicate instance id '{id}'.");
                _armorInventory.Inventories[owner] = _armorInventory.Inventories[owner].Add(new ArmorInstance(key, definition));
            }
            result.Add(id);
        }
        return selection with { ArmorIds = definitions!, ArmorInstanceIds = result };
    }

    private void ValidateCompositionArmorReferences(PlayerSide owner, string characterInstanceId, PreparationSlotSelection selection)
    {
        var ids = selection.ArmorInstanceIds ?? [];
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new InvalidOperationException("A character composition cannot install the same armor individual more than once.");
        foreach (var id in ids)
            if (!_armorInventory.Inventories[owner].TryGet(new ArmorInstanceId(id), out var armor)
                || !(selection.ArmorIds ?? []).Contains(armor.Definition.Id, StringComparer.Ordinal))
                throw new InvalidOperationException($"Armor instance '{id}' does not belong to the {owner} inventory or match the selected definition.");
        if (_characterCompositions.Selections.Any(pair => !string.Equals(pair.Key, characterInstanceId, StringComparison.Ordinal)
            && _characterInventory.TryGet(pair.Key, out var host) && host.Owner == owner
            && (pair.Value.ArmorInstanceIds ?? []).Any(ids.Contains)))
            throw new InvalidOperationException("An armor individual is already installed on another character.");
    }
}
