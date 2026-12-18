namespace AtbDuel.Contracts;

public enum PlayerSide
{
    Player0 = 0,
    Player1 = 1,
}

public enum MatchPhase
{
    Setup = 0,
    Reveal = 1,
    Battle = 2,
    GameOver = 3,
}

public enum MatchOutcome
{
    Ongoing = 0,
    Player0Win = 1,
    Player1Win = 2,
    Draw = 3,
}
