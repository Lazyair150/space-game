namespace AtbDuel.Characters;

/// <summary>
/// 概念层的身份种类。每个个体恰好属于一种身份类型；每种类型
/// 都有自己的强类型身份结构（规则 L7：模板 ID、个体 ID、席位和
/// 对局局部句柄不得共用同一类型）。
/// </summary>
public enum ConceptKind
{
    Character = 0,
    Weapon = 1,
    Armor = 2,
    Skill = 3,
    Module = 4,
}

/// <summary>
/// 五面元模型中的身份面：指向一个具体个体的稳定句柄。
/// 由强类型身份结构实现（绝不由模板或上下文句柄实现）。
/// </summary>
public interface IConceptIdentity
{
    ConceptKind Kind { get; }

    string Value { get; }
}

/// <summary>
/// 五面元模型中的模板面：描述某一类事物是什么的只读共享定义。
/// 模板不持有运行时状态，也不会进入上下文（规则 L1/L3）。
/// </summary>
public interface IConceptTemplate
{
    ConceptKind Kind { get; }

    string DefinitionId { get; }
}

/// <summary>
/// 指向概念个体的强类型句柄。句柄只携带身份，不会跨层复制
/// 状态或派生属性（规则 L3/L6）。
/// </summary>
public readonly record struct ConceptRef(ConceptKind Kind, string InstanceId, string? DefinitionId = null)
{
    public static ConceptRef Of(IConceptIdentity identity, string? definitionId = null)
        => new(identity.Kind, identity.Value, definitionId);

    public override string ToString() => $"{Kind}:{InstanceId}";
}
