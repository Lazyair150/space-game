namespace AtbDuel.Core;

internal enum Side
{
    Player0 = 0,
    Player1 = 1,
}

internal enum Phase
{
    Setup,
    Reveal,
    Battle,
    GameOver,
}

internal enum Winner
{
    None,
    Player0,
    Player1,
    Draw,
}

internal readonly record struct UnitId(string Value)
{
    public override string ToString() => Value;
}

internal readonly record struct WeaponInstanceId(string Value)
{
    public override string ToString() => Value;
}
