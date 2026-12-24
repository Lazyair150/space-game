using AtbDuel.Characters;
using AtbDuel.Kernel;
using AtbDuel.V3Integration;
using KernelReadiness = AtbDuel.Kernel.OrderActionReadiness;

namespace AtbDuel.Integration.Tests;

/// <summary>One unit's complete setup: kernel seed + character domain + backend factory.</summary>
internal sealed record IntegratedUnitPlan(
    UnitSeed Seed,
    CharacterDomainSetup DomainSetup,
    ICharacterDomainBackendFactory BackendFactory,
    IOrderLifecyclePolicy? Lifecycle = null);

internal static class IntegrationFixtures
{
    public const string RoleId = "role-integration";
    public const int DefaultOrderBudget = 64;

    public static readonly ShapeId Wood = new("wood");
    public const string OrderSkillId = "skill-integration";
    public const string OrderSkillInstanceId = "skill-instance-integration";

    private static SkillPowerTierDefinition Tier(int level, int minimumTotalJars, int value) => new(
        level,
        minimumTotalJars,
        value,
        MaxTargets: 1,
        Range: 8,
        SkillEffect.Damage,
        SkillTargetSide.Enemy,
        WeaponTargetMode.Group,
        AllowSelf: false);

    /// <summary>
    /// A neutral Group skill with three explicit Jar-threshold tiers; target-shaped
    /// Single/Group/Heal orders and real content bindings are covered by the Authority and
    /// content suites.
    /// </summary>
    public static readonly SkillDefinition OrderSkill = new(
        OrderSkillId,
        "Integration order skill",
        "integration",
        SkillKind.Weapon,
        "Three-tier damage skill used by the headless integration harness.",
        [Tier(1, 1, 1), Tier(2, 3, 2), Tier(3, 6, 3)]);

    public static readonly SkillProfile OrderSkillProfile = new(
        "integration",
        TargetSide.Enemy,
        Range: 8,
        TargetMode.Group,
        EffectKind.Damage,
        Value: 1,
        MaxTargets: 1,
        AllowSelf: false,
        SourceSkillId: OrderSkillId,
        DisplayName: OrderSkill.Name,
        SkillInstanceId: OrderSkillInstanceId);

    public static RoleCoreDefinition Role(int baseTick = 2, int maxHp = 10, int capacity = 4)
        => new(
            RoleId,
            "集成测试角色",
            maxHp,
            baseTick,
            ["blade"],
            new RoleWorldConstructDefinition(
                Wood,
                LiquidKind.Yin,
                capacity,
                new ProducerModuleDefinition("prod-integration", 2, ProducerOutputKind.Jar, 1, 2, Wood, LiquidKind.Yin),
                new WorkbenchModuleDefinition("wb-integration", WorkbenchSlot.Main, 6, 6, [Wood], [], [LiquidKind.Yin, LiquidKind.Yang], LiquidKind.Yin, 0)),
            "集成测试角色牌",
            SkillSlotCapacity: 2);

    public static CharacterDomainSetup DomainSetup(
        int unitId,
        int baseTick = 2,
        int maxHp = 10,
        int capacity = 4)
        => CharacterDomainSetup.ForRole(
            new CharacterDomainId(unitId),
            Role(baseTick, maxHp, capacity),
            ShapeCatalog.Default,
            [LiquidKind.Yin, LiquidKind.Yang],
            capacity,
            capacity,
            LiquidKind.Yin,
            1);

    public static IntegratedUnitPlan V3Unit(
        int unitId,
        KernelSide side,
        int cell,
        int baseTick = 2,
        int maxHp = 10,
        int capacity = 4)
        => new(
            UnitSeed.Battle(unitId, side, cell, baseTick, maxHp),
            DomainSetup(unitId, baseTick, maxHp, capacity),
            V3DomainBackendFactory.Default);

    public static IntegratedUnitPlan StubUnit(
        int unitId,
        KernelSide side,
        int cell,
        ICharacterDomainBackendFactory factory,
        int baseTick = 2)
        => new(
            UnitSeed.Battle(unitId, side, cell, baseTick, maxHp: 10),
            DomainSetup(unitId, baseTick),
            factory);

