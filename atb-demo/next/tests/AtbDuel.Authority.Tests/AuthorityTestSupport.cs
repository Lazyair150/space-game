using System.Text.Json;
using System.Threading;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Authority.Tests;

internal static class AuthorityFixtures
{
    public static PreparationSession CreatePreparation(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition? battlefield = null,
        PreparationProtocolDefinition? protocol = null,
        PhaseGraphDefinition? phaseGraph = null,
        TempoDefinition? tempo = null,
        VisibilityDefinition? visibility = null,
        RuleSetDefinition? ruleSet = null)
        => PreparationSession.Create(
            content, seed, battlefield, protocol, phaseGraph, tempo, visibility, ruleSet,
            V3DomainBackendFactory.Default);

    public static AuthoritySession CreateSession(AuthoritySetup setup)
        => AuthoritySession.Create(setup with
        {
            BackendFactory = setup.BackendFactory ?? V3DomainBackendFactory.Default,
        });

    public static readonly ShapeId Wood = new("wood");
    public const string TestSkillId = "sk_test";
    public static readonly SkillDefinition TestSkill = new(
        TestSkillId,
        "Test skill",
        "test",
        SkillKind.Weapon,
        null,
        [
            new SkillPowerTierDefinition(1, 2, 2, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(2, 4, 4, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
            new SkillPowerTierDefinition(3, 6, 6, 1, 1, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false),
        ]);
    public const string CharacterTestSkillId = "sk_character_test";
    public static readonly SkillDefinition CharacterTestSkill = TestSkill with
    {
        Id = CharacterTestSkillId,
        Kind = SkillKind.Character,
    };
    private static int _intentCounter;

    public static string NextIntentId(string prefix = "intent")
        => $"{prefix}-{Interlocked.Increment(ref _intentCounter)}";

    public static RoleCoreDefinition Role(int baseTick = 2, int maxHp = 10, int capacity = 4, string id = "role-r4")
        => new(
            id,
            "R4 role",
            maxHp,
            baseTick,
            ["blade"],
            new RoleWorldConstructDefinition(
                Wood,
                LiquidKind.Yin,
                capacity,
                new ProducerModuleDefinition("prod-r4", 2, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin),
                new WorkbenchModuleDefinition("wb-r4", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0)),
            "R4 role persona");

    public static CharacterDomainSetup Domain(
        int unitId,
        int baseTick = 2,
        int maxHp = 10,
        int capacity = 4,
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

    public static WeaponEquipment Weapon(
        string instanceId,
        string definitionId,
        int damage = 2,
        int tickModifier = 0,
        int range = 1,
        int hitCount = 1,
        WeaponTargetMode targetMode = WeaponTargetMode.Single,
        WeaponAttackKind attackKind = WeaponAttackKind.Physical,
        IReadOnlyList<WeaponDamageComponent>? damagePanel = null,
        int physicalCoefficientBasisPoints = 500,
        int magicCoefficientBasisPoints = 0)
        => WeaponComposition.Slot(
            new WeaponInstanceId(instanceId),
            new WeaponDefinition(
                definitionId,
                definitionId,
                "blade",
                hitCount,
                range,
                targetMode,
                tickModifier,
                damagePanel ?? [new WeaponDamageComponent(DamageChannel.Strike, damage)],
                attackKind,
                physicalCoefficientBasisPoints,
                magicCoefficientBasisPoints,
                SkillSlotCapacity: 2));

    public static AuthorityUnitSetup Unit(
        int unitId,
        PlayerSide side,
        int cell,
        int baseTick = 2,
        int maxHp = 10,
        string? currentWeaponId = null,
        string? reserveWeaponId = null,
        WeaponDefinition? current = null,
        WeaponDefinition? reserve = null,
        CharacterDomainSetup? domain = null,
        Func<IOrderLifecyclePolicy>? lifecycleFactory = null)
    {
        var tag = side == PlayerSide.Player0 ? "p0" : "p1";
        var currentDefinition = current ?? new WeaponDefinition(
            currentWeaponId ?? $"w-{tag}-{unitId}-current",
            currentWeaponId ?? $"w-{tag}-{unitId}-current",
            "blade",
            1,
            1,
            WeaponTargetMode.Single,
            0,
            [new WeaponDamageComponent(DamageChannel.Strike, 2)],
            SkillSlotCapacity: 2);
        var reserveDefinition = reserve ?? new WeaponDefinition(
            reserveWeaponId ?? $"w-{tag}-{unitId}-reserve",
            reserveWeaponId ?? $"w-{tag}-{unitId}-reserve",
            "blade",
            1,
            1,
            WeaponTargetMode.Single,
            -1,
            [new WeaponDamageComponent(DamageChannel.Strike, 3)],
            SkillSlotCapacity: 2);
        return new AuthorityUnitSetup
        {
            UnitId = unitId,
            Side = side,
            Cell = cell,
            Weapons = WeaponComposition.Of(
                WeaponComposition.Slot(new WeaponInstanceId($"weapon-{tag}-{unitId}-current"), currentDefinition, 1),
                WeaponComposition.Slot(new WeaponInstanceId($"weapon-{tag}-{unitId}-reserve"), reserveDefinition, 2)),
            Domain = domain ?? Domain(unitId, baseTick, maxHp),
            LifecycleFactory = lifecycleFactory,
        };
    }

    public static AuthoritySession NewSession(ulong seed = 7, params AuthorityUnitSetup[] units)
    {
        var list = units.Length > 0
            ? units
            : [
                Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 4),
                Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4),
            ];
        return CreateSession(new AuthoritySetup
        {
            Seed = seed,
            Units = list,
            Skills = new Dictionary<string, SkillDefinition>
            {
                [TestSkillId] = TestSkill,
                [CharacterTestSkillId] = CharacterTestSkill,
            },
        });
    }

    public static AuthoritySession BindBoth(AuthoritySession session)
        => session.BindController(PlayerSide.Player0, new LocalHumanController())
            .BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));

    public static IntentEnvelope Intent(
        AuthoritySession session,
        PlayerSide seat,
        IntentKind kind,
        string? id = null,
        ActionPlan? plan = null,
        int? unitId = null,
        int? newTarget = null,
        long? expectedRevision = null,
        string? apiVersion = null)
        => new()
        {
            IntentId = id ?? NextIntentId(kind.ToString().ToLowerInvariant()),
            ApiVersion = apiVersion ?? AtbDuelApi.Version,
            Kind = kind,
            ExpectedRevision = expectedRevision ?? session.Revision,
            PlayerSlot = seat,
            Plan = plan,
            UnitId = unitId,
            NewTarget = newTarget,
        };

    public static IntentEnvelope PlanIntent(
        AuthoritySession session,
        PlayerSide seat,
        ActionPlanStep[] steps,
        string? id = null)
        => Intent(session, seat, IntentKind.SubmitPlan, id, new ActionPlan { Steps = steps });

    public static OrderModuleDefinition OrderDef(string id = "order-secret")
        => new(id, OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);

    public static ProducerModuleDefinition ProducerDef(string id = "producer-secret")
        => new(id, 1, ProducerOutputKind.Jar, 1, 1, Wood, LiquidKind.Yin);

    public static WorkbenchModuleDefinition WorkbenchDef(string id = "workbench-secret")
        => new(id, WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0);

    public static OrderModuleInstance InstallOrder(AuthoritySession session, int unitId, string id = "order-secret")
    {
        var module = session.CreateOrder(unitId, OrderDef(id));
        Assert.True(session.InstallModule(unitId, module.Id.Value).Accepted);
        return module;
    }

    public static ProducerModuleInstance InstallProducer(AuthoritySession session, int unitId, string id = "producer-secret")
    {
        var module = session.CreateProducer(unitId, ProducerDef(id));
        Assert.True(session.InstallModule(unitId, module.Id.Value).Accepted);
        return module;
    }

    public static WorkbenchModuleInstance InstallWorkbench(AuthoritySession session, int unitId, string id = "workbench-secret")
    {
        var module = session.CreateWorkbench(unitId, WorkbenchDef(id));
        Assert.True(session.InstallModule(unitId, module.Id.Value).Accepted);
        return module;
    }

    public static void Begin(AuthoritySession session, string id = "start")
    {
        var ack = session.SubmitIntent(PlayerSide.Player0, Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, id));
        Assert.True(ack.Accepted, ack.Reject?.ToString());
    }

    public static void Advance(AuthoritySession session, PlayerSide seat = PlayerSide.Player0)
    {
        var ack = session.SubmitIntent(seat, Intent(session, seat, IntentKind.AdvanceTick));
        Assert.True(ack.Accepted, ack.Reject?.ToString());
    }

    public static string Json(object? value) => JsonSerializer.Serialize(value);
}

