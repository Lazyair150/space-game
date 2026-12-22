using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// Builds the fixed regression fixture (3v3 PvE/hot-seat) without touching the normal
/// preparation pipeline. Kept separate from the runtime host so fixture composition values
/// cannot leak into the default roster path.
/// </summary>
internal static class HostFixtureFactory
{
    private static readonly ShapeId Wood = new("wood");

    public static AuthoritySession BuildSession(HostContentRuntime content, ulong seed, bool hotSeat, Func<string> nextIntentId)
    {
        var setup = new AuthoritySetup
        {
            Seed = seed,
            Skills = content.Document.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
            Units =
            [
                UnitSetup(1, PlayerSide.Player0, cell: 1, baseTick: 2, maxHp: 6, name: "青衫客"),
                UnitSetup(2, PlayerSide.Player0, cell: 2, baseTick: 4, maxHp: 6, name: "白袍客"),
                UnitSetup(3, PlayerSide.Player0, cell: 3, baseTick: 6, maxHp: 6, name: "赤霞客"),
                UnitSetup(4, PlayerSide.Player1, cell: 4, baseTick: 3, maxHp: 6, name: "玄衣客"),
                UnitSetup(5, PlayerSide.Player1, cell: 5, baseTick: 5, maxHp: 6, name: "墨袍客"),
                UnitSetup(6, PlayerSide.Player1, cell: 6, baseTick: 7, maxHp: 6, name: "霜刃客"),
            ],
        };
        var session = AuthoritySession.Create(setup);
        foreach (var unit in setup.Units)
        {
            InstallStarterModules(session, unit.UnitId, unit.Domain.Role.World);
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

    /// <summary>
    /// Fixture-only scenario values (NOT balance values; DG5 is deferred). Both sides share the
    /// same structure so that PvE and PvP differ only by controller, never by rules. The range
    /// covers the six-cell fixture so a human unit can finish a front-line survivor; the
    /// baseline AI intentionally remains the minimal nearest-adjacent controller.
    /// </summary>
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
                StoredLiquidCount: 0),
            new OrderModuleDefinition(
                $"order-{unitId}",
                OrderType.A,
                [new OrderRequirement(Wood, LiquidKind.Yin, 2)],
                Difficulty: 5));
        var role = new RoleCoreDefinition(
            $"role-host-{unitId}",
            name,
            MaxHp: maxHp,
            BaseTick: baseTick,
            WeaponCategories: ["blade"],
            World: world,
            Persona: $"Host 固定夹具角色：{name}",
            DefaultSkillIds: ["sk_role_axe"],
            DefaultSkillOrderPlans:
            [
                new SkillOrderPlanGrantDefinition(
                    "sk_role_axe",
                    $"role-host-{unitId}-axe-plan",
                    $"order-{unitId}",
                    Difficulty: 5),
            ]);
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
            BaseTick = baseTick,
            MaxHp = maxHp,
            Hp = maxHp,
            CurrentWeapon = new DuelWeaponDefinition(
                $"w-{unitId}-current",
                "blade",
                TickModifier: -1,
                DamagePerHit: 2,
                HitCount: 1,
                Range: 6),
            ReserveWeapon = new DuelWeaponDefinition(
                $"w-{unitId}-reserve",
                "blade",
                TickModifier: 0,
                DamagePerHit: 3,
                HitCount: 1,
                Range: 6),
            Domain = domain,
        };
    }

    private static void InstallStarterModules(AuthoritySession session, int unitId, RoleWorldConstructDefinition world)
    {
        var producer = session.CreateProducer(unitId, world.Producer);
        RequireInstall(session.InstallModule(unitId, producer.Id.Value), "producer", unitId);

        // The built-in single-player fixture follows the same default loadout as content roles:
        // one empty-jar producer plus one loose-liquid producer with the same cadence.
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

        var order = session.CreateOrder(unitId, world.Order);
        RequireInstall(session.InstallModule(unitId, order.Id.Value), "order", unitId);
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
