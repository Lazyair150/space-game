namespace AtbDuel.Kernel;

/// <summary>
/// R1.2–R1.5 kernel entry (internal only). Commands run on a working copy and commit
/// atomically; rejected commands leave state, revision and event log untouched.
/// Plans go through the generic action pipeline: submission validation, pure preview
/// simulation and resolution with execution-time revalidation/skips. Accepted commands
/// are recorded for deterministic replay; export/rebuild never depends on wall time or threads.
/// </summary>
internal sealed class KernelMatch
{
    private static readonly IReadOnlyDictionary<string, SkillProfile> NoSkills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal);

    private readonly TimingPolicySet _policies;
    private readonly TimingReconciler _reconciler;
    private readonly ActionRegistry _actions;
    private readonly CapabilityRegistry _capabilities;
    private readonly ModuleKindRegistry _modules;
    private readonly ActionPipeline _actionPipeline;
    private readonly string _rulesetId;
    private readonly ulong _initialSeed;
    private readonly IReadOnlyList<UnitSeed> _initialUnits;
    private readonly BattlefieldLayout _battlefield;
    private readonly RuleSetLayout _ruleSet;
    private readonly IReadOnlyDictionary<string, SkillProfile> _skills;
    private readonly ITickEndObserver? _tickEndObserver;
    private readonly List<KernelCommandRecord> _commands = [];
    private readonly List<LoggedKernelEvent> _events = [];
    private readonly List<PendingOrderAbility> _pendingOrderAbilities = [];
    private MatchState _state;
    private DeterministicRng _rng;
    private int _nextSequence = 1;

    private KernelMatch(
        MatchState state,
        DeterministicRng rng,
        TimingPolicySet policies,
        ActionRegistry actions,
        CapabilityRegistry capabilities,
        ModuleKindRegistry modules,
        IReadOnlyDictionary<string, SkillProfile> skills,
        string rulesetId,
        ulong initialSeed,
        IReadOnlyList<UnitSeed> initialUnits,
        IOrderActionPort? orderActions,
        ITickEndObserver? tickEndObserver,
        BattlefieldLayout battlefield,
        RuleSetLayout ruleSet)
    {
        _state = state;
        _rng = rng;
        _policies = policies;
        _actions = actions;
        _capabilities = capabilities;
        _modules = modules;
        _skills = skills;
        _rulesetId = rulesetId;
        _initialSeed = initialSeed;
        _initialUnits = initialUnits;
        _battlefield = battlefield;
        _ruleSet = ruleSet;
        _tickEndObserver = tickEndObserver;
        _reconciler = new TimingReconciler(policies, battlefield);
        _actionPipeline = new ActionPipeline(actions, policies, capabilities, modules, orderActions);
    }

    public MatchState State => _state;
    public IReadOnlyList<LoggedKernelEvent> Events => _events;
    public long Revision => _state.Meta.Revision;
    public ActionRegistry Actions => _actions;
    public CapabilityRegistry Capabilities => _capabilities;
    public ModuleKindRegistry Modules => _modules;
    /// <summary>Current phase node id of the injected phase graph concept.</summary>
    public string PhaseId => _state.Battle.PhaseId;
    /// <summary>Capability query against the current phase node; never compares phase names.</summary>
    public bool PhaseAllows(KernelPhaseCapability capability) => _state.Battle.PhaseAllows(capability);

    public static KernelMatch Create(
        ulong seed,
        IEnumerable<UnitSeed> units,
        TimingPolicySet? policies = null,
        ActionRegistry? actions = null,
        IReadOnlyDictionary<string, SkillProfile>? skills = null,
        string rulesetId = KernelRuleset.BaselineId,
        CapabilityRegistry? capabilities = null,
        ModuleKindRegistry? modules = null,
        IOrderActionPort? orderActions = null,
        ITickEndObserver? tickEndObserver = null,
        BattlefieldLayout? battlefield = null,
        PhaseGraphLayout? phaseGraph = null,
        VisibilityLayout? visibility = null,
        RuleSetLayout? rules = null)
    {
        if (string.IsNullOrWhiteSpace(rulesetId))
        {
            throw new ArgumentException("Ruleset id is required.", nameof(rulesetId));
        }

        var layout = battlefield ?? BattlefieldLayout.Default;
        var visibilityLayout = visibility ?? VisibilityLayout.Default;
        var ruleSet = rules ?? RuleSetLayout.Default;
        var effectivePolicies = ruleSet.Apply(policies ?? TimingPolicySet.Default);
        var orderedUnits = units.OrderBy(u => u.Id).ToArray();
        var skillMap = CopySkills(skills);
        var state = new MatchState { Meta = new MatchMeta { Seed = seed } };
        state.Battle.InitializePositions(layout);
        state.Battle.InitializePhaseGraph(phaseGraph ?? PhaseGraphLayout.Default);
        state.Battle.InitializeVisibility(visibilityLayout);
        var seenIds = new HashSet<UnitId>();
        var seenCells = new HashSet<int>();
        foreach (var seedUnit in orderedUnits)
        {
            if (!seenIds.Add(seedUnit.Id))
            {
                throw new ArgumentException("Duplicate unit id: " + seedUnit.Id, nameof(units));
            }

            if (layout.FindByCell(seedUnit.Cell) is null || !seenCells.Add(seedUnit.Cell))
            {
                throw new ArgumentException("Invalid or duplicate cell: " + seedUnit.Cell, nameof(units));
            }

            if (!layout.IsHomeCell(seedUnit.Side, seedUnit.Cell))
            {
                throw new ArgumentException($"Cell {seedUnit.Cell} is outside {seedUnit.Side}'s home half", nameof(units));
            }

            if (seedUnit.MaxHp <= 0 || seedUnit.Hp < 0 || seedUnit.Hp > seedUnit.MaxHp)
            {
                throw new ArgumentException($"Invalid HP {seedUnit.Hp}/{seedUnit.MaxHp} for unit {seedUnit.Id}", nameof(units));
            }

            if (seedUnit.Dead != (seedUnit.Hp == 0))
            {
                throw new ArgumentException($"Dead flag must match HP == 0 for unit {seedUnit.Id}", nameof(units));
            }

            if (seedUnit.PhysicalArmor < 0 || seedUnit.MagicArmor < 0)
            {
                throw new ArgumentException($"Negative armor for unit {seedUnit.Id}", nameof(units));
            }

            if (seedUnit.ChannelResistanceBasisPoints is { } resistances
                && (resistances.Count != CombatChannelRules.ChannelCount || resistances.Any(value => value <= 0)))
            {
                throw new ArgumentException(
                    $"Channel resistance list for unit {seedUnit.Id} must contain {CombatChannelRules.ChannelCount} positive basis-point values.",
                    nameof(units));
            }

            var current = seedUnit.CurrentWeapon is null
                ? null
                : new WeaponState
                {
                    InstanceId = new WeaponInstanceId(seedUnit.Id, 1),
                    Profile = seedUnit.CurrentWeapon,
                    Revealed = visibilityLayout.InitiallyRevealed(1),
                };
            var reserve = seedUnit.ReserveWeapon is null
                ? null
                : new WeaponState
                {
                    InstanceId = new WeaponInstanceId(seedUnit.Id, 2),
                    Profile = seedUnit.ReserveWeapon,
                    Revealed = visibilityLayout.InitiallyRevealed(2),
                };
            var effectiveModifier = current?.Profile.TickModifier ?? seedUnit.WeaponTickModifier;
            var unitState = new UnitState
            {
                Id = seedUnit.Id,
                Side = seedUnit.Side,
                PositionId = layout.FindByCell(seedUnit.Cell)!.Id,
                Cell = seedUnit.Cell,
                MaxHp = seedUnit.MaxHp,
                Hp = seedUnit.Hp,
                MaxPhysicalArmor = seedUnit.PhysicalArmor,
                PhysicalArmor = seedUnit.PhysicalArmor,
                MaxMagicArmor = seedUnit.MagicArmor,
                MagicArmor = seedUnit.MagicArmor,
                ChannelResistanceBasisPoints = seedUnit.ChannelResistanceBasisPoints?.ToArray()
                    ?? Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray(),
                PhysicalAttack = seedUnit.PhysicalAttack,
                MagicAttack = seedUnit.MagicAttack,
                BaseTick = seedUnit.BaseTick,
                WeaponTickModifier = effectiveModifier,
                TickTarget = seedUnit.BaseTick + effectiveModifier,
                Current = current,
                Reserve = reserve,
                CharacterSkillIds = seedUnit.CharacterSkillIds?.ToArray(),
            };
            if (seedUnit.Dead)
            {
                unitState.MarkDead();
            }

            state.Battle.PlaceUnit(unitState, seedUnit.Cell);
            state.Assembly.Links.Add(new UnitAssemblyLink
            {
                Unit = seedUnit.Id,
                DomainId = seedUnit.Id.Value,
                Version = 1,
            });
        }

        state.Battle.SortUnits();
        state.Assembly.SortLinks();
        return new KernelMatch(
            state,
            new DeterministicRng(seed),
            effectivePolicies,
            actions ?? ActionRegistry.Default,
            capabilities ?? CapabilityRegistry.Baseline,
            modules ?? ModuleKindRegistry.Empty,
            skillMap,
            rulesetId,
            seed,
            orderedUnits,
            orderActions,
            tickEndObserver,
            layout,
            ruleSet);
    }

    /// <summary>
    /// Rebuilds a match from an authoritative replay log and verifies version, ruleset,
    /// configuration digest, every command result, and the final revision/result digest.
    /// </summary>
    public static ReplayResult Replay(ReplayLog log, KernelRuleset ruleset)
    {
        if (log is null || log.Units is null || log.Skills is null || log.Commands is null ||
            log.RulesetId is null || log.ConfigurationDigest is null || log.FinalDigest is null)
        {
            return ReplayResult.Fail(ReplayFailureCode.MalformedLog);
        }

        if (log.FormatVersion != ReplayLog.CurrentFormatVersion)
        {
            return ReplayResult.Fail(ReplayFailureCode.UnsupportedFormat);
        }

        if (!string.Equals(log.RulesetId, ruleset.Id, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.RulesetMismatch);
        }

        if (log.Battlefield is null
            || !string.Equals(log.Battlefield.Signature, ruleset.EffectiveBattlefield.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.PhaseGraph is null
            || !string.Equals(log.PhaseGraph.Signature, ruleset.EffectivePhaseGraph.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.Visibility is null
            || !string.Equals(log.Visibility.Signature, ruleset.EffectiveVisibility.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.Rules is null
            || !string.Equals(log.Rules.Signature, ruleset.EffectiveRuleSet.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        var units = log.Units.ToArray();
        Dictionary<string, SkillProfile> skills;
        string actualConfigDigest;
        try
        {
            skills = CopySkills(log.Skills);
            actualConfigDigest = KernelCanonical.ComputeConfigurationDigest(
                log.FormatVersion,
                log.RulesetId,
                log.Seed,
                units,
                skills,
                log.Battlefield,
                log.PhaseGraph,
                log.Visibility,
                log.Rules);
        }
        catch (ArgumentException)
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (!string.Equals(actualConfigDigest, log.ConfigurationDigest, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        KernelMatch rebuilt;
        try
        {
            rebuilt = Create(
                log.Seed,
                units,
                ruleset.Policies,
                ruleset.Actions,
                skills,
                log.RulesetId,
                ruleset.EffectiveCapabilities,
                ruleset.EffectiveModules,
                ruleset.OrderActions,
                ruleset.TickEndObserver,
                log.Battlefield,
                log.PhaseGraph,
                log.Visibility,
                ruleset.EffectiveRuleSet);
        }
        catch (ArgumentException)
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        for (var i = 0; i < log.Commands.Count; i++)
        {
            var command = log.Commands[i];
            if (command is null)
            {
                return ReplayResult.Fail(ReplayFailureCode.MalformedCommand, i);
            }

            var code = ApplyReplayCommand(rebuilt, command);
            if (code is ReplayFailureCode failureCode)
            {
                return ReplayResult.Fail(failureCode, i);
            }
        }

        var verified = rebuilt.ExportReplay();
        if (verified.FinalRevision != log.FinalRevision)
        {
            return ReplayResult.Fail(ReplayFailureCode.FinalRevisionMismatch);
        }

        if (!string.Equals(verified.FinalDigest, log.FinalDigest, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.FinalDigestMismatch);
        }

        return ReplayResult.Success(rebuilt);
    }

    /// <summary>
    /// Authoritative export: initial configuration, accepted commands and digests.
    /// Contains hidden facts; projection filtering belongs to the later authority/projection layer.
    /// </summary>
    public ReplayLog ExportReplay()
    {
        var units = _initialUnits.ToArray();
        var skills = CopySkills(_skills);
        var commands = _commands.Select(CloneCommand).ToArray();
        var phaseGraph = _state.Battle.PhaseGraph;
        var visibility = _state.Battle.Visibility;
        var configurationDigest = KernelCanonical.ComputeConfigurationDigest(
            ReplayLog.CurrentFormatVersion,
            _rulesetId,
            _initialSeed,
            units,
            skills,
            _battlefield,
            phaseGraph,
            visibility,
            _ruleSet);
        var finalDigest = KernelCanonical.ComputeFinalDigest(
            configurationDigest,
            _rulesetId,
            commands,
            _state,
            _events);
        return new ReplayLog
        {
            FormatVersion = ReplayLog.CurrentFormatVersion,
            RulesetId = _rulesetId,
            Seed = _initialSeed,
            Units = units,
            Skills = skills,
            Commands = commands,
            ConfigurationDigest = configurationDigest,
            FinalRevision = _state.Meta.Revision,
            FinalDigest = finalDigest,
            Battlefield = _battlefield,
            PhaseGraph = phaseGraph,
            Visibility = visibility,
            Rules = _ruleSet,
        };
    }

    public int? ComputeHorizon()
    {
        var ctx = new TimingContext(_state, _rng, _policies);
        return _reconciler.ComputeHorizon(ctx);
    }

    public bool BeginBattle() => RecordIf(
        Run(ctx =>
        {
            var battle = ctx.Battle;
            if (!battle.PhaseAllows(KernelPhaseCapability.Configure) || battle.Units.Count == 0)
            {
                return false;
            }

            // The phase graph decides which phase combat runs in; the kernel does not assume names.
            if (!battle.PhaseGraph.TryTransition(battle.PhaseId, KernelPhaseTrigger.BeginBattle, out var combatPhase)
                || !battle.PhaseGraph.Allows(combatPhase, KernelPhaseCapability.Combat))
            {
                return false;
            }

            RegisterBattleBlueprint(ctx);
            battle.PhaseId = combatPhase;
            battle.Round = 1;
            _reconciler.StartRound(ctx);
            _reconciler.Reconcile(ctx, TimingChangeReason.RoundStarted);
            return true;
        }),
        new KernelCommandRecord(KernelCommandIds.BeginBattle));

    /// <summary>
    /// Pushes an installed order ability as an owner-private source slot before the single
    /// BeginBattle registration batch. No dynamic registration is accepted after battle starts.
    /// </summary>
    public bool RegisterOrderAbility(int unitId, int orderId) => RegisterOrderAbility(new UnitId(unitId), orderId);

    public bool RegisterOrderAbility(UnitId unitId, int orderId)
    {
        if (!_state.Battle.PhaseAllows(KernelPhaseCapability.Configure)
            || orderId <= 0
            || _state.Battle.Find(unitId) is null
            || _pendingOrderAbilities.Contains(new PendingOrderAbility(unitId, orderId)))
        {
            return false;
        }

        _pendingOrderAbilities.Add(new PendingOrderAbility(unitId, orderId));
        _commands.Add(new KernelCommandRecord(
            KernelCommandIds.RegisterOrderAbility, UnitId: unitId, OrderId: orderId));
        return true;
    }

    /// <summary>
    /// Derives executable source slots for the current state/actor. This is candidate-source
    /// derivation only; ActionPipeline remains the single legality validator and simulator.
    /// </summary>
    public IReadOnlyList<DerivedActionSource> DeriveActionSources(UnitId actorId)
        => ActionSourceDeriver.Derive(_state, _actions, actorId);

    /// <summary>
    /// Read-only death query for composition layers. The state-fact ledger is authoritative;
    /// Battle.Unit.Dead is only a compatibility mirror.
    /// </summary>
    public bool IsDead(UnitId id) => _state.Facts.Query(StateSubjects.Unit(id)).Dead;

    /// <summary>Authoritative frozen fact; no new player-facing management operation is added.</summary>
    public bool SetFrozen(UnitId id, bool frozen) => RecordIf(
        Run(ctx =>
        {
            if (!ctx.Battle.PhaseAllows(KernelPhaseCapability.Combat)
                || ctx.Battle.Find(id) is null
                || ctx.Facts.Query(StateSubjects.Unit(id)).Dead)
            {
                return false;
            }

            var subject = StateSubjects.Unit(id);
            if (!ctx.Facts.Query(subject).Exists || ctx.Facts.Query(subject).Frozen == frozen)
            {
                return false;
            }

            ctx.Facts.SetTruth(
                StateFactKind.Frozen,
                subject,
                frozen,
                "kernel",
                frozen ? "command-frozen" : "command-unfrozen",
                ctx.Battle.WorldTick,
                StateFactVisibility.Public);
            return true;
        }),
        new KernelCommandRecord(KernelCommandIds.SetFrozen, UnitId: id, Frozen: frozen));

    public bool AdvanceTick()
    {
        int? tickEventId = null;
        return RecordIf(
            Run(ctx =>
            {
                var battle = ctx.Battle;
                if (!battle.PhaseAllows(KernelPhaseCapability.Combat) || battle.PendingUnitId is not null)
                {
                    return false;
                }

                if (!_policies.Participant.HasEligible(ctx))
                {
                    return false;
                }

                battle.WorldTick++;
                _policies.Progress.Advance(ctx);
                var progress = battle.Units
                    .OrderBy(u => u.Id)
                    .Select(u => new UnitProgressView(u.Id, u.Progress))
                    .ToArray();
                tickEventId = ctx.Emit(new TickAdvanced(battle.WorldTick, progress));
                _reconciler.Reconcile(ctx, TimingChangeReason.TickAdvanced);
                return true;
            },
            working => _tickEndObserver?.OnTickEnded(working, working.Battle.WorldTick, tickEventId)),
            new KernelCommandRecord(KernelCommandIds.AdvanceTick));
    }

    public PlanPreview PreviewPlan(KernelPlan plan)
    {
        var turn = CheckTurn();
        if (turn is not null)
        {
            return new PlanPreview(Accepted: false, Reject: turn, Steps: []);
        }

        return _actionPipeline.PreviewPlan(_state, _state.Battle.PendingUnitId!.Value, plan);
    }

    /// <summary>
    /// G3 kernel base: open a pure, owner-private simulation trail for the pending actor.
    /// Bound to the current turn only; no legal turn yields null. The trail runs on a cloned
    /// root and never writes to this match, emits events or advances RNG.
    /// </summary>
    public SimulationSession? BeginSimulation()
    {
        if (CheckTurn() is not null)
        {
            return null;
        }

        return SimulationSession.Begin(_state, _state.Battle.PendingUnitId!.Value, _actionPipeline);
    }

    public PlanSubmission SubmitPlan(
        KernelPlan plan,
        OperationId? rootOperationId = null,
        bool generateRootOperationId = true)
    {
        var turn = CheckTurn();
        if (turn is not null)
        {
            return new PlanSubmission(false, turn);
        }

        var actorId = _state.Battle.PendingUnitId!.Value;
        var rejection = _actionPipeline.CheckSubmission(_state, actorId, plan);
        if (rejection is not null)
        {
            return new PlanSubmission(false, rejection);
        }

        // Root identity is derived from the next accepted kernel revision, not the
        // transport IntentId. Equivalent draft rebuilds therefore produce the same id.
        if (generateRootOperationId && rootOperationId is null)
        {
            rootOperationId = new OperationId(
                "kernel.submit-plan:" + (_state.Meta.Revision + 1)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var committed = Run(ctx =>
        {
            _actionPipeline.Execute(ctx, actorId, plan);
            var actor = ctx.Battle.Find(actorId)!;
            _policies.Consumption.CompleteAction(ctx, actor);
            ctx.Emit(new ActionConsumed(actorId));
            ctx.Battle.PendingUnitId = null;
            _reconciler.Reconcile(ctx, TimingChangeReason.ActionResolved);
            return true;
        }, operationId: rootOperationId);

        if (!committed)
        {
            return new PlanSubmission(false, new ActionReject(ActionRejectCode.InvalidPhase));
        }

        _commands.Add(new KernelCommandRecord(
            KernelCommandIds.SubmitPlan,
            Plan: new KernelPlan(plan.Steps),
            RootOperationId: rootOperationId));
        return new PlanSubmission(true, null);
    }

    public bool Kill(UnitId id) => RecordIf(
        Run(ctx =>
        {
            var battle = ctx.Battle;
            if (!battle.PhaseAllows(KernelPhaseCapability.Combat))
            {
                return false;
            }

            var actor = battle.Find(id);
            if (actor is null || ctx.Facts.Query(StateSubjects.Unit(id)).Dead)
            {
                return false;
            }

            actor.Hp = 0;
            ctx.Facts.SetTruth(
                StateFactKind.Dead,
                StateSubjects.Unit(id),
                true,
                "kernel",
                "admin-kill",
                battle.WorldTick,
                StateFactVisibility.Public);
            actor.MarkDead();
            _reconciler.Reconcile(ctx, TimingChangeReason.UnitDied);
            return true;
        }),
        new KernelCommandRecord(KernelCommandIds.Kill, UnitId: id));

    public bool TryRescheduleTarget(UnitId id, int newTarget) => RecordIf(
        Run(ctx =>
        {
            if (newTarget <= 0)
            {
                return false;
            }

            var unit = ctx.Battle.Find(id);
            if (unit is null)
            {
                return false;
            }

            if (!_policies.Progress.TryReschedule(ctx, unit, newTarget))
            {
                return false;
            }

            _reconciler.Reconcile(ctx, TimingChangeReason.TargetChanged);
            return true;
        }),
        new KernelCommandRecord(KernelCommandIds.RescheduleTarget, UnitId: id, NewTarget: newTarget));

    /// <summary>
    /// Authoritative commit of an assembly/config change fact for a unit's character domain.
    /// It is not an action: it consumes no action or lock, does not clear a pending actor,
    /// does not alter timing state, and no timing reconciliation is triggered. Trigger sources
    /// are intentionally not defined here (DG3/Q4).
    /// </summary>
    public bool CommitAssemblyChange(
        UnitId unitId,
        AssemblyChangeTrigger trigger = AssemblyChangeTrigger.ExternalCommand) => RecordIf(
        Run(ctx =>
        {
            var link = ctx.State.Assembly.Find(unitId);
            if (link is null)
            {
                return false;
            }

            var fromVersion = link.Version;
            link.Version = fromVersion + 1;
            ctx.Emit(new AssemblyChanged(unitId, link.DomainId, fromVersion, link.Version, trigger));
            return true;
        }),
        new KernelCommandRecord(KernelCommandIds.CommitAssemblyChange, UnitId: unitId, AssemblyTrigger: trigger));

    private bool RecordIf(bool accepted, KernelCommandRecord command)
    {
        if (accepted)
        {
            _commands.Add(command);
        }

        return accepted;
    }

    private ActionReject? CheckTurn()
    {
        if (!_state.Battle.PhaseAllows(KernelPhaseCapability.Combat))
        {
            return new ActionReject(ActionRejectCode.InvalidPhase);
        }

        return _state.Battle.PendingUnitId is null
            ? new ActionReject(ActionRejectCode.NotActorsTurn)
            : null;
    }

    private bool Run(
        Func<TimingContext, bool> command,
        Action<MatchState>? beforeCommit = null,
        OperationId? operationId = null)
    {
        var working = _state.Clone();
        var rng = _rng.Clone();
        var ctx = new TimingContext(working, rng, _policies, _nextSequence, operationId);
        if (!command(ctx))
        {
            return false;
        }

        working.Meta.Revision++;
        // The callback observes the would-be committed state (already-revised) but the live
        // state and event log are untouched until it returns successfully. A throwing observer
        // tick consumer therefore aborts the whole command without partial kernel state.
        beforeCommit?.Invoke(working);
        _state = working;
        _rng = rng;
        foreach (var pending in ctx.PendingEvents)
        {
            _events.Add(new LoggedKernelEvent(
                working.Meta.Revision,
                pending.EventId,
                pending.Event,
                pending.CauseEventId,
                ctx.RootOperationId));
        }

        if (ctx.PendingEvents.Count > 0)
        {
            _nextSequence = ctx.PendingEvents[^1].EventId + 1;
        }

        return true;
    }

    private static ReplayFailureCode? ApplyReplayCommand(KernelMatch match, KernelCommandRecord command)
    {
        switch (command.CommandId)
        {
            case KernelCommandIds.BeginBattle:
                if (command.Plan is not null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.BeginBattle() ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.RegisterOrderAbility:
                if (command.Plan is not null || command.UnitId is not UnitId orderUnit
                    || command.OrderId is not int orderId || command.NewTarget is not null
                    || command.AssemblyTrigger is not null || command.Frozen is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.RegisterOrderAbility(orderUnit, orderId) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.SetFrozen:
                if (command.Plan is not null || command.UnitId is not UnitId frozenUnit
                    || command.Frozen is not bool frozen || command.NewTarget is not null
                    || command.AssemblyTrigger is not null || command.OrderId is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.SetFrozen(frozenUnit, frozen) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.AdvanceTick:
                if (command.Plan is not null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.AdvanceTick() ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.SubmitPlan:
                if (command.Plan is null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                if (command.RootOperationId is OperationId operationId
                    && string.IsNullOrWhiteSpace(operationId.Value))
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.SubmitPlan(
                    new KernelPlan(command.Plan.Steps),
                    command.RootOperationId,
                    generateRootOperationId: command.RootOperationId is not null).Accepted
                    ? null
                    : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.Kill:
                if (command.Plan is not null || command.UnitId is not UnitId killTarget || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.Kill(killTarget) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.RescheduleTarget:
                if (command.Plan is not null || command.UnitId is not UnitId unitId || command.NewTarget is not int newTarget || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.TryRescheduleTarget(unitId, newTarget) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.CommitAssemblyChange:
                if (command.Plan is not null || command.UnitId is not UnitId assemblyUnit || command.NewTarget is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                var trigger = command.AssemblyTrigger ?? AssemblyChangeTrigger.ExternalCommand;
                return match.CommitAssemblyChange(assemblyUnit, trigger) ? null : ReplayFailureCode.CommandRejected;

            default:
                return ReplayFailureCode.UnsupportedCommand;
        }
    }

    private static Dictionary<string, SkillProfile> CopySkills(IReadOnlyDictionary<string, SkillProfile>? skills)
    {
        var copy = new Dictionary<string, SkillProfile>(StringComparer.Ordinal);
        if (skills is null)
        {
            return copy;
        }

        foreach (var pair in skills.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (pair.Key is null || pair.Value is null)
            {
                throw new ArgumentException("Skill keys and profiles must not be null.", nameof(skills));
            }

            copy[pair.Key] = pair.Value;
        }

        return copy;
    }

    private void RegisterBattleBlueprint(TimingContext ctx)
    {
        var facts = ctx.State.Facts;
        var registry = ctx.State.Registry;
        var tick = ctx.Battle.WorldTick;
        foreach (var unit in ctx.Battle.Units.OrderBy(item => item.Id))
        {
            var unitSubject = StateSubjects.Unit(unit.Id);
            registry.Register(new RegistryRecord(
                unitSubject, RegistryRecordKind.Entity, unitSubject, "kernel.match", tick, StateFactVisibility.Public), facts);

            if (unit.Dead || unit.Hp == 0)
            {
                facts.SetTruth(StateFactKind.Dead, unitSubject, true, "kernel.seed", "seeded-dead", tick, StateFactVisibility.Public);
            }

            registry.Register(new RegistryRecord(
                StateSubjects.ActionSlot(unit.Id, ActionLockSlot.Prep),
                RegistryRecordKind.ActionSlot, unitSubject, "baseline.prep", tick, StateFactVisibility.OwnerPrivate,
                LockSlot: ActionLockSlot.Prep), facts);
            registry.Register(new RegistryRecord(
                StateSubjects.ActionSlot(unit.Id, ActionLockSlot.Combat),
                RegistryRecordKind.ActionSlot, unitSubject, "baseline.combat", tick, StateFactVisibility.OwnerPrivate,
                LockSlot: ActionLockSlot.Combat), facts);

            foreach (var skillInstanceId in unit.CharacterSkillIds ?? [])
            {
                if (!_skills.TryGetValue(skillInstanceId, out var characterSkill))
                {
                    throw new InvalidOperationException(
                        $"Character {unit.Id} references unknown skill instance '{skillInstanceId}'.");
                }

                registry.Register(new RegistryRecord(
                    StateSubjects.CharacterSkillSource(unit.Id, skillInstanceId),
                    RegistryRecordKind.AbilitySource,
                    unitSubject,
                    "character.skill:" + skillInstanceId,
                    tick,
                    StateFactVisibility.OwnerPrivate,
                    AbilityKind: AbilitySourceKind.CharacterSkill,
                    Skill: characterSkill), facts);
            }

            foreach (var weapon in new[] { unit.Current, unit.Reserve })
            {
                if (weapon is null)
                {
                    continue;
                }

                registry.Register(new RegistryRecord(
                    StateSubjects.Weapon(unit.Id, weapon.InstanceId),
                    RegistryRecordKind.Weapon,
                    unitSubject,
                    "weapon.instance",
                    tick,
                    StateFactVisibility.OwnerPrivate,
                    WeaponInstance: weapon.InstanceId,
                    Revealed: weapon.Revealed), facts);
            }

            // Skill instances are registered against both concrete weapon instances so a
            // prep.switch can expose the newly-current weapon without synthesizing identities.
            // ActionSourceDeriver filters against UnitState.Current, so reserve skills are never
            // offered while that weapon remains in reserve.
            foreach (var weapon in new[] { unit.Current, unit.Reserve })
            {
                if (weapon is null) continue;
                foreach (var skillId in weapon.Profile.SkillIds ?? [])
                {
                    if (!_skills.TryGetValue(skillId, out var skill))
                    {
                        throw new InvalidOperationException(
                            $"Weapon '{weapon.Profile.Id}' references unknown skill '{skillId}'.");
                    }

                    registry.Register(new RegistryRecord(
                        StateSubjects.WeaponSkillSource(unit.Id, weapon.InstanceId, skillId),
                        RegistryRecordKind.AbilitySource,
                        unitSubject,
                        "weapon.skill:" + skillId,
                        tick,
                        StateFactVisibility.OwnerPrivate,
                        AbilityKind: AbilitySourceKind.WeaponSkill,
                        WeaponInstance: weapon.InstanceId,
                        Skill: skill), facts);
                }
            }
        }

        foreach (var pending in _pendingOrderAbilities.OrderBy(item => item.Owner).ThenBy(item => item.OrderId))
        {
            var unitSubject = StateSubjects.Unit(pending.Owner);
            registry.Register(new RegistryRecord(
                StateSubjects.OrderSource(pending.Owner, pending.OrderId),
                RegistryRecordKind.AbilitySource,
                unitSubject,
                "order.module",
                tick,
                StateFactVisibility.OwnerPrivate,
                AbilityKind: AbilitySourceKind.OrderSkill,
                OrderId: pending.OrderId), facts);
            // The installed order instance gets its own owner-private subject so its observed
            // execution stages accrue on a registered subject instead of being dynamically invented.
            registry.Register(new RegistryRecord(
                StateSubjects.OrderRun(pending.Owner, pending.OrderId),
                RegistryRecordKind.OrderExecution,
                unitSubject,
                "order.instance",
                tick,
                StateFactVisibility.OwnerPrivate,
                OrderId: pending.OrderId), facts);
        }
    }

    private static KernelCommandRecord CloneCommand(KernelCommandRecord command) => command with
    {
        Plan = command.Plan is null ? null : new KernelPlan(command.Plan.Steps),
    };
}