/// <summary>Deterministic projection-driven strategy used by scripted/remote/hotseat tests.</summary>
internal sealed class ScriptedDriver
{
    private readonly string _prefix;
    private int _counter;

    public ScriptedDriver(string prefix)
    {
        _prefix = prefix;
    }

    public IntentEnvelope? Decide(ControllerDecisionContext context)
    {
        var view = context.Projection;
        if (view.Status is AuthoritySessionStatus.Completed or AuthoritySessionStatus.Closed or AuthoritySessionStatus.Paused)
        {
            return null;
        }

        var battle = view.Battle;
        var intentId = $"{_prefix}-{++_counter}";
        if (battle.PendingUnitId is int pending)
        {
            var unit = battle.Units.FirstOrDefault(u => u.UnitId == pending);
            if (unit is null || unit.Side != context.Seat)
            {
                return null;
            }

            var enemy = battle.Units
                .Where(u => u.Side != context.Seat && !u.Dead && Math.Abs(u.Cell - unit.Cell) <= 1)
                .OrderBy(u => Math.Abs(u.Cell - unit.Cell))
                .ThenBy(u => u.UnitId)
                .FirstOrDefault();
            var steps = enemy is null
                ? Array.Empty<ActionPlanStep>()
                : (ActionPlanStep[])[new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = enemy.UnitId }];
            return new IntentEnvelope
            {
                IntentId = intentId,
                ApiVersion = AtbDuelApi.Version,
                Kind = IntentKind.SubmitPlan,
                ExpectedRevision = battle.Revision,
                PlayerSlot = context.Seat,
                Plan = new ActionPlan { Steps = steps },
            };
        }

