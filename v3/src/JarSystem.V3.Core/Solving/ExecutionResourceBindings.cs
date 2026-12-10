using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving.Model;

namespace JarSystem.V3.Core.Solving;

/// <summary>
/// 单次 Execution 的资源绑定上下文。
/// 它只拥有“本次过程选择了哪些真实 Jar、模型 lineage 如何映射、哪些区/液性需要预留”的局部计划状态；
/// 真实库存、锁戳和 Reservation 数量仍由 World/Zone 持有。
/// </summary>
internal sealed class ExecutionResourceBindings
{
    private readonly World _world;
    private readonly ModelWorld _model;
    private readonly ModelPlan _plan;
    private readonly ModelFeasibilityPath _rulePath;
    private readonly List<Jar> _locked = [];
    private readonly ReadOnlyCollection<Jar> _lockedView;
    private readonly ReadOnlyCollection<(Zone Zone, LiquidMark Type, int Count)> _plannedReservationsView;
    private readonly ReadOnlyCollection<LiquidReservationChange> _terminalReservationChangesView;
    private readonly ReadOnlyCollection<JarLockChange> _terminalJarLockChangesView;
    private readonly Dictionary<ModelJar, List<Jar>> _map = new();
    private readonly Dictionary<ModelJarLineage, Jar> _lineageJars =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ModelJarLineage> _linkedLineages =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Jar> _operated = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Zone Zone, LiquidMark Type, int Count)> _plannedReservations = [];
    private readonly List<LiquidReservationChange> _terminalReservationChanges = [];
    private readonly List<JarLockChange> _terminalJarLockChanges = [];

    public ExecutionResourceBindings(
        World world,
        ModelWorld model,
        ModelPlan plan,
        ModelFeasibilityPath rulePath)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _rulePath = rulePath ?? throw new ArgumentNullException(nameof(rulePath));
        _lockedView = _locked.AsReadOnly();
        _plannedReservationsView = _plannedReservations.AsReadOnly();
        _terminalReservationChangesView = _terminalReservationChanges.AsReadOnly();
        _terminalJarLockChangesView = _terminalJarLockChanges.AsReadOnly();
    }

    internal IReadOnlyList<Jar> Locked => _lockedView;
    internal IReadOnlyList<(Zone Zone, LiquidMark Type, int Count)> PlannedReservations => _plannedReservationsView;
    internal IReadOnlyList<LiquidReservationChange> TerminalReservationChanges => _terminalReservationChangesView;
    internal IReadOnlyList<JarLockChange> TerminalJarLockChanges => _terminalJarLockChangesView;

    internal bool HasMapping(ModelJar key) => _map.ContainsKey(key);

    internal bool TryGetMappedJars(ModelJar key, out IReadOnlyList<Jar> jars)
    {
        if (_map.TryGetValue(key, out var mapped))
        {
            jars = mapped;
            return true;
        }

        jars = Array.Empty<Jar>();
        return false;
    }

    internal Jar? FindWorkbenchOperationSource(ModelJar sourceKey, ModelJar targetKey, Zone zone)
    {
        if (!_map.TryGetValue(sourceKey, out var sources))
        {
            return null;
        }

        return _map.TryGetValue(targetKey, out var linkedTargets)
            ? sources.FirstOrDefault(jar =>
                zone.Jars.Contains(jar) && !_operated.Contains(jar) && linkedTargets.Contains(jar))
            : sources.FirstOrDefault(jar => zone.Jars.Contains(jar) && !_operated.Contains(jar));
    }

    internal bool IsOperated(Jar jar) => _operated.Contains(jar);

    internal void MarkOperated(Jar jar) => _operated.Add(jar);

    internal void RecordWorkbenchOperation(Jar jar, ModelJar plannedTarget, bool postconditionSatisfied)
    {
        _operated.Add(jar);
        AddMapping(plannedTarget, jar);

        if (postconditionSatisfied)
        {
            return;
        }

        if (_map.TryGetValue(plannedTarget, out var plannedTargets))
        {
            plannedTargets.Remove(jar);
        }

        AddMapping(new ModelJar(jar.Type, Operated: true), jar);
    }

    internal void RemoveDelivered(IEnumerable<Jar> delivered)
    {
        var deliveredSet = delivered.ToHashSet(ReferenceEqualityComparer.Instance);
        _locked.RemoveAll(deliveredSet.Contains);
    }

    internal void RecordDeliveredJarLockChanges(IEnumerable<Jar> delivered, int executionId, Zone zone)
    {
        _terminalJarLockChanges.AddRange(delivered.Select(jar =>
            new JarLockChange(jar, zone.Name, executionId, null)));
    }

    internal void ClearPlannedReservations() => _plannedReservations.Clear();

    private void AddMapping(ModelJar key, Jar jar)
    {
        if (!_map.TryGetValue(key, out var mapped))
        {
            mapped = new List<Jar>();
            _map[key] = mapped;
        }

        if (!mapped.Contains(jar))
        {
            mapped.Add(jar);
        }
    }

        internal ExpansionResult BuildLockExpansion(int executionId)
        {
            var ops = new List<PrimitiveOp> { new AssignExecutionIdOp(executionId) };
            ops.AddRange(_locked.Select(jar => new ExecutionStampOp(jar, executionId)));
            ops.AddRange(_plannedReservations.Select(reservation =>
                new LiquidReserveOp(reservation.Zone, reservation.Type, reservation.Count, executionId)));
    
            return new ExpansionResult(
                ops,
                [new FactCandidate(nameof(ExecutionBoundFact), null)],
                Partial: false,
                StopReason.None,
                [
                    new ReadDependency(DependencyKind.ZoneJarCount, "locked-jars", _locked.Count),
                    new ReadDependency(DependencyKind.ZoneLiquidCount, "planned-reservations", _plannedReservations.Count),
                ]);
        }

        internal void PlanInitialJars()
        {
            // 只锁规则路径明确要求的初始来源 Jar；同类型但不属于该路径的库存不应被占用。
            foreach (var group in _rulePath.Jars.GroupBy(jar => (jar.SourceZone, jar.SourceType)))
            {
                var zone = ZoneByIndex(group.Key.SourceZone);
                var key = new ModelJar(group.Key.SourceType, Operated: false);
                var required = group.Count();
                var selected = zone.Jars
                    .Where(jar => jar.ExecutionId is null && jar.Type == group.Key.SourceType)
                    .Take(required)
                    .ToArray();
    
                if (selected.Length != required)
                {
                    throw new InvalidOperationException(
                        $"规则路径需要 {required} 只 {key}（{zone.Name}），当前只有 {selected.Length} 只可用。");
                }
    
                if (!_map.TryGetValue(key, out var mapped))
                {
                    mapped = new List<Jar>();
                    _map[key] = mapped;
                }
    
                var lineages = group.ToArray();
                for (var index = 0; index < lineages.Length; index++)
                {
                    var jar = selected[index];
                    _locked.Add(jar);
                    mapped.Add(jar);
                    _lineageJars.Add(lineages[index], jar);
                }
            }
        }

        internal void PlanLiquidReservations()
        {
            _plannedReservations.Clear();
            // 预留按 (区, 液性) 分账：资源区可同时持有 Yin/Yang，不能用单液种总量判断。
            var remaining = new Dictionary<(Zone Zone, LiquidMark Type), int>();
    
            int Available(Zone zone, LiquidMark type) =>
                remaining.TryGetValue((zone, type), out var value) ? value : zone.AvailableLiquidCountFor(type);
    
            void Take(Zone zone, LiquidMark type, int amount) =>
                remaining[(zone, type)] = Available(zone, type) - amount;
    
            // 预留所有闸门在源区已经可用的散装液；后续闸门依赖前面闸门搬来的液体，
            // 在 GateTransfer 成功到达目的区后再补预留（预留跟随液体跨区）。
            foreach (var gate in _plan.Actions
                         .OfType<GateAction>()
                         .Where(gate => gate.LiquidCount > 0))
            {
                var source = ZoneByIndex(_model.Route[gate.GateIndex].FromZone);
                var amount = Math.Min(gate.LiquidCount, Available(source, gate.LiquidType));
                if (amount <= 0)
                {
                    // 这份液可能由更早的闸门搬入，届时在到达后补预留。
                    continue;
                }
    
                _plannedReservations.Add((source, gate.LiquidType, amount));
                Take(source, gate.LiquidType, amount);
            }
    
            foreach (var group in _plan.Actions
                         .OfType<WorkbenchAction>()
                         .Where(operation => operation.LiquidCost > 0)
                         .GroupBy(operation => operation.Zone))
            {
                var zone = ZoneByIndex(group.Key);
                var liquidType = zone.LiquidStocks.Count == 1
                    ? zone.LiquidStocks.Keys.Single()
                    : zone.StoredLiquidType;
                var amount = Math.Min(group.Sum(operation => operation.LiquidCost), Available(zone, liquidType));
                if (amount <= 0)
                {
                    continue;
                }
    
                if (liquidType == LiquidMark.Empty)
                {
                    throw new InvalidOperationException(
                        $"执行需要预留 {amount} 份工作台存量液（{zone.Name}），但该区没有存量液。");
                }
    
                _plannedReservations.Add((zone, liquidType, amount));
                Take(zone, liquidType, amount);
            }
        }

        internal void CaptureAndReleaseLiquidReservations(int? executionId, WorldTransitionScope? scope = null)
        {
            if (executionId is not { } id) return;
            foreach (var zone in new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order })
            {
                var details = zone.LiquidReservationDetailsSnapshot()
                    .Where(pair => pair.Key.ExecutionId == id && pair.Value > 0).ToArray();
                foreach (var detail in details)
                    _terminalReservationChanges.Add(new LiquidReservationChange(zone, detail.Key.Type, 0, 0, detail.Value, 0));
                zone.ReleaseAllLiquidReservations(id, scope);
            }
        }

        internal void LinkOperationTargets()
        {
            foreach (var operation in _plan.Actions.OfType<WorkbenchAction>())
            {
                var lineage = _rulePath.Operations.FirstOrDefault(candidate =>
                    !_linkedLineages.Contains(candidate) &&
                    candidate.OperationZone == operation.Zone &&
                    candidate.SourceType == operation.Source.Type &&
                    candidate.TargetType == operation.Target.Type &&
                    candidate.OperationKind == operation.Kind);
                if (lineage is null || !_lineageJars.TryGetValue(lineage, out var source))
                {
                    throw new InvalidOperationException(
                        $"操作 {operation.Describe()} 无法关联到规则路径中的初始 Jar。");
                }
    
                if (!_map.TryGetValue(operation.Target, out var targets))
                {
                    targets = new List<Jar>();
                    _map[operation.Target] = targets;
                }
    
                targets.Add(source);
                _linkedLineages.Add(lineage);
            }
        }

        internal void ReleaseLocked(int? executionId, WorldTransitionScope scope)
        {
            foreach (var jar in _locked)
            {
                if (jar.ExecutionId != executionId)
                {
                    continue;
                }
    
                var zone = new[] { _world.Resource, _world.Main, _world.Secondary, _world.Order }
                    .FirstOrDefault(candidate => candidate.Jars.Contains(jar));
                if (zone is not null)
                {
                    _terminalJarLockChanges.Add(new JarLockChange(jar, zone.Name, executionId, null));
                }
    
                jar.ExecutionId = null;
            }
    
            MarkLockedZones(scope);
            CaptureAndReleaseLiquidReservations(executionId, scope);
            _locked.Clear();
            _map.Clear();
        }

        internal void MarkLockedZones(WorldTransitionScope scope)
        {
            var touched = new HashSet<Zone>();
            foreach (var jar in _locked)
            {
                if (_world.Resource.Jars.Contains(jar)) touched.Add(_world.Resource);
                else if (_world.Main.Jars.Contains(jar)) touched.Add(_world.Main);
                else if (_world.Secondary.Jars.Contains(jar)) touched.Add(_world.Secondary);
                else if (_world.Order.Jars.Contains(jar)) touched.Add(_world.Order);
            }
    
            foreach (var zone in touched)
            {
                scope.MarkChanged(zone);
            }
        }

        private Zone ZoneByIndex(int index) => index switch
        {
            ModelState.Resource => _world.Resource,
            ModelState.Main => _world.Main,
            ModelState.Secondary => _world.Secondary,
            ModelState.Order => _world.Order,
            _ => throw new InvalidOperationException($"未知的区索引 {index}。"),
        };
}
