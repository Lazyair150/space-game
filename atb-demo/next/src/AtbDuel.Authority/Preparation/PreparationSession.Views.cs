using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Read-model and detached snapshot operations for the preparation aggregate.
/// Mutation policy remains in PreparationSession; this partial owns only safe
/// snapshots and projection inputs consumed by PreparationViewProjector.
/// </summary>
public sealed partial class PreparationSession
{
    /// <summary>Captures a detached, immutable snapshot of a saved lineup slot.</summary>
    public PreparationSlotSnapshot GetSelectionSnapshot(PlayerSide seat, int slotIndex)
    {
        var seatIndex = SeatIndex(seat);
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex])
            throw new ArgumentOutOfRangeException(nameof(slotIndex));

        var characterInstanceId = _deployments[seatIndex][slotIndex]
            ?? throw new InvalidOperationException("The requested preparation slot is empty.");
        var selection = _compositions[seatIndex][characterInstanceId];
        return PreparationSlotSnapshot.Capture(new PreparationSlotSelection(
            selection.RoleId,
            _positions[seatIndex][slotIndex] ?? 0,
            selection.CurrentWeaponId,
            selection.ReserveWeaponId,
            selection.Producers,
            selection.Workbenches,
            selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CharacterInstanceId,
            selection.CurrentWeaponInstanceId,
            selection.ReserveWeaponInstanceId,
            selection.ArmorIds,
            selection.ArmorInstanceIds.Count == 0 ? null : selection.ArmorInstanceIds));
    }

    /// <summary>Generates the persisted selection shape from its detached snapshot.</summary>
    public PreparationSlotSelection GetSelection(PlayerSide seat, int slotIndex)
        => GetSelectionSnapshot(seat, slotIndex).ToSelection();

    public PreparationView GetCurrentView()
    {
        var acting = DraftingSeat;
        if (acting is not null)
        {
            var seatIndex = acting == PlayerSide.Player0 ? 0 : 1;
            var slots = new List<PreparationDraftSlotView>(_seatCapacity[seatIndex]);
            for (var i = 0; i < _seatCapacity[seatIndex]; i++)
            {
                if (_deployments[seatIndex][i] is not { } deployedCharacterId)
                {
                    slots.Add(new PreparationDraftSlotView(i, null, null, null, null, null, null, null));
                    continue;
                }

                var selection = _compositions[seatIndex][deployedCharacterId];
                slots.Add(new PreparationDraftSlotView(
                    i,
                    selection.RoleId,
                    _positions[seatIndex][i],
                    selection.CurrentWeaponId,
                    selection.ReserveWeaponId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId is null ? null : _weapons[selection.CurrentWeaponId].Name,
                    selection.ReserveWeaponId is null ? null : _weapons[selection.ReserveWeaponId].Name,
                    selection.Producers,
                    selection.Workbenches,
                    selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
                    selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                    selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                    $"character:{selection.CharacterInstanceId}",
                    selection.CurrentWeaponInstanceId,
                    selection.ReserveWeaponInstanceId,
                    selection.CharacterInstanceId,
                    selection.ArmorIds,
                    selection.ArmorIds.Select(id => _armors.TryGetValue(id, out var armor) ? armor.Name : id).ToArray(),
                    selection.ArmorInstanceIds.Count == 0 ? null : selection.ArmorInstanceIds)
                {
                    EffectiveAttributes = BuildEffectiveAttributesView(seatIndex, selection),
                });
            }

            return PreparationViewProjector.Project(new PreparationViewSnapshot(
                Stage, _revision, acting, _locked[0], _locked[1], slots, [],
                false, _maxSeatsPerSide, _battlefield, _protocol.Id, InitialActingSeat,
                new PreparationSeatSkillInventoryView(
                    acting.Value,
                    BuildSkillInstanceViews(_skillInventories[seatIndex]))));
        }

        return PreparationViewProjector.Project(new PreparationViewSnapshot(
            Stage, _revision, null, _locked[0], _locked[1], [], BuildRevealedSlots(),
            IsRevealed, _maxSeatsPerSide, _battlefield, _protocol.Id, InitialActingSeat, null));
    }

    /// <summary>按席位读取；准备阶段只有当前行动席位可以读取自己的草稿。</summary>
    public PreparationView GetView(PlayerSide viewer)
    {
        if (DraftingSeat is { } draftingSeat && viewer != draftingSeat)
        {
            throw new InvalidOperationException("Preparation drafts are visible only to the acting seat.");
        }

        return GetCurrentView();
    }

    private PreparationEffectiveAttributesView BuildEffectiveAttributesView(int seatIndex, Composition selection)
    {
        var characterId = selection.CharacterInstanceId
            ?? throw new InvalidOperationException("A preparation composition is missing its character individual id.");
        var role = _roles[selection.RoleId];
        var characterProfile = _characterProfiles[seatIndex].TryGetValue(characterId, out var registeredCharacterProfile)
            ? registeredCharacterProfile
            : CharacterInstanceProfile.FromDefinition(role);
        var effectiveRole = characterProfile.ApplyTo(role);

        PreparationWeaponAttributeSourceView? currentWeaponView = null;
        var weaponProfileSources = new List<PreparationWeaponProfileSourceView>();
        var weaponTickModifier = 0;
        if (selection.CurrentWeaponId is { } weaponDefinitionId
            && _weapons.TryGetValue(weaponDefinitionId, out var weaponDefinition))
        {
            var weaponInstanceId = selection.CurrentWeaponInstanceId ?? $"weapon:preview:{characterId}:current";
            var weaponProfile = FindWeaponProfile(seatIndex, selection.CurrentWeaponInstanceId)
                ?? WeaponInstanceProfile.FromDefinition(weaponDefinition);
            var effectiveWeapon = weaponProfile.ApplyTo(weaponDefinition);
            weaponProfileSources.Add(new PreparationWeaponProfileSourceView(
                "当前武器", weaponInstanceId, true, weaponDefinition, weaponProfile, effectiveWeapon));
            weaponTickModifier = effectiveWeapon.TickModifier;
            currentWeaponView = new PreparationWeaponAttributeSourceView(
                weaponInstanceId,
                effectiveWeapon.Name,
                effectiveWeapon.TickModifier,
                effectiveWeapon.HitCount,
                effectiveWeapon.Range,
                effectiveWeapon.TargetMode,
                effectiveWeapon.AttackKind);
        }

        if (selection.ReserveWeaponId is { } reserveWeaponDefinitionId
            && _weapons.TryGetValue(reserveWeaponDefinitionId, out var reserveWeaponDefinition))
        {
            var reserveWeaponInstanceId = selection.ReserveWeaponInstanceId ?? $"weapon:preview:{characterId}:reserve";
            var reserveWeaponProfile = FindWeaponProfile(seatIndex, selection.ReserveWeaponInstanceId)
                ?? WeaponInstanceProfile.FromDefinition(reserveWeaponDefinition);
            weaponProfileSources.Add(new PreparationWeaponProfileSourceView(
                "备用武器", reserveWeaponInstanceId, false, reserveWeaponDefinition, reserveWeaponProfile,
                reserveWeaponProfile.ApplyTo(reserveWeaponDefinition)));
        }

        var equipped = new List<ArmorEquipment>();
        var armorSources = new List<PreparationArmorAttributeSourceView>();
        var armorProfileSources = new List<PreparationArmorProfileSourceView>();
        if (selection.ArmorInstanceIds.Count > 0)
        {
            foreach (var armorInstanceId in selection.ArmorInstanceIds)
            {
                if (!_armorProfiles[seatIndex].TryGetValue(armorInstanceId, out var registration))
                    throw new InvalidOperationException($"Armor instance '{armorInstanceId}' is missing from the seat inventory while building its preview.");
                var instance = new ArmorInstance(new ArmorInstanceId(armorInstanceId), registration.Definition, registration.Profile);
                equipped.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equipped.Count + 1), instance));
                armorProfileSources.Add(new PreparationArmorProfileSourceView(
                    armorInstanceId, registration.Definition, registration.Profile, registration.Profile));
                armorSources.Add(new PreparationArmorAttributeSourceView(
                    armorInstanceId,
                    registration.Profile.Name,
                    registration.Profile.PhysicalArmor,
                    registration.Profile.MagicArmor));
            }
        }
        else
        {
            foreach (var armorId in selection.ArmorIds)
            {
                if (!_armors.TryGetValue(armorId, out var definition))
                    continue;
                var instanceId = $"character:{characterId}/armor:{armorId}";
                var instance = new ArmorInstance(new ArmorInstanceId(instanceId), definition);
                equipped.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equipped.Count + 1), instance));
                armorProfileSources.Add(new PreparationArmorProfileSourceView(
                    instanceId, definition, instance.Profile, instance.Profile));
                armorSources.Add(new PreparationArmorAttributeSourceView(
                    instanceId, instance.Profile.Name, instance.Profile.PhysicalArmor, instance.Profile.MagicArmor));
            }
        }

        var defense = ArmorComposition.Evaluate(
            equipped,
            effectiveRole.PhysicalArmor,
            effectiveRole.MagicArmor,
            effectiveRole.ChannelResistanceBasisPoints);
        var channelSources = DamageChannelRules.All.Select(channel =>
        {
            var sources = equipped
                .Where(item => item.Armor.Profile.ChannelResistances?.Any(entry =>
                    entry.Channel == channel && entry.BonusBasisPoints != 0) == true)
                .Select(item => item.Armor.Id.Value)
                .ToArray();
            return new PreparationChannelResistanceView(
                channel,
                defense.ChannelResistanceBasisPoints[(int)channel],
                sources);
        }).ToArray();

        var resourceWorld = effectiveRole.World;
        var resourceJarStocks = characterProfile.ResourceWorld?.JarStocks?
            .Select(stock => new PreparationResourceJarStockView(stock.ShapeId, stock.Liquid.ToString(), stock.Count))
            .ToArray() ?? [];
        var installedSkills = selection.CharacterSkillInstanceIds
            .Concat(selection.CurrentWeaponSkillInstanceIds)
            .Concat(selection.ReserveWeaponSkillInstanceIds)
            .Select(id => id.Value)
            .ToArray();
        var skillViews = BuildSkillInstanceViews(GetOrCreateSkillLibrary(seatIndex, characterId))
            .ToDictionary(skill => skill.InstanceId, StringComparer.Ordinal);
        var installedSkillSources = new List<PreparationInstalledSkillSourceView>();
        AddInstalledSkillSources("角色技能槽", selection.CharacterSkillInstanceIds);
        AddInstalledSkillSources("当前武器技能槽", selection.CurrentWeaponSkillInstanceIds);
        AddInstalledSkillSources("备用武器技能槽", selection.ReserveWeaponSkillInstanceIds);

        void AddInstalledSkillSources(string slot, IReadOnlyList<SkillInstanceId> ids)
        {
            foreach (var id in ids)
            {
                if (!skillViews.TryGetValue(id.Value, out var skillView))
                    throw new InvalidOperationException($"Installed skill instance '{id.Value}' is missing from the seat inventory.");
                installedSkillSources.Add(new PreparationInstalledSkillSourceView(slot, skillView));
            }
        }

        return new PreparationEffectiveAttributesView(
            characterId,
            effectiveRole.MaxHp,
            effectiveRole.BaseTick,
            weaponTickModifier,
            checked(effectiveRole.BaseTick + weaponTickModifier),
            effectiveRole.PhysicalAttack,
            effectiveRole.MagicAttack,
            resourceWorld?.Shape.Value,
            resourceWorld?.Liquid.ToString(),
            resourceWorld?.ResourceZoneInitialCapacity,
            currentWeaponView,
            defense.PhysicalArmor,
            defense.MagicArmor,
            armorSources,
            channelSources,
            installedSkills,
            resourceJarStocks,
            role,
            characterProfile,
            weaponProfileSources,
            armorProfileSources,
            installedSkillSources);
    }

    private IReadOnlyList<PreparationSkillInstanceView> BuildSkillInstanceViews(SkillLibrary library)
    {
        return library.Instances
            .Select(instance =>
            {
                var definition = _skills[instance.DefinitionId];
                var orders = instance.Orders
                    .Select(order =>
                    {
                        var total = order.TotalJars;
                        var tier = SkillPowerTierResolver.ResolveForResourceDemand(definition, total);
                        return new PreparationSkillOrderView(
                            order.Id,
                            order.Requirements,
                            order.Enabled,
                            total,
                            tier?.Level ?? 0,
                            tier);
                    })
                    .ToArray();
                return new PreparationSkillInstanceView(
                    instance.Id.Value,
                    instance.DefinitionId,
                    definition.Name,
                    instance.Kind,
                    definition,
                    orders);
            })
            .ToArray();
    }

    private IReadOnlyList<PreparationRevealedSlotView> BuildRevealedSlots()
    {
        var slots = new List<PreparationRevealedSlotView>(_seatCapacity[0] + _seatCapacity[1]);
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
            for (var slotIndex = 0; slotIndex < _seatCapacity[seatIndex]; slotIndex++)
            {
                if (_deployments[seatIndex][slotIndex] is not { } characterInstanceId)
                {
                    continue;
                }

                var selection = _compositions[seatIndex][characterInstanceId];
                slots.Add(new PreparationRevealedSlotView(
                    _seatUnitOffset[seatIndex] + slotIndex + 1,
                    slotIndex,
                    side,
                    _positions[seatIndex][slotIndex]
                        ?? throw new InvalidOperationException("A revealed character has no battlefield position."),
                    selection.RoleId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId ?? string.Empty,
                    selection.CurrentWeaponId is null ? string.Empty : _weapons[selection.CurrentWeaponId].Name,
                    selection.CharacterInstanceId));
            }
        }

        return slots;
    }
}
