namespace AtbDuel.Characters;

/// <summary>
/// Rule strategy collection injected into one encounter. Kernel flow calls the compiled
/// strategies at their stages; no concrete rule literal is embedded in the command pipeline.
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