    public static ProducerModuleDefinition Producer(
        int interval = 1,
        int amount = 1,
        int buffer = 1,
        string id = "prod")
        => new(id, interval, ProducerOutputKind.Jar, amount, buffer, Wood, LiquidKind.Yin);

    public static WorkbenchModuleDefinition Workbench(string id = "wb-main")
        => new(
            id,
            WorkbenchSlot.Main,
            6,
            6,
            [Wood],
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0);

    public static OrderModuleDefinition Order(string id = "order-main")
        => new(id, OrderType.A, [new OrderRequirement(Wood, LiquidKind.Yin, 1)]);
}

/// <summary>
/// Headless composition harness used by R3 integration tests. It composes the pure kernel
/// with character domains and v3 adapters without adding production code dependencies:
///   - kernel AdvanceTick -> ITickEndObserver -> each live domain OnWorldTickEnd(global tick);
///   - dead/removed units -> domain Freeze (default Q8 semantics);
///   - kernel IOrderActionPort -> CharacterDomain.PreviewOrderAction/ExecuteOrderAction;
///   - assembly changes -> domain mutation + kernel CommitAssemblyChange(trigger).
/// It is a test-side precursor of the R4 Authority wiring.
/// </summary>
internal sealed class IntegratedDuelHarness : IDisposable
{
    private readonly Dictionary<UnitId, CharacterDomain> _domains;
    private readonly OrderBridge _orderBridge;
    private readonly TickBridge _tickBridge;
    private readonly KernelMatch _match;
    private bool _disposed;

    private IntegratedDuelHarness(ulong seed, IReadOnlyList<IntegratedUnitPlan> plans)
    {
        _domains = new Dictionary<UnitId, CharacterDomain>();
        foreach (var plan in plans)
        {
            if (!_domains.TryAdd(plan.Seed.Id, CharacterDomain.Create(plan.DomainSetup, plan.BackendFactory, plan.Lifecycle)))
            {
                throw new ArgumentException("Duplicate unit id in plans: " + plan.Seed.Id, nameof(plans));
            }
        }

        _orderBridge = new OrderBridge(this);
        _tickBridge = new TickBridge(this);
        _match = KernelMatch.Create(
            seed,
            plans.Select(p => p.Seed with
            {
                CharacterSkillIds = (p.Seed.CharacterSkillIds ?? [])
                    .Append(IntegrationFixtures.OrderSkillInstanceId)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
            }),
            skills: new Dictionary<string, SkillProfile>(StringComparer.Ordinal)
            {
                [IntegrationFixtures.OrderSkillInstanceId] = IntegrationFixtures.OrderSkillProfile,
            },
            orderActions: _orderBridge,
            tickEndObserver: _tickBridge);
    }

    public static IntegratedDuelHarness Create(ulong seed, params IntegratedUnitPlan[] plans)
        => new(seed, plans);

    public KernelMatch Match => _match;

    public int OrderSchedulerBudget
    {
        get => _orderBridge.MaxSchedulerTicks;
        set => _orderBridge.MaxSchedulerTicks = value;
    }

    public CharacterDomain Domain(int unitId) => _domains[new UnitId(unitId)];

    public bool BeginBattle() => _match.BeginBattle();

    public bool AdvanceTick()
    {
        var accepted = _match.AdvanceTick();
        if (accepted)
        {
            SyncLifecycle();
        }

        return accepted;
    }

    public bool Kill(int unitId)
    {
        var accepted = _match.Kill(new UnitId(unitId));
        if (accepted)
        {
            SyncLifecycle();
        }

        return accepted;
    }

    public PlanPreview PreviewPlan(KernelPlan plan) => _match.PreviewPlan(plan);

    public PlanSubmission SubmitPlan(KernelPlan plan)
    {
        var result = _match.SubmitPlan(plan);
        if (result.Accepted)
        {
            SyncLifecycle();
        }

        return result;
    }

    public bool CommitAssemblyChange(int unitId, AssemblyChangeTrigger trigger = AssemblyChangeTrigger.ExternalCommand)
        => _match.CommitAssemblyChange(new UnitId(unitId), trigger);

