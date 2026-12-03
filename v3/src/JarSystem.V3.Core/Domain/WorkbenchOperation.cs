namespace JarSystem.V3.Core.Domain;

public enum WorkbenchOperationKind
{
    Fill,
    Drain,
    Reshape,
}

/// <summary>工作台对单只 jar 的一次操作；改形带目标形状。</summary>
public readonly record struct WorkbenchOperation(WorkbenchOperationKind Kind, ShapeId? TargetShape = null)
{
    public static WorkbenchOperation Fill() => new(WorkbenchOperationKind.Fill);

    public static WorkbenchOperation Drain() => new(WorkbenchOperationKind.Drain);

    public static WorkbenchOperation Reshape(ShapeId target) => new(WorkbenchOperationKind.Reshape, target);

    public override string ToString() => Kind == WorkbenchOperationKind.Reshape
        ? $"{Kind}->{TargetShape}"
        : Kind.ToString();
}
