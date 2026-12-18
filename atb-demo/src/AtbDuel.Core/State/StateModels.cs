using System.Collections.Immutable;
using AtbDuel.Core.Content;
using AtbDuel.Core.Rng;

namespace AtbDuel.Core.State;

internal sealed record SetupUnit(
    CharacterId CharacterId,
    WeaponDefId CurrentWeaponDefId,
    WeaponDefId ReserveWeaponDefId,
    int Cell);

internal sealed record SetupSubmission(ImmutableArray<SetupUnit> Units);

internal sealed class PlayerState
{
    public ImmutableArray<CharacterId> Hand { get; set; } = ImmutableArray<CharacterId>.Empty;

    public SetupSubmission? Setup { get; set; }

    public PlayerState Clone() => new()
    {
        Hand = Hand,
        Setup = Setup,
    };
}

internal sealed class WeaponInstanceState
{
    public WeaponInstanceId Id { get; init; }

    public WeaponDefId DefId { get; init; }

    public bool Revealed { get; set; }

    public WeaponInstanceState Clone() => new()
    {
        Id = Id,
        DefId = DefId,
        Revealed = Revealed,
    };
}

internal sealed class UnitState
{
    public UnitId Id { get; init; }

    public Side Owner { get; init; }

    public CharacterId CharacterId { get; init; }

    public int Cell { get; set; }

    public int Hp { get; set; }

    public int MaxHp { get; init; }

    public bool Dead { get; set; }

    public int Progress { get; set; }

    public int TickCap { get; set; }

    public bool Acted { get; set; }

    public WeaponInstanceState? CurrentWeapon { get; set; }

    public WeaponInstanceState? ReserveWeapon { get; set; }

    public UnitState Clone() => new()
    {
        Id = Id,
        Owner = Owner,
        CharacterId = CharacterId,
        Cell = Cell,
        Hp = Hp,
        MaxHp = MaxHp,
        Dead = Dead,
        Progress = Progress,
        TickCap = TickCap,
        Acted = Acted,
        CurrentWeapon = CurrentWeapon?.Clone(),
        ReserveWeapon = ReserveWeapon?.Clone(),
    };
}

internal sealed record UnitProgress(UnitId UnitId, int Progress);

internal sealed record UnitTickCap(UnitId UnitId, int TickCap);

internal sealed class DuelState
{
    public Phase Phase { get; set; } = Phase.Setup;

    public int Round { get; set; }

    public int TickCount { get; set; }

    public int Revision { get; set; }

    public Winner Winner { get; set; } = Winner.None;

    public PlayerState[] Players { get; set; } = [new PlayerState(), new PlayerState()];

    public List<UnitState> Units { get; set; } = [];

    public UnitId? PendingAction { get; set; }

    public DeterministicRng Rng { get; set; } = new(0);

    public DuelState Clone()
    {
        var copy = new DuelState
        {
            Phase = Phase,
            Round = Round,
            TickCount = TickCount,
            Revision = Revision,
            Winner = Winner,
            Players = [Players[0].Clone(), Players[1].Clone()],
            Units = Units.Select(u => u.Clone()).ToList(),
            PendingAction = PendingAction,
            Rng = Rng.Clone(),
        };
        return copy;
    }

    public UnitState? FindUnit(UnitId id) => Units.FirstOrDefault(u => u.Id == id);
}
