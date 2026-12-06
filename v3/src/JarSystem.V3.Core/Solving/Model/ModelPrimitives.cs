using System.Collections.ObjectModel;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>模型中的一只 jar：类型 + 是否已经历过一次工作台操作。</summary>
public readonly record struct ModelJar(JarType Type, bool Operated)
{
    public override string ToString() => Operated ? $"{Type}*" : Type.ToString();
}

/// <summary>工作台的模型快照：只保留操作需要的形状集与容量；不调用领域对象。</summary>
public sealed class ModelWorkbench
{
    private readonly HashSet<ShapeId> _main;
    private readonly HashSet<ShapeId> _extra;
    private readonly HashSet<LiquidMark> _accepted;
    private readonly ReadOnlySet<ShapeId> _mainView;
    private readonly ReadOnlySet<ShapeId> _extraView;
    private readonly ReadOnlySet<LiquidMark> _acceptedView;

    public ModelWorkbench(
        int jarCapacity,
        int liquidCapacity,
        IEnumerable<ShapeId> mainShapes,
        IEnumerable<ShapeId> extraShapes,
        IEnumerable<LiquidMark> acceptedLiquids)
    {
        ArgumentNullException.ThrowIfNull(mainShapes);
        ArgumentNullException.ThrowIfNull(extraShapes);
        ArgumentNullException.ThrowIfNull(acceptedLiquids);

        JarCapacity = jarCapacity;
        LiquidCapacity = liquidCapacity;
        _main = [.. mainShapes];
        _extra = [.. extraShapes];
        _accepted = [.. acceptedLiquids];
        _mainView = new ReadOnlySet<ShapeId>(_main);
        _extraView = new ReadOnlySet<ShapeId>(_extra);
        _acceptedView = new ReadOnlySet<LiquidMark>(_accepted);
    }

    public int JarCapacity { get; }

    public int LiquidCapacity { get; }

    public IReadOnlySet<ShapeId> MainShapes => _mainView;

    public IReadOnlySet<ShapeId> ExtraShapes => _extraView;

    public IReadOnlySet<LiquidMark> AcceptedLiquids => _acceptedView;

    public static ModelWorkbench? From(Workbench? workbench)
    {
        if (workbench is null) return null;
        return new ModelWorkbench(
            workbench.JarCapacity,
            workbench.LiquidCapacity,
            workbench.MainShapes,
            workbench.ExtraShapes,
            workbench.AcceptedLiquids);
    }

    public bool IsMainShape(ShapeId shape) => _main.Contains(shape);

    public IReadOnlyList<ShapeId> ReshapeTargets(ShapeId source)
    {
        if (_main.Contains(source))
        {
            return _extra.Concat(_main.Where(shape => !shape.Equals(source))).ToArray();
        }

        return _main.ToArray();
    }
}

/// <summary>
/// 模型中的一条路线边界：从源区到目的区，目的区容量/接受液性。
/// 它不是阀门对象，只是订单领域路径上相邻两区的快照。
/// </summary>
public sealed record ModelBoundary
{
    public ModelBoundary(
        int fromZone,
        int toZone,
        string fromName,
        string toName,
        int jarCapacity,
        int liquidCapacity,
        IReadOnlySet<LiquidMark> acceptedLiquids,
        bool toIsWorkbench,
        WorkbenchId? fromWorkbenchId = null,
        WorkbenchId? toWorkbenchId = null)
    {
        FromZone = fromZone;
        ToZone = toZone;
        FromName = fromName;
        ToName = toName;
        JarCapacity = jarCapacity;
        LiquidCapacity = liquidCapacity;
        AcceptedLiquids = new ReadOnlySet<LiquidMark>(new HashSet<LiquidMark>(acceptedLiquids));
        ToIsWorkbench = toIsWorkbench;
        FromWorkbenchId = fromWorkbenchId;
        ToWorkbenchId = toWorkbenchId;
    }

    public int FromZone { get; }
    public int ToZone { get; }
    public string FromName { get; }
    public string ToName { get; }
    public int JarCapacity { get; }
    public int LiquidCapacity { get; }
    public IReadOnlySet<LiquidMark> AcceptedLiquids { get; }
    public bool ToIsWorkbench { get; }

    /// <summary>源端的工作台身份；源端不是工作台时为 null。</summary>
    public WorkbenchId? FromWorkbenchId { get; }

    /// <summary>目的端的工作台身份；目的端不是工作台时为 null。</summary>
    public WorkbenchId? ToWorkbenchId { get; }
}
