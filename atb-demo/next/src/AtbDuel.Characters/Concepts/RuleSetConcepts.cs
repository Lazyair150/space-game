namespace AtbDuel.Characters;

/// <summary>
/// 注入单场对局的规则策略集合。内核流程会在对应阶段调用已编译的
/// 策略；命令管线中不嵌入任何具体规则常量。
/// </summary>
public sealed class RuleSetDefinition
{
    public RuleSetDefinition(
        VictoryDefinition? victory = null,
        SettlementDefinition? settlement = null,
        MovementDefinition? movement = null,
        UnarmedDefinition? unarmed = null)
    {
        Victory = victory ?? VictoryDefinition.Standard;
        Settlement = settlement ?? SettlementDefinition.Standard;
        Movement = movement ?? MovementDefinition.Standard;
        Unarmed = unarmed ?? UnarmedDefinition.Standard;
    }

    public VictoryDefinition Victory { get; }
    public SettlementDefinition Settlement { get; }
    public MovementDefinition Movement { get; }
    public UnarmedDefinition Unarmed { get; }

    public static RuleSetDefinition Standard { get; } = new();
}
