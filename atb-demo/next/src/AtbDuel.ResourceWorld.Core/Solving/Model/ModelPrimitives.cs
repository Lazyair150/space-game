using System.Collections.ObjectModel;
using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>模型中的一只 jar：类型 + 是否已经历过一次工作台操作。</summary>
internal readonly record struct ModelJar(JarType Type, bool Operated)
{
    public override string ToString() => Operated ? $"{Type}*" : Type.ToString();
}

/// <summary>工作台的模型快照：只保留操作需要的形状集与容量；不调用领域对象。</summary>
internal sealed class ModelWorkbench
{
    private readonly HashSet<JarTypeId> _main;
    private readonly HashSet<JarTypeId> _extra;
    private readonly HashSet<LiquidMark> _accepted;
    private readonly ReadOnlySet<JarTypeId> _mainView;
    private readonly ReadOnlySet<JarTypeId> _extraView;
    private readonly ReadOnlySet<LiquidMark> _acceptedView;
    private readonly IReadOnlySet<ShapeId> _legacyMainView;
    private readonly IReadOnlySet<ShapeId> _legacyExtraView;

    /// <summary>兼容旧 ShapeId 构造入口。</summary>
    public ModelWorkbench(
        int jarCapacity,
        int liquidCapacity,
        IEnumerable<ShapeId> mainShapes,
        IEnumerable<ShapeId> extraShapes,
        IEnumerable<LiquidMark> acceptedLiquids)
        : this(
            jarCapacity,
            liquidCapacity,
            mainShapes?.Select(id => (JarTypeId)id) ?? throw new ArgumentNullException(nameof(mainShapes)),
            extraShapes?.Select(id => (JarTypeId)id) ?? throw new ArgumentNullException(nameof(extraShapes)),
            acceptedLiquids)
    {
    }

    public ModelWorkbench(
        int jarCapacity,
        int liquidCapacity,
        IEnumerable<JarTypeId> mainTypeIds,
        IEnumerable<JarTypeId> extraTypeIds,
        IEnumerable<LiquidMark> acceptedLiquids)
    {
        ArgumentNullException.ThrowIfNull(mainTypeIds);
        ArgumentNullException.ThrowIfNull(extraTypeIds);
        ArgumentNullException.ThrowIfNull(acceptedLiquids);

        JarCapacity = jarCapacity;
        LiquidCapacity = liquidCapacity;
        _main = [.. mainTypeIds];
        _extra = [.. extraTypeIds];
        _accepted = [.. acceptedLiquids];
        _mainView = new ReadOnlySet<JarTypeId>(_main);
        _extraView = new ReadOnlySet<JarTypeId>(_extra);
        _acceptedView = new ReadOnlySet<LiquidMark>(_accepted);
        _legacyMainView = new ReadOnlySet<ShapeId>(_main.Select(id => (ShapeId)id).ToHashSet());
        _legacyExtraView = new ReadOnlySet<ShapeId>(_extra.Select(id => (ShapeId)id).ToHashSet());
    }

    public int JarCapacity { get; }

    public int LiquidCapacity { get; }

    public IReadOnlySet<JarTypeId> MainTypeIds => _mainView;

    public IReadOnlySet<JarTypeId> ExtraTypeIds => _extraView;

    /// <summary>兼容旧 ShapeId 视图。</summary>
    public IReadOnlySet<ShapeId> MainShapes => _legacyMainView;

    /// <summary>兼容旧 ShapeId 视图。</summary>
    public IReadOnlySet<ShapeId> ExtraShapes => _legacyExtraView;

    public IReadOnlySet<LiquidMark> AcceptedLiquids => _acceptedView;

    public static ModelWorkbench? From(Workbench? workbench)
    {
        if (workbench is null) return null;
        return new ModelWorkbench(
            workbench.JarCapacity,
            workbench.LiquidCapacity,
            workbench.MainTypeIds,
            workbench.ExtraTypeIds,
            workbench.AcceptedLiquids);
    }

    public bool IsMainTypeId(JarTypeId typeId) => _main.Contains(typeId);

    public bool IsMainShape(ShapeId shape) => IsMainTypeId((JarTypeId)shape);

    public IReadOnlyList<JarTypeId> ReshapeTargetTypeIds(JarTypeId source)
    {
        if (_main.Contains(source))
        {
            return _extra.Concat(_main.Where(typeId => !typeId.Equals(source))).ToArray();
        }

        return _main.ToArray();
    }

    public IReadOnlyList<ShapeId> ReshapeTargets(ShapeId source) =>
        ReshapeTargetTypeIds((JarTypeId)source).Select(typeId => (ShapeId)typeId).ToArray();
}

/// <summary>
/// 模型中的一条路线边界：从源区到目的区，目的区容量/接受液性。
/// 它不是阀门对象，只是订单领域路径上相邻两区的快照。
/// </summary>
internal sealed record ModelBoundary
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
