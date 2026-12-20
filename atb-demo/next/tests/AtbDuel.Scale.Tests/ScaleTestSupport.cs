using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Scale.Tests;

internal static class ScaleFixtures
{
    public static readonly ShapeId Wood = new("wood");
    public const string OrderSkillId = "scale-order-skill";
    public static readonly SkillDefinition OrderSkill = new(
        OrderSkillId,
        "Scale order skill",
        "scale",
        SkillEffect.Heal,
        SkillTargetSide.Ally,
        WeaponTargetMode.Group,
        Range: 99,
        Value: 1,
        MaxTargets: 6,
        AllowSelf: true);

    public static RoleCoreDefinition Role(int baseTick = 2, int maxHp = 20, int capacity = 6)
        => new(
            "role-scale",
            "Scale role",
            maxHp,
            baseTick,
            ["blade"],
            new RoleWorldConstructDefinition(
                Wood,
                LiquidKind.Yin,
                capacity,
                new ProducerModuleDefinition("prod-scale", 2, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin),
                new WorkbenchModuleDefinition("wb-scale", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0),
                new OrderModuleDefinition("order-scale", OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)])),
            "Scale role persona");

    public static CharacterDomainSetup Domain(
        int unitId,
        int baseTick = 2,
        int maxHp = 20,
        int capacity = 6,
        int initialLiquidCount = 1)
        => CharacterDomainSetup.ForRole(
            new CharacterDomainId(unitId),
            Role(baseTick, maxHp, capacity),
            ShapeCatalog.Default,
            [LiquidKind.Yin, LiquidKind.Yang],
            capacity,
            capacity,
            LiquidKind.Yin,
            initialLiquidCount);

    public static AuthorityUnitSetup Unit(
        int unitId,
        PlayerSide side,
        int cell,
        int baseTick = 2,
        int maxHp = 20,
        int capacity = 6,
        int damage = 2)
        => new()
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            BaseTick = baseTick,
            MaxHp = maxHp,
            CurrentWeapon = new DuelWeaponDefinition(
                $"scale-w-{side}-{unitId}-current",
                "blade",
                0,
                damage,
                Range: 1),
            ReserveWeapon = new DuelWeaponDefinition(
                $"scale-w-{side}-{unitId}-reserve",
                "blade",
                -1,
                damage + 1,
                Range: 1),
            Domain = Domain(unitId, baseTick, maxHp, capacity),
        };

    public static AuthoritySession CreateSixUnitSession(ulong seed, bool withOrders = false)
    {
        var units = new List<AuthorityUnitSetup>();
        for (var i = 0; i < 3; i++)
        {
            units.Add(Unit(i + 1, PlayerSide.Player0, i + 1, baseTick: 2, maxHp: 20));
            units.Add(Unit(i + 4, PlayerSide.Player1, i + 4, baseTick: 3, maxHp: 20));
        }

        var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = seed,
            Units = units,
            Skills = new Dictionary<string, SkillDefinition> { [OrderSkillId] = OrderSkill },
        });
        session.BindController(PlayerSide.Player0, new LocalHumanController());
        session.BindController(PlayerSide.Player1, new LocalHumanController("scale-local-p1"));
        foreach (var unit in units)
        {
            var producer = session.CreateProducer(unit.UnitId, ProducerDef());
            session.InstallModule(unit.UnitId, producer.Id.Value);
            if (!withOrders)
            {
                continue;
            }

            var workbench = session.CreateWorkbench(unit.UnitId, WorkbenchDef());
            session.InstallModule(unit.UnitId, workbench.Id.Value);
            var order = session.CreateOrder(unit.UnitId, OrderDef());
            session.InstallModule(unit.UnitId, order.Id.Value);
        }

        return session;
    }

    public static ProducerModuleDefinition ProducerDef(string id = "scale-producer")
        => new(id, 1, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin);

    public static WorkbenchModuleDefinition WorkbenchDef(string id = "scale-workbench")
        => new(id, WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0);

    public static OrderModuleDefinition OrderDef(string id = "scale-order")
        => new(id, OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)], Difficulty: 1, OrderSkillId);

    public static IntentEnvelope Intent(
        AuthoritySession session,
        PlayerSide seat,
        IntentKind kind,
        string intentId,
        ActionPlan? plan = null)
        => new()
        {
            IntentId = intentId,
            ApiVersion = AtbDuelApi.Version,
            Kind = kind,
            ExpectedRevision = session.Revision,
            PlayerSlot = seat,
            Plan = plan,
        };

    public static IntentEnvelope PlanIntent(
        AuthoritySession session,
        PlayerSide seat,
        string intentId,
        ActionPlanStep[]? steps = null)
        => Intent(session, seat, IntentKind.SubmitPlan, intentId, new ActionPlan { Steps = steps ?? [] });

    /// <summary>Passes every action window and advances ticks until the target tick count is reached.</summary>
    public static int DriveTicks(AuthoritySession session, int targetTicks, ref int intentCounter)
    {
        var ticks = 0;
        var guard = 0;
        while (ticks < targetTicks && guard++ < targetTicks * 8 + 64)
        {
            if (session.Status is AuthoritySessionStatus.Completed or AuthoritySessionStatus.Closed)
            {
                break;
            }

            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.First(u => u.UnitId == pending).Side;
                var ack = session.SubmitIntent(
                    seat,
                    PlanIntent(session, seat, $"scale-pass-{++intentCounter}"));
                if (!ack.Accepted)
                {
                    throw new InvalidOperationException($"{seat} pass rejected: {ack.Reject}/{ack.ActionReject?.Code}");
                }
            }
            else
            {
                var ack = session.SubmitIntent(
                    PlayerSide.Player0,
                    Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, $"scale-tick-{++intentCounter}"));
                if (!ack.Accepted)
                {
                    throw new InvalidOperationException($"advance rejected: {ack.Reject}");
                }

                ticks++;
            }
        }

        return ticks;
    }
}
