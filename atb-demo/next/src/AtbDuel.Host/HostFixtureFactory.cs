using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Builds the fixed regression fixture (3v3 PvE/hot-seat) without touching the normal
/// preparation pipeline. It still uses the real skill-instance + order-instance compile shape:
/// each unit owns one character skill and one current-weapon skill, each carrying its own order.
/// </summary>
internal static class HostFixtureFactory
{
    private static readonly ShapeId Wood = new("wood");

    public static AuthoritySession BuildSession(HostContentRuntime content, ulong seed, bool hotSeat, Func<string> nextIntentId)
    {
        var skills = content.Document.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        var instances = new List<SkillInstance>();
        var units = new List<AuthorityUnitSetup>();

        for (var unitId = 1; unitId <= 6; unitId++)
        {
            var side = unitId <= 3 ? PlayerSide.Player0 : PlayerSide.Player1;
            var cell = unitId;
            var baseTick = unitId switch { 1 => 2, 2 => 4, 3 => 6, 4 => 3, 5 => 5, 6 => 7, _ => 2 };
            var characterSkillId = new SkillInstanceId($"unit:{unitId}/skill:character");
            var weaponSkillId = new SkillInstanceId($"unit:{unitId}/skill:weapon");
            var characterOrderId = $"order-char-{unitId}";
            var weaponOrderId = $"order-wpn-{unitId}";
            instances.Add(new SkillInstance(
                characterSkillId,
                "sk_role_axe",
                SkillKind.Character,
                [new SkillOrderInstance(characterOrderId, [new OrderRequirement(Wood, LiquidKind.Yin, 2)])]).Validate());
            instances.Add(new SkillInstance(
                weaponSkillId,
                "sk_axe",
                SkillKind.Weapon,
                [new SkillOrderInstance(weaponOrderId, [new OrderRequirement(Wood, LiquidKind.Yin, 2)])]).Validate());

            var unit = UnitSetup(unitId, side, cell, baseTick, maxHp: 6, name: $"侠客{unitId}");
            units.Add(unit with
            {
                CharacterSkillInstanceIds = [characterSkillId],
                CurrentWeaponSkillInstanceIds = [weaponSkillId],
                ReserveWeaponSkillInstanceIds = [],
            });
        }

        var setup = new AuthoritySetup
        {
            Seed = seed,
            Skills = skills,
            SkillInventory = new SkillLibrary(instances),
            Units = units,
        };
        var instanceById = instances.ToDictionary(item => item.Id, item => item);
        var session = AuthoritySession.Create(setup);
        foreach (var unit in setup.Units)
        {
            InstallStarterModules(session, unit, instanceById);
        }

        session.BindController(PlayerSide.Player0, new LocalHumanController("local-p0"));
        session.BindController(
            PlayerSide.Player1,
            hotSeat
                ? new LocalHumanController("local-p1")
                : new BaselineAiController("pve-ai-p1"));

        var begin = session.SubmitIntent(PlayerSide.Player0, new IntentEnvelope
        {
            IntentId = nextIntentId(),
            ApiVersion = AtbDuelApi.Version,
            Kind = IntentKind.BeginBattle,
            ExpectedRevision = session.Revision,
            PlayerSlot = PlayerSide.Player0,
        });
        if (!begin.Accepted)
        {
            session.Dispose();
            throw new InvalidOperationException($"Host fixture could not begin battle: {begin.Reject}/{begin.ActionReject?.Code}");
        }

        return session;
    }

