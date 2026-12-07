using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 纯求解器：在模型快照上做阶段化 Dijkstra，代价=闸门载荷 + 工作台操作。
/// 无身份、无世界状态、无副作用；同一快照/订单/上限给同一计划。见 09-求解器与执行器。
/// </summary>
public static class ModelPlanner
{
    public static ModelPlan? Solve(ModelWorld world, int maxStates = 100_000)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (maxStates <= 0) throw new ArgumentOutOfRangeException(nameof(maxStates));

        var start = world.Initial.Clone();
        var queue = new PriorityQueue<ModelNode, int>();
        var best = new Dictionary<string, int>(StringComparer.Ordinal);
        var root = new ModelNode(start, null, null, 0);
        best[start.Key()] = 0;
        queue.Enqueue(root, 0);

        var expanded = 0;
        while (queue.TryDequeue(out var node, out var priority))
        {
            var key = node.State.Key();
            if (best.TryGetValue(key, out var known) && priority > known) continue;

            if (node.State.Phase == world.PhaseCount && IsGoal(world, node.State))
            {
                return Build(node);
            }

            if (expanded++ >= maxStates) return null;

            foreach (var (next, action) in Expand(world, node.State))
            {
                var cost = node.Cost + action.Cost;
                var nextKey = next.Key();
                if (best.TryGetValue(nextKey, out var existing) && existing <= cost) continue;

                best[nextKey] = cost;
                queue.Enqueue(new ModelNode(next, node, action, cost), cost);
            }
        }