    /// <summary>
    /// Applies a character-domain assembly/config change and commits its kernel-side assembly
    /// version through the authoritative order. Used for setup and trigger-source tests.
    /// </summary>
    public AssemblyChangeResult ApplyAssemblyChange(
        int unitId,
        AssemblyChangeTrigger trigger,
        Func<CharacterDomain, AssemblyChangeResult> change)
    {
        var domain = Domain(unitId);
        var result = change(domain);
        if (!result.Accepted)
        {
            return result;
        }

        if (!_match.CommitAssemblyChange(new UnitId(unitId), trigger))
        {
            throw new InvalidOperationException("Kernel assembly commit failed after domain change for unit " + unitId);
        }

        var link = _match.State.Assembly.Find(new UnitId(unitId))!;
        if (link.Version != domain.AssemblyVersion)
        {
            throw new InvalidOperationException(
                $"Assembly version drift for unit {unitId}: kernel={link.Version}, domain={domain.AssemblyVersion}");
        }

        return result;
    }

    public AssemblyChangeResult Install(int unitId, ModuleInstanceId moduleId, AssemblyChangeTrigger trigger)
    {
        var result = ApplyAssemblyChange(unitId, trigger, d => d.Install(moduleId));
        if (result.Accepted && Domain(unitId).Modules.OfType<OrderModuleInstance>().Any(m => m.Id == moduleId))
        {
            // This test harness is the pre-Authority composition root: like AuthoritySetup, it
            // explicitly pushes an installed order's ability source before the battle begins.
            _match.RegisterOrderAbility(new UnitId(unitId), moduleId.Value);
        }

        return result;
    }

    public AssemblyChangeResult Uninstall(int unitId, ModuleInstanceId moduleId, AssemblyChangeTrigger trigger)
        => ApplyAssemblyChange(unitId, trigger, d => d.Uninstall(moduleId));

    public AssemblyChangeResult Enable(int unitId, ModuleInstanceId moduleId, AssemblyChangeTrigger trigger)
        => ApplyAssemblyChange(unitId, trigger, d => d.Enable(moduleId));

    public AssemblyChangeResult Disable(int unitId, ModuleInstanceId moduleId, AssemblyChangeTrigger trigger)
        => ApplyAssemblyChange(unitId, trigger, d => d.Disable(moduleId));

    public ReplayResult ReplayFrom(ReplayLog log)
        => KernelMatch.Replay(
            log,
            new KernelRuleset(
                log.RulesetId,
                TimingPolicySet.Default,
                ActionRegistry.Default,
                CapabilityRegistry.Baseline,
                ModuleKindRegistry.Empty,
                _orderBridge,
                _tickBridge));

    private void SyncLifecycle()
    {
        foreach (var pair in _domains.OrderBy(p => p.Key))
        {
            if (pair.Value.IsFrozen)
            {
                continue;
            }

            var unit = _match.State.Battle.Find(pair.Key);
            if (unit is null || unit.Dead)
            {
                pair.Value.Freeze("unit-died");
            }
        }
    }

    private void OnKernelTickEnded(MatchState state, int worldTick, int? causeEventId)
    {
        foreach (var pair in _domains.OrderBy(p => p.Key))
        {
            var domain = pair.Value;
            if (domain.IsFrozen)
            {
                continue;
            }

            var unit = state.Battle.Find(pair.Key);
            if (unit is null || unit.Dead)
            {
                domain.Freeze("unit-died", causeEventId);
                continue;
            }

            domain.OnWorldTickEnd(worldTick, causeEventId);
        }
    }

    private sealed class TickBridge(IntegratedDuelHarness owner) : ITickEndObserver
    {
        public void OnTickEnded(MatchState state, int worldTick, int? causeEventId)
            => owner.OnKernelTickEnded(state, worldTick, causeEventId);
    }

    private sealed class OrderBridge(IntegratedDuelHarness owner) : IOrderActionPort
    {
        public int MaxSchedulerTicks { get; set; } = IntegrationFixtures.DefaultOrderBudget;