    private static AuthorityUnitSetup UnitSetup(int unitId, PlayerSide side, int cell, int baseTick, int maxHp, string name)
    {
        var world = new RoleWorldConstructDefinition(
            Wood,
            LiquidKind.Yin,
            6,
            new ProducerModuleDefinition(
                $"producer-{unitId}",
                IntervalTicks: 2,
                OutputKind: ProducerOutputKind.EmptyJar,
                AmountPerCycle: 1,
                BufferCapacity: 2,
                Shape: Wood,
                Liquid: LiquidKind.Empty),
            new WorkbenchModuleDefinition(
                $"workbench-{unitId}",
                Slot: WorkbenchSlot.Main,
                JarCapacity: 6,
                LiquidCapacity: 6,
                MainShapes: [Wood],
                ExtraShapes: [],
                AcceptedLiquids: [LiquidKind.Yin, LiquidKind.Yang],
                StoredLiquidType: LiquidKind.Yin,
                StoredLiquidCount: 0));
        var role = new RoleCoreDefinition(
            $"role-host-{unitId}",
            name,
            MaxHp: maxHp,
            BaseTick: baseTick,
            WeaponCategories: ["blade"],
            World: world,
            Persona: $"Host 固定夹具角色：{name}",
            SkillSlotCapacity: 2);
        var domain = CharacterDomainSetup.ForRole(
            new CharacterDomainId(unitId),
            role,
            ShapeCatalog.Default,
            [LiquidKind.Yin, LiquidKind.Yang],
            resourceJarCapacity: 6,
            resourceLiquidCapacity: 6,
            initialResourceLiquid: LiquidKind.Yin,
            initialResourceLiquidCount: 0);
        return new AuthorityUnitSetup
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            Hp = maxHp,
            RoleInstanceId = new CharacterInstanceId($"character:fixture-{unitId}"),
            Weapons = WeaponComposition.Of(
                FixtureWeapon($"weapon:fixture-{unitId}-current", $"w-{unitId}-current", 2, -1, 6, 1),
                FixtureWeapon($"weapon:fixture-{unitId}-reserve", $"w-{unitId}-reserve", 3, 0, 6, 2)),
            Domain = domain,
        };
    }

    private static WeaponEquipment FixtureWeapon(
        string instanceId,
        string definitionId,
        int damage,
        int tickModifier,
        int range,
        int ordinal)
        => WeaponComposition.Slot(
            new WeaponInstanceId(instanceId),
            new WeaponDefinition(
                definitionId,
                definitionId,
                "blade",
                1,
                range,
                WeaponTargetMode.Single,
                tickModifier,
                [new WeaponDamageComponent(DamageChannel.Strike, damage)],
                SkillSlotCapacity: 2),
            ordinal);

    private static void InstallStarterModules(
        AuthoritySession session,
        AuthorityUnitSetup unit,
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> instanceById)
    {
        var unitId = unit.UnitId;
        var world = unit.Domain!.Role.World!;
        var producer = session.CreateProducer(unitId, world.Producer);
        RequireInstall(session.InstallModule(unitId, producer.Id.Value), "producer", unitId);

        var looseLiquid = session.CreateProducer(
            unitId,
            new ProducerModuleDefinition(
                $"producer-liquid-{unitId}",
                world.Producer.IntervalTicks,
                ProducerOutputKind.Liquid,
                world.Producer.AmountPerCycle,
                world.Producer.BufferCapacity,
                null,
                world.Liquid));
        RequireInstall(session.InstallModule(unitId, looseLiquid.Id.Value), "loose-liquid-producer", unitId);

        var workbench = session.CreateWorkbench(unitId, world.Workbench);
        RequireInstall(session.InstallModule(unitId, workbench.Id.Value), "workbench", unitId);

        foreach (var skillId in (unit.CharacterSkillInstanceIds ?? [])
                     .Concat(unit.CurrentWeaponSkillInstanceIds ?? [])
                     .Concat(unit.ReserveWeaponSkillInstanceIds ?? []))
        {
            var skill = instanceById[skillId];
            foreach (var order in skill.Orders)
            {
                var module = session.CreateOrder(
                    unitId,
                    new OrderModuleDefinition(
                        $"{skillId.Value}/order:{order.Id}",
                        OrderType.A,
                        order.Requirements));
                RequireInstall(session.InstallModule(unitId, module.Id.Value), "skill-order", unitId);
            }
        }
    }

    private static void RequireInstall(AuthorityChangeResult result, string kind, int unitId)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException(
                $"Host fixture could not install {kind} on unit {unitId}: {result.RejectCode}.");
        }
    }
}