        return null;
    }

    private static IEnumerable<(ModelState Next, ModelAction Action)> Expand(ModelWorld world, ModelState state)
    {
        if (state.Phase >= world.PhaseCount) yield break;

        if (state.Phase % 2 == 0)
        {
            var gateIndex = state.Phase / 2;
            var gate = world.Route[gateIndex];
            foreach (var payload in GatePayloads(world, state, gate, gateIndex))
            {
                var next = state.Clone();
                ApplyGate(next, gate, payload.Jars, payload.LiquidType, payload.LiquidCount);
                next.SetPhase(state.Phase + 1);
                yield return (next, new GateAction(
                    gateIndex,
                    gate.FromName,
                    gate.ToName,
                    payload.Jars,
                    payload.LiquidType,
                    payload.LiquidCount));
            }

            yield break;
        }

        var zone = world.OperationsZone(state.Phase);
        var bench = world.WorkbenchAt(zone);
        if (bench is not null)
        {
            foreach (var action in WorkbenchActions(state, zone, bench))
            {
                var next = state.Clone();
                ApplyWorkbench(next, action);
                yield return (next, action);
            }
        }

        var advanced = state.Clone();
        advanced.SetPhase(state.Phase + 1);
        yield return (advanced, new PhaseAdvanceAction(state.Phase, state.Phase + 1));
    }

    private static IEnumerable<(IReadOnlyDictionary<ModelJar, int> Jars, LiquidMark LiquidType, int LiquidCount)> GatePayloads(
        ModelWorld world,
        ModelState state,
        ModelBoundary gate,
        int gateIndex)
    {
        var liquidSpace = Math.Max(0, gate.LiquidCapacity - state.LiquidOccupancyOf(gate.ToZone));
        var liquidOptions = state.LiquidsOf(gate.FromZone)
            .Where(pair => pair.Value > 0 && gate.AcceptedLiquids.Contains(pair.Key)
                && LiquidDestinationAccepts(gate, state, pair.Key))
            .OrderBy(static pair => pair.Key)
            .ToArray();

        var sourceTypes = state.JarsOf(gate.FromZone)
            .Where(static pair => pair.Value > 0)
            .Select(static pair => pair.Key)
            .OrderBy(static jar => jar.Type.Shape.Value, StringComparer.Ordinal)
            .ThenBy(static jar => jar.Type.Liquid)
            .ThenBy(static jar => jar.Operated)
            .ToArray();

        if (gateIndex == world.Route.Count - 1)
        {
            sourceTypes = sourceTypes.Where(jar => world.Demand.ContainsKey(jar.Type)).ToArray();
        }

        var jarSpace = Math.Max(0, gate.JarCapacity - state.JarOccupancyOf(gate.ToZone));
        foreach (var jars in Subsets(state, gate.FromZone, sourceTypes, jarSpace))
        {
            yield return (jars, LiquidMark.Empty, 0);
            foreach (var (type, available) in liquidOptions)
            {
                var maxLiquid = Math.Min(available, liquidSpace);
                for (var count = 1; count <= maxLiquid; count++)
                    yield return (jars, type, count);
            }
        }
    }

    private static bool LiquidDestinationAccepts(ModelBoundary gate, ModelState state, LiquidMark sourceType)
    {
        if (gate.ToIsWorkbench)
        {
            var destinationTypes = state.LiquidsOf(gate.ToZone).Keys.ToArray();
            var configuredType = state.LiquidTypeOf(gate.ToZone);
            return destinationTypes.Length == 0
                ? configuredType == LiquidMark.Empty || configuredType == sourceType
                : destinationTypes.Length == 1 && destinationTypes.Contains(sourceType);
        }

        return true;
    }

    private static IEnumerable<IReadOnlyDictionary<ModelJar, int>> Subsets(
        ModelState state,
        int zone,
        IReadOnlyList<ModelJar> types,
        int space)
    {
        var current = new Dictionary<ModelJar, int>();

        IEnumerable<IReadOnlyDictionary<ModelJar, int>> Rec(int index, int remaining)
        {
            if (index == types.Count)
            {
                yield return new Dictionary<ModelJar, int>(current);
                yield break;
            }

            var type = types[index];
            var available = Math.Min(state.CountOf(zone, type), remaining);
            for (var count = 0; count <= available; count++)
            {
                if (count > 0) current[type] = count;
                foreach (var subset in Rec(index + 1, remaining - count)) yield return subset;
                if (count > 0) current.Remove(type);
            }
        }

        return Rec(0, space);
    }

    internal static void ApplyGate(
        ModelState state,
        ModelBoundary gate,
        IReadOnlyDictionary<ModelJar, int> jars,
        LiquidMark liquidType,
        int liquidCount)
    {
        foreach (var (jar, count) in jars)
        {
            state.RemoveJar(gate.FromZone, jar, count);
            state.AddJar(gate.ToZone, jar, count);
        }

        if (liquidCount > 0)
        {
            state.RemoveLiquid(gate.FromZone, liquidType, liquidCount);
            state.AddLiquid(gate.ToZone, liquidType, liquidCount);
        }
    }

    private static IEnumerable<WorkbenchAction> WorkbenchActions(ModelState state, int zone, ModelWorkbench bench)
    {
        var liquidType = state.LiquidTypeOf(zone);
        var stored = state.LiquidCountOf(zone);

        foreach (var (jar, _) in state.JarsOf(zone)
                     .Where(static pair => pair.Value > 0 && !pair.Key.Operated)
                     .OrderBy(static pair => pair.Key.Type.Shape.Value, StringComparer.Ordinal)
                     .ThenBy(static pair => pair.Key.Type.Liquid))
        {
            var type = jar.Type;

            if (bench.IsMainShape(type.Shape) && type.IsEmpty && stored > 0)
            {
                yield return new WorkbenchAction(
                    zone,
                    ZoneName(zone),
                    WorkbenchOperationKind.Fill,
                    jar,
                    new ModelJar(new JarType(type.Shape, liquidType), true),
                    1);
            }

            if (type.HasLiquid && type.Liquid == liquidType && stored < bench.LiquidCapacity)
            {
                yield return new WorkbenchAction(
                    zone,
                    ZoneName(zone),
                    WorkbenchOperationKind.Drain,
                    jar,
                    new ModelJar(new JarType(type.Shape, LiquidMark.Empty), true),
                    0);
            }

            if (type.HasLiquid && type.Liquid != liquidType) continue;
            if (type.IsEmpty && stored == 0) continue;

            var cost = type.IsEmpty ? 1 : 0;
            foreach (var targetShape in bench.ReshapeTargets(type.Shape))
            {
                if (targetShape.Equals(type.Shape)) continue;
                yield return new WorkbenchAction(
                    zone,
                    ZoneName(zone),
                    WorkbenchOperationKind.Reshape,
                    jar,
                    new ModelJar(new JarType(targetShape, LiquidMark.Empty), true),
                    cost);
            }
        }
    }

    internal static void ApplyWorkbench(ModelState state, WorkbenchAction action)
    {
        state.RemoveJar(action.Zone, action.Source, 1);
        state.AddJar(action.Zone, action.Target, 1);

        switch (action.Kind)
        {
            case WorkbenchOperationKind.Fill:
                state.RemoveLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
            case WorkbenchOperationKind.Drain:
                state.AddLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
            case WorkbenchOperationKind.Reshape when action.LiquidCost == 1:
                state.RemoveLiquid(action.Zone, state.LiquidTypeOf(action.Zone), 1);
                break;
        }
    }

    private static string ZoneName(int zone) => zone switch
    {
        ModelState.Resource => "资源区",
        ModelState.Main => "主工作台",
        ModelState.Secondary => "从工作台",
        ModelState.Order => "订单区",
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    private static bool IsGoal(ModelWorld world, ModelState state)
    {
        if (state.Phase != world.PhaseCount) return false;

        foreach (var (type, required) in world.Demand)
        {
            var delivered = state.JarsOf(ModelState.Order)
                .Where(pair => pair.Key.Type == type)
                .Sum(pair => pair.Value);
            if (delivered < required) return false;
        }

        return true;
    }

    private static ModelPlan Build(ModelNode node)
    {
        var actions = new List<ModelAction>();
        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            if (current.Action is not null) actions.Add(current.Action);
        }

        actions.Reverse();
        return new ModelPlan(actions, node.Cost);
    }

    private sealed class ModelNode(ModelState state, ModelNode? parent, ModelAction? action, int cost)
    {
        public ModelState State { get; } = state;

        public ModelNode? Parent { get; } = parent;

        public ModelAction? Action { get; } = action;

        public int Cost { get; } = cost;
    }
}