        public OrderActionPreview PreviewOrder(OrderActionRequest request)
        {
            if (!owner._domains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionPreview(KernelReadiness.NotFound, 0, 0);
            }

            var result = domain.PreviewOrderAction(new ModuleInstanceId(request.OrderId), request.ReadoutVersion);
            return new OrderActionPreview(MapReadiness(result.Readiness), result.TotalJars, result.PlannerCost)
            {
                Skill = ResolveSkill(domain, request.OrderId),
            };
        }

        public OrderActionExecution ExecuteOrder(OrderActionRequest request)
        {
            if (!owner._domains.TryGetValue(request.Actor, out var domain))
            {
                return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0);
            }

            var result = domain.ExecuteOrderAction(
                new ModuleInstanceId(request.OrderId),
                request.ReadoutVersion,
                Math.Max(1, MaxSchedulerTicks),
                request.CauseEventId);
            if (result.Execution is not { } execution)
            {
                return new OrderActionExecution(OrderActionOutcome.NotStarted, 0, 0, 0, 0);
            }

            return new OrderActionExecution(
                MapOutcome(execution.Outcome),
                execution.DeliveredJars,
                execution.TotalJars,
                execution.EventCount,
                execution.ActualCost)
            {
                Skill = ResolveSkill(domain, request.OrderId),
            };
        }

        private static OrderSkillSpec? ResolveSkill(CharacterDomain domain, int orderId)
        {
            var definition = domain.FindExecutableOrderDefinition(new ModuleInstanceId(orderId));
            if (definition is null)
            {
                return null;
            }

            var totalJars = definition.Requirements.Sum(requirement => requirement.Count);
            var tier = SkillPowerTierResolver.ResolveForResourceDemand(
                           IntegrationFixtures.OrderSkill,
                           totalJars)
                       ?? IntegrationFixtures.OrderSkill.PowerTiers![0];
            return new OrderSkillSpec(
                IntegrationFixtures.OrderSkillId,
                EffectKind.Damage,
                TargetSide.Enemy,
                TargetMode.Group,
                tier.Range,
                tier.Value,
                tier.MaxTargets,
                tier.AllowSelf,
                IntegrationFixtures.OrderSkillInstanceId,
                $"{IntegrationFixtures.OrderSkillInstanceId}/order:{orderId}")
            {
                Level = tier.Level,
            };
        }

        private static KernelReadiness MapReadiness(AtbDuel.Characters.OrderActionReadiness readiness) => readiness switch
        {
            AtbDuel.Characters.OrderActionReadiness.Feasible => KernelReadiness.Feasible,
            AtbDuel.Characters.OrderActionReadiness.SelectionRequired => KernelReadiness.SelectionRequired,
            AtbDuel.Characters.OrderActionReadiness.NotFound => KernelReadiness.NotFound,
            AtbDuel.Characters.OrderActionReadiness.Unavailable => KernelReadiness.Unavailable,
            AtbDuel.Characters.OrderActionReadiness.Infeasible => KernelReadiness.Infeasible,
            AtbDuel.Characters.OrderActionReadiness.ReadoutRequired => KernelReadiness.ReadoutRequired,
            AtbDuel.Characters.OrderActionReadiness.ReadoutStale => KernelReadiness.ReadoutStale,
            _ => KernelReadiness.Unavailable,
        };

        private static OrderActionOutcome MapOutcome(OrderMacroOutcome outcome) => outcome switch
        {
            OrderMacroOutcome.Delivered => OrderActionOutcome.Delivered,
            OrderMacroOutcome.Failed => OrderActionOutcome.Failed,
            OrderMacroOutcome.Aborted => OrderActionOutcome.Aborted,
            OrderMacroOutcome.Faulted => OrderActionOutcome.Faulted,
            OrderMacroOutcome.NotStarted => OrderActionOutcome.NotStarted,
            OrderMacroOutcome.Blocked => OrderActionOutcome.Blocked,
            OrderMacroOutcome.LimitReached => OrderActionOutcome.LimitReached,
            OrderMacroOutcome.Cancelled => OrderActionOutcome.Cancelled,
            _ => OrderActionOutcome.Faulted,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var domain in _domains.Values)
        {
            domain.Dispose();
        }
    }
}
