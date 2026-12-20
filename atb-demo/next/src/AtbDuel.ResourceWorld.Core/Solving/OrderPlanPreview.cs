using System.Collections.ObjectModel;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// 订单规划只读结果（ADR-0023）：一次与启动相同的只读预检得到的模型路线、计划动作与
/// 资源需求。它不持有可推进的 Execution；Runtime 预览只读取本对象，真正启动时才创建 Execution。
/// </summary>
internal sealed class OrderPlanPreview
{
    private readonly World _world;
    private readonly OrderDemand _order;
    private readonly ModelWorld _model;
    private readonly ModelPlan _plan;
    private readonly ModelFeasibilityPath _rulePath;
    private readonly ExecutionResourceBindings _resources;
    private readonly ReadOnlyCollection<(Zone Zone, JarType Type)> _lockedJars;
    private readonly ReadOnlyCollection<(Zone Zone, LiquidMark Type, int Count)> _liquidReservations;
    private bool _consumed;

    private OrderPlanPreview(
        World world,
        OrderDemand order,
        ModelWorld model,
        ModelPlan plan,
        ModelFeasibilityPath rulePath,
        ExecutionResourceBindings resources,
        ReadOnlyCollection<(Zone Zone, JarType Type)> lockedJars,
        ReadOnlyCollection<(Zone Zone, LiquidMark Type, int Count)> liquidReservations)
    {
        _world = world;
        _order = order;
        _model = model;
        _plan = plan;
        _rulePath = rulePath;
        _resources = resources;
        _lockedJars = lockedJars;
        _liquidReservations = liquidReservations;
    }

    /// <summary>
    /// 完成与启动相同的只读预检：主/从工作台槽位可用、因子化规则空间选路、
    /// 模型/计划物化与初始锁定/液体预留计划。不写入 World。
    /// </summary>
    internal static OrderPlanPreview Prepare(
        World world,
        OrderDemand order,
        ModelFeasibilityPath? selectedPath = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(order);

        if (world.Main.Workbench is null)
        {
            throw new InvalidOperationException("订单不可行：主工作台槽位为空，A/B 路线都不可行。");
        }

        if (order.Type == OrderType.B && world.Secondary.Workbench is null)
        {
            throw new InvalidOperationException("订单不可行：从工作台槽位为空，B 路线不可行。");
        }

        var currentRuleSpace = ModelPlanner.BuildRuleSpace(world, order);
        ModelFeasibilityPath? rulePath;
        if (selectedPath is not null)
        {
            // Monitor 已经在规则空间中选出具体路径。执行器只复核路径本身，
            // 不再重新枚举全部规则路径，也不要求该路径出现在枚举上限之前。
            if (selectedPath.Jars.Any(jar => jar.IsHelper && jar.SourceType.Shape.Id == 0) ||
                !currentRuleSpace.ContainsPath(selectedPath) ||
                !selectedPath.MatchesOrder(order) ||
                !selectedPath.Matches(world))
            {
                throw new InvalidOperationException(
                    "监视器选中的规则路径不属于当前工作台规则、包含未绑定的辅助 Jar 类型、与订单不一致，或当前资源已不再满足该路径。");
            }

            rulePath = selectedPath;
        }
        else
        {
            // 直接启动也使用因子化规则空间；旧 Solve 仅保留为诊断/对照接口。
            rulePath = ModelPlanner.FindBestMatchingPath(world, order, currentRuleSpace);
            if (rulePath is null)
            {
                throw new InvalidOperationException(
                    currentRuleSpace.Rejection ??
                    "订单当前不可执行：当前库存无法满足因子化规则空间中的任何组合。");
            }
        }

        var model = ModelWorld.From(world, order);
        var plan = rulePath.BuildPlan(model, world);
        var resources = new ExecutionResourceBindings(world, model, plan, rulePath);
        resources.PlanInitialJars();
        resources.LinkOperationTargets();
        resources.PlanLiquidReservations();

        var lockedJars = new ReadOnlyCollection<(Zone Zone, JarType Type)>(
            resources.Locked.Select(jar => (Zone: world.ZoneOf(jar), Type: jar.Type)).ToArray());
        var liquidReservations = new ReadOnlyCollection<(Zone Zone, LiquidMark Type, int Count)>(
            resources.PlannedReservations.ToArray());
        return new OrderPlanPreview(world, order, model, plan, rulePath, resources, lockedJars, liquidReservations);
    }

    /// <summary>只读预览使用的模型路线；模型不持有宿主可变对象。</summary>
    internal ModelWorld Model => _model;

    internal ModelPlan Plan => _plan;

    internal int TotalJars => _order.TotalJars;

    /// <summary>只读预检选中的初始 Jar；不会给 Jar 写入 ExecutionId。</summary>
    internal IReadOnlyList<(Zone Zone, JarType Type)> LockedJars => _lockedJars;

    /// <summary>只读预检计算出的启动时液体预留需求；尚未真正预留。</summary>
    internal IReadOnlyList<(Zone Zone, LiquidMark Type, int Count)> LiquidReservations => _liquidReservations;

    /// <summary>真正启动时把规划结果交给 Execution；一个规划结果只能创建一次执行。</summary>
    internal Execution CreateExecution(Action<ExecutionEvent>? onEvent = null)
    {
        if (_consumed)
        {
            throw new InvalidOperationException("规划预览已用于启动，不能重复创建执行。");
        }

        _consumed = true;
        return new Execution(_world, _order, _model, _plan, _rulePath, _resources, onEvent);
    }
}