        if (view.Status != AuthoritySessionStatus.Active)
        {
            return null;
        }

        return new IntentEnvelope
        {
            IntentId = intentId,
            ApiVersion = AtbDuelApi.Version,
            Kind = IntentKind.AdvanceTick,
            ExpectedRevision = battle.Revision,
            PlayerSlot = context.Seat,
        };
    }
}

internal static class AuthorityPlay
{
    public static void PlayUntilCompleted(AuthoritySession session, int maxSteps = 300)
    {
        for (var step = 0; step < maxSteps; step++)
        {
            if (session.Status is AuthoritySessionStatus.Completed or AuthoritySessionStatus.Closed)
            {
                return;
            }

            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var unit = spectator.Battle.Units.First(u => u.UnitId == pending);
                var invocation = session.InvokeController(unit.Side);
                Assert.NotNull(invocation.Ack);
                Assert.True(invocation.Ack!.Accepted, $"{unit.Side}: {invocation.Ack.Reject}/{invocation.Ack.ActionReject?.Code}");
            }
            else
            {
                var invocation = session.InvokeController(PlayerSide.Player0);
                Assert.NotNull(invocation.Ack);
                Assert.True(invocation.Ack!.Accepted, $"advance: {invocation.Ack.Reject}");
            }
        }

        Assert.Fail($"Session did not complete within {maxSteps} controller steps (status={session.Status}, tick={session.GetView(ViewerScope.Spectator).Battle.WorldTick}).");
    }
}
