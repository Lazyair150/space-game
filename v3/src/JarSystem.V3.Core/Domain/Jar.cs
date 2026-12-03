namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 一只罐子。类型可变：工作台操作在原地改属性，罐子本身不换对象。
/// <see cref="ExecutionId"/> 只表示被哪次执行占用，不是身份、不做回放；执行结束清空。
/// </summary>
public sealed class Jar
{
    public Jar(JarType type)
    {
        Type = type;
    }

    public JarType Type { get; internal set; }

    public int? ExecutionId { get; internal set; }

    public bool IsOccupied => ExecutionId is not null;

    public override string ToString() => IsOccupied ? $"{Type}#exec{ExecutionId}" : Type.ToString();
}
