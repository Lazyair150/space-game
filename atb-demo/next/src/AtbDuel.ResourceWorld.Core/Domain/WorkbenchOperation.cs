namespace AtbDuel.ResourceWorld.Core.Domain;

internal enum WorkbenchOperationKind
{
    Fill,
    Drain,
    Reshape,
}

/// <summary>工作台对单只 Jar 的一次操作；改形以 JarTypeId 标识目标类型。</summary>
internal readonly record struct WorkbenchOperation
{
    public WorkbenchOperation(WorkbenchOperationKind kind, JarTypeId? targetTypeId = null)
    {
        Kind = kind;
        TargetTypeId = targetTypeId;
    }

    /// <summary>兼容旧 ShapeId 直接构造入口；null/default 仍由可选 JarTypeId 参数表示。</summary>
    public WorkbenchOperation(WorkbenchOperationKind kind, ShapeId targetShape)
        : this(kind, targetTypeId: (JarTypeId)targetShape)
    {
    }

    public WorkbenchOperationKind Kind { get; }

    public JarTypeId? TargetTypeId { get; }

    /// <summary>兼容旧 ShapeId 投影；新增逻辑应使用 TargetTypeId。</summary>
    public ShapeId? TargetShape => TargetTypeId is { } typeId ? (ShapeId)typeId : null;

    public static WorkbenchOperation Fill() => new(WorkbenchOperationKind.Fill);

    public static WorkbenchOperation Drain() => new(WorkbenchOperationKind.Drain);

    public static WorkbenchOperation Reshape(JarTypeId target) =>
        new(WorkbenchOperationKind.Reshape, target);

    public static WorkbenchOperation Reshape(ShapeId target) =>
        new(WorkbenchOperationKind.Reshape, (JarTypeId)target);

    public override string ToString() => Kind == WorkbenchOperationKind.Reshape
        ? $"{Kind}->{TargetTypeId}"
        : Kind.ToString();
}
