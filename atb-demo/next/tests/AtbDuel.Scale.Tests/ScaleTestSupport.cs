using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;

namespace AtbDuel.Scale.Tests;

internal static class ScaleFixtures
{
    public static readonly ShapeId Wood = new("wood");
    public const string OrderSkillId = "scale-order-skill";
    public const string OrderSkillInstanceId = "scale-skill-instance";
    private static SkillPowerTierDefinition Tier(int level, int minimumTotalJars, int value) => new(
        level,
        minimumTotalJars,
        value,
        MaxTargets: 6,
        Range: 99,
        SkillEffect.Heal,
        SkillTargetSide.Ally,
        WeaponTargetMode.Group,
        AllowSelf: true);

    public static readonly SkillDefinition OrderSkill = new(
        OrderSkillId,
        "Scale order skill",
        "scale",
        SkillKind.Character,
        "Three-tier healing skill used by scale probes.",
        [Tier(1, 1, 1), Tier(2, 3, 2), Tier(3, 6, 3)]);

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
                new WorkbenchModuleDefinition("wb-scale", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0)),
            "Scale role persona",
            SkillSlotCapacity: 2);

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
    {
        return new AuthorityUnitSetup
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            Weapons = WeaponComposition.Of(
                ScaleWeapon($"weapon:scale-{side}-{unitId}-current", $"scale-w-{side}-{unitId}-current", damage, 0, 1),
                ScaleWeapon($"weapon:scale-{side}-{unitId}-reserve", $"scale-w-{side}-{unitId}-reserve", damage + 1, -1, 2)),
            Domain = Domain(unitId, baseTick, maxHp, capacity),
            CharacterSkillInstanceIds = [new SkillInstanceId($"scale-skill-{unitId}")],
        };
    }

    private static WeaponEquipment ScaleWeapon(string instanceId, string definitionId, int damage, int tickModifier, int ordinal)
        => WeaponComposition.Slot(
            new WeaponInstanceId(instanceId),
            new WeaponDefinition(
                definitionId,
                definitionId,
                "blade",
                1,
                1,
                WeaponTargetMode.Single,
                tickModifier,
                [new WeaponDamageComponent(DamageChannel.Strike, damage)],
                SkillSlotCapacity: 2),
            ordinal);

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
            SkillInventory = new SkillLibrary(units.Select(unit =>
                OrderSkillInstance(unit.UnitId, $"scale-order-{unit.UnitId}"))),
            BackendFactory = V3DomainBackendFactory.Default,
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
            var order = session.CreateOrder(unit.UnitId, OrderDef($"scale-order-{unit.UnitId}", SkillInstanceIdFor(unit.UnitId)));
            session.InstallModule(unit.UnitId, order.Id.Value);
        }

        return session;
    }

    public static ProducerModuleDefinition ProducerDef(string id = "scale-producer")
        => new(id, 1, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin);

    public static WorkbenchModuleDefinition WorkbenchDef(string id = "scale-workbench")
        => new(id, WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0);

    public static string SkillInstanceIdFor(int unitId) => $"scale-skill-{unitId}";

    public static SkillInstance OrderSkillInstance(int unitId, string orderInstanceId)
        => new SkillInstance(
            new SkillInstanceId(SkillInstanceIdFor(unitId)),
            OrderSkillId,
            SkillKind.Character,
            [new SkillOrderInstance(orderInstanceId, [new OrderRequirement(Wood, LiquidKind.Yin, 1)])]).Validate();

    public static OrderModuleDefinition OrderDef(string orderInstanceId, string? skillInstanceId = null)
        => new(
            $"{skillInstanceId ?? OrderSkillInstanceId}/order:{orderInstanceId}",
            OrderType.A,
            [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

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
