using System.Collections.ObjectModel;
using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>模型计划中的一步；代价按设计的事件计算。</summary>
internal abstract record ModelAction(int Cost)
{
    public abstract string Describe();
}

/// <summary>
/// 一次放闸：订单领域的一次过程事件。它把源区的一组 jar 与散装液交给目的区；
/// 执行器内部逐只/逐份调用区转移，但观察上仍是一个事件。代价=载荷件数（Jar 数 + 散装液份数）。
/// 空放闸代价 0；部分放闸的代价按实际成功件数由执行器记录。
/// </summary>
internal sealed record GateAction : ModelAction
{
    public GateAction(
        int gateIndex,
        string from,
        string to,
        IReadOnlyDictionary<ModelJar, int> jars,
        LiquidMark liquidType,
        int liquidCount)
        : base((jars ?? throw new ArgumentNullException(nameof(jars))).Values.Sum() + liquidCount)
    {
        GateIndex = gateIndex;
        From = from;
        To = to;
        Jars = new ReadOnlyDictionary<ModelJar, int>(new Dictionary<ModelJar, int>(jars));
        LiquidType = liquidType;
        LiquidCount = liquidCount;
    }

    public int GateIndex { get; }
    public string From { get; }
    public string To { get; }
    public IReadOnlyDictionary<ModelJar, int> Jars { get; }
    public LiquidMark LiquidType { get; }
    public int LiquidCount { get; }

    public override string Describe()
    {
        var jarText = Jars.Count == 0
            ? "空"
            : string.Join(", ", Jars
                .OrderBy(static pair => pair.Key.Type.TypeId.Value.ToString("D10"), StringComparer.Ordinal)
                .ThenBy(static pair => pair.Key.Type.Liquid)
                .ThenBy(static pair => pair.Key.Operated)
                .Select(static pair => $"{pair.Key}×{pair.Value}"));
        var liquidText = LiquidCount == 0 ? string.Empty : $"；液体 {LiquidType}×{LiquidCount}";
        return $"闸门{GateIndex + 1} {From}→{To}：{jarText}{liquidText}（代价 {Cost}）";
    }
}

/// <summary>工作台对一只 jar 的一次操作；目标 jar 已被标记为“操作过”。</summary>
internal sealed record WorkbenchAction(
    int Zone,
    string ZoneName,
    WorkbenchOperationKind Kind,
    ModelJar Source,
    ModelJar Target,
    int LiquidCost) : ModelAction(1)
{
    public override string Describe() => $"{ZoneName} {Kind}：{Source} → {Target}";
}

/// <summary>从一个阶段推进到下一个阶段；不占事件代价。</summary>
internal sealed record PhaseAdvanceAction(int FromPhase, int ToPhase) : ModelAction(0)
{
    public override string Describe() => $"推进阶段 {FromPhase} → {ToPhase}";
}

/// <summary>模型找到的计划；Cost = 放闸载荷件数 + 工作台操作数。</summary>
internal sealed class ModelPlan
{
    public ModelPlan(IReadOnlyList<ModelAction> actions, int cost)
    {
        ArgumentNullException.ThrowIfNull(actions);
        Actions = Array.AsReadOnly(actions.ToArray());
        Cost = cost;
    }

    public IReadOnlyList<ModelAction> Actions { get; }

    public int Cost { get; }

    public int GateCount => Actions.Count(static action => action is GateAction);

    public int OperationCount => Actions.Count(static action => action is WorkbenchAction);

    public override string ToString() =>
        $"代价 {Cost}（闸门事件 {GateCount}，操作 {OperationCount}）\n" +
        string.Join("\n", Actions.Select(static action => action.Describe()));
}
