namespace AtbDuel.Characters;

/// <summary>Liquid semantics shared with the embedded v3 world shell (empty / yin / yang).</summary>
public enum LiquidKind
{
    Empty = 0,
    Yin = 1,
    Yang = 2,
}

public static class LiquidSemantics
{
    /// <summary>A role core's single liquid must be Yin or Yang; Empty is not a role identity.</summary>
    public static bool IsRoleLiquid(LiquidKind liquid) => liquid is LiquidKind.Yin or LiquidKind.Yang;

    public static bool IsValidJarLiquid(LiquidKind liquid) =>
        liquid is LiquidKind.Empty or LiquidKind.Yin or LiquidKind.Yang;
}
