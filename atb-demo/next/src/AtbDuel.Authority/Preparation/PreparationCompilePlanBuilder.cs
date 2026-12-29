using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// 从已锁定的只读快照构造 Authority 单位装配与模块计划。
/// 不持有准备状态、不修改 Revision，也不执行会话创建；
/// 只有 PreparationSession 在编译成功后推进协议节点与 Revision。
/// </summary>
internal static class PreparationCompilePlanBuilder
{
    public static PreparationCompilePlan Build(PreparationCompileSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var seats = snapshot.Seats;
        var units = new List<AuthorityUnitSetup>(seats[0].Deployments.Count + seats[1].Deployments.Count);
        var modulePlans = new List<PreparationUnitModulePlan>();
            for (var seatIndex = 0; seatIndex < 2; seatIndex++)
            {
                var seat = snapshot.Seats[seatIndex];
                var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
                for (var slotIndex = 0; slotIndex < snapshot.SeatCapacity[seatIndex]; slotIndex++)
                {
                    if (seat.Deployments[slotIndex] is not { } characterInstanceId)
                    {
                        continue;
                    }

                    var selection = seat.Compositions[characterInstanceId];
                    var characterIndividualId = selection.CharacterInstanceId
                        ?? throw new InvalidOperationException("A deployed character composition is missing its persistent individual identity.");
                    var role = snapshot.Roles[selection.RoleId];
                    var characterProfile = seat.CharacterProfiles.GetValueOrDefault(characterIndividualId);
                    var effectiveRole = characterProfile?.ApplyTo(role) ?? role;
                    var initialJarStocks = characterProfile?.ResourceWorld?.JarStocks ?? [];
                    var unitId = snapshot.SeatUnitOffset[seatIndex] + slotIndex + 1;
                    var domainId = new CharacterDomainId(unitId);
                    var equippedArmors = new List<ArmorEquipment>();
                    if (selection.ArmorInstanceIds.Count > 0)
                    {
                        foreach (var armorInstanceId in selection.ArmorInstanceIds)
                        {
                            if (!seat.ArmorProfiles.TryGetValue(armorInstanceId, out var armorProfile))
                                throw new InvalidOperationException($"Armor instance '{armorInstanceId}' is missing from the seat inventory.");
                            var instance = new ArmorInstance(
                                new ArmorInstanceId(armorInstanceId),
                                armorProfile.Definition,
                                armorProfile.Profile);
                            equippedArmors.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equippedArmors.Count + 1), instance));
                        }
                    }
                    else
                    {
                        foreach (var armorId in selection.ArmorIds)
                        {
                            var armor = snapshot.Armors[armorId];
                            var instance = new ArmorInstance(
                                new ArmorInstanceId($"character:{selection.CharacterInstanceId}/armor:{armorId}"),
                                armor);
                            equippedArmors.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equippedArmors.Count + 1), instance));
                        }
                    }

                    var currentWeapon = selection.CurrentWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.CurrentWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:current:{selection.CurrentWeaponId}"),
                            snapshot.Weapons[selection.CurrentWeaponId],
                            1,
                            FindWeaponProfile(seat, selection.CurrentWeaponInstanceId));
                    var reserveWeapon = selection.ReserveWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.ReserveWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:reserve:{selection.ReserveWeaponId}"),
                            snapshot.Weapons[selection.ReserveWeaponId],
                            2,
                            FindWeaponProfile(seat, selection.ReserveWeaponInstanceId));

                    // 角色个体属性与武器个体属性均可由玩家编辑；编译边界必须拒绝
                    // 会把行动读条目标压成非正值的组合，避免进入内核后出现永远就绪的单位。
                    foreach (var modifier in new[]
                    {
                        FindWeaponProfile(seat, selection.CurrentWeaponInstanceId)?.TickModifier ?? 0,
                        FindWeaponProfile(seat, selection.ReserveWeaponInstanceId)?.TickModifier ?? 0,
                    })
                    {
                        if (effectiveRole.BaseTick + modifier <= 0)
                            throw new InvalidOperationException(
                                $"Character '{characterIndividualId}' with base tick {effectiveRole.BaseTick} cannot equip a weapon with tick modifier {modifier}.");
                    }

                    units.Add(new AuthorityUnitSetup
                    {
                        UnitId = unitId,
                        Side = side,
                        Cell = seat.Positions[slotIndex]
                            ?? throw new InvalidOperationException("A compiled character has no battlefield position."),
                        RoleInstanceId = new CharacterInstanceId($"character:{selection.CharacterInstanceId}"),
                        Weapons = WeaponComposition.Of(currentWeapon, reserveWeapon),
                        CharacterSkillInstanceIds = selection.CharacterSkillInstanceIds,
                        CurrentWeaponSkillInstanceIds = selection.CurrentWeaponSkillInstanceIds,
                        ReserveWeaponSkillInstanceIds = selection.ReserveWeaponSkillInstanceIds,
                        EquippedArmors = equippedArmors,
                        Role = effectiveRole,
                        Domain = effectiveRole.World is null
                            ? null
                            : CharacterDomainSetup.ForRole(
                                domainId,
                                effectiveRole,
                                snapshot.Content.Shapes,
                                resourceAcceptedLiquids: initialJarStocks
                                    .Where(stock => stock.Liquid is LiquidKind.Yin or LiquidKind.Yang)
                                    .Select(stock => stock.Liquid)
                                    .Append(effectiveRole.World.Liquid)
                                    .Distinct()
                                    .ToArray(),
                                initialJars: initialJarStocks
                                    .SelectMany(stock => Enumerable.Repeat(
                                        new CharacterInitialJar(new ShapeId(stock.ShapeId), stock.Liquid),
                                        stock.Count))
                                    .ToArray()),
                    });

                    var producers = new List<PreparationProducerModulePlan>();
                    var workbenches = new List<PreparationWorkbenchModulePlan>();
                    var orders = new List<PreparationOrderModulePlan>();
                    // 无资源域角色仍保留技能/订单配置，但不创建依赖资源域的运行时模块。
                    if (effectiveRole.World is not null)
                    {
                        producers.AddRange(selection.Producers
                            .OrderBy(item => item.Definition.DefinitionId, StringComparer.Ordinal)
                            .ThenBy(item => item.Key, StringComparer.Ordinal)
                            .Select(item => new PreparationProducerModulePlan(item.Definition, item.Enabled)));
                        workbenches.AddRange(selection.Workbenches
                            .OrderBy(item => item.Definition.Slot)
                            .ThenBy(item => item.Definition.DefinitionId, StringComparer.Ordinal)
                            .ThenBy(item => item.Key, StringComparer.Ordinal)
                            .Select(item => new PreparationWorkbenchModulePlan(item.Definition, item.Enabled)));

                        var inventory = seat.SkillInventory;
                        foreach (var skillInstanceId in selection.AllSkillIds
                            .Distinct()
                            .OrderBy(id => id.Value, StringComparer.Ordinal))
                        {
                            if (!inventory.TryGet(skillInstanceId, out var skillInstance))
                            {
                                throw new InvalidOperationException($"Installed skill instance '{skillInstanceId}' is missing from its owning character's skill library.");
                            }

                            foreach (var order in skillInstance.Orders.OrderBy(item => item.Id, StringComparer.Ordinal))
                            {
                                orders.Add(new PreparationOrderModulePlan(
                                    new OrderModuleDefinition(
                                        AuthoritySkillCatalog.OrderModuleKey(skillInstance.Id, order.Id),
                                        OrderType.A,
                                        order.Requirements),
                                    order.Enabled));
                            }
                        }
                    }

                    modulePlans.Add(new PreparationUnitModulePlan(
                        unitId,
                        producers,
                        workbenches,
                        orders));
                }
            }

            var setup = new AuthoritySetup
            {
                Seed = snapshot.Seed,
                Units = units,
                BackendFactory = snapshot.BackendFactory,
                Battlefield = snapshot.Battlefield,
                PhaseGraph = snapshot.PhaseGraph,
                Tempo = snapshot.Tempo,
                Visibility = snapshot.Visibility,
                RuleSet = snapshot.RuleSet,
                OrderSchedulerBudget = snapshot.Content.Ruleset.OrderSchedulerBudget,
                Skills = snapshot.Skills,
                SkillInventory = new SkillLibrary(snapshot.SkillInventories
                    .SelectMany(inventory => inventory.Instances)
                    .OrderBy(instance => instance.Id.Value, StringComparer.Ordinal)),
            };
        return new PreparationCompilePlan(setup, modulePlans);
    }

    private static WeaponInstanceProfile? FindWeaponProfile(
        PreparationCompileSeatSnapshot seat,
        string? weaponInstanceId)
        => weaponInstanceId is not null
            && seat.WeaponProfiles.TryGetValue(weaponInstanceId, out var profile)
                ? profile
                : null;
}
