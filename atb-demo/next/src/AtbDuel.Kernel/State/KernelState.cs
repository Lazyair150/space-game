namespace AtbDuel.Kernel;

/// <summary>Stable instance identity; list indexes are never identities.</summary>
internal readonly record struct UnitId(int Value) : IComparable<UnitId>
{
    public int CompareTo(UnitId other) => Value.CompareTo(other.Value);
    public override string ToString() => "U" + Value;
}

/// <summary>Stable weapon instance identity (instance, not definition).</summary>
internal readonly record struct WeaponInstanceId(UnitId Owner, int Ordinal);

internal sealed class WeaponState
{
    public required WeaponInstanceId InstanceId { get; init; }
    public required WeaponProfile Profile { get; init; }
    public bool Revealed { get; set; }

    public WeaponState Clone() => new()
    {
        InstanceId = InstanceId,
        Profile = Profile,
        Revealed = Revealed,
    };
}

internal enum KernelSide
{
    Player0 = 0,
    Player1 = 1,
}

internal enum KernelPhase
{
    Setup = 0,
    Reveal = 1,
    Battle = 2,
    GameOver = 3,
}

internal enum KernelOutcome
{
    Ongoing = 0,
    Player0Win = 1,
    Player1Win = 2,
    Draw = 3,
}

internal sealed class UnitState
{
    public required UnitId Id { get; init; }
    public required KernelSide Side { get; init; }
    public int Cell { get; set; }
    public int MaxHp { get; init; }
    public int Hp { get; set; }
    public required int BaseTick { get; init; }
    public int WeaponTickModifier { get; set; }
    /// <summary>
    /// Read-only compatibility mirror of the authoritative <see cref="StateFactKind.Dead"/> fact.
    /// Only kernel fact writers may advance it; gameplay decisions must query StateFactLedger.
    /// </summary>
    public bool Dead { get; private set; }
    public bool Acted { get; set; }
    public int Progress { get; set; }
    public int TickTarget { get; set; }
    public WeaponState? Current { get; set; }
    public WeaponState? Reserve { get; set; }
    /// <summary>Stable character-owned skill instance ids seeded by Authority; weapon skills live on WeaponProfile.SkillIds.</summary>
    public IReadOnlyList<string>? CharacterSkillIds { get; init; }

    /// <summary>Records the terminal dead transition on the compatibility mirror.</summary>
    internal void MarkDead()
    {
        Dead = true;
    }

    public UnitState Clone() => new()
    {
        Id = Id,
        Side = Side,
        Cell = Cell,
        MaxHp = MaxHp,
        Hp = Hp,
        BaseTick = BaseTick,
        WeaponTickModifier = WeaponTickModifier,
        Dead = Dead,
        Acted = Acted,
        Progress = Progress,
        TickTarget = TickTarget,
        Current = Current?.Clone(),
        Reserve = Reserve?.Clone(),
        CharacterSkillIds = CharacterSkillIds?.ToArray(),
    };
}

internal sealed class BattleState
{
    public KernelPhase Phase { get; set; } = KernelPhase.Setup;
    public int Round { get; set; }
    public int WorldTick { get; set; }
    public int? StopTick { get; set; }
    public UnitId? PendingUnitId { get; set; }
    public KernelOutcome Outcome { get; set; } = KernelOutcome.Ongoing;
    public List<UnitState> Units { get; } = [];

    public UnitState? Find(UnitId id) => Units.FirstOrDefault(u => u.Id == id);

    public bool IsCellOccupied(int cell) => Units.Any(u => u.Cell == cell);

    public void SortUnits() => Units.Sort((a, b) => a.Id.CompareTo(b.Id));

    public BattleState Clone()
    {
        var copy = new BattleState
        {
            Phase = Phase,
            Round = Round,
            WorldTick = WorldTick,
            StopTick = StopTick,
            PendingUnitId = PendingUnitId,
            Outcome = Outcome,
        };
        foreach (var unit in Units)
        {
            copy.Units.Add(unit.Clone());
        }

        return copy;
    }
}

internal sealed class MatchMeta
{
    public long Revision { get; set; }
    public ulong Seed { get; init; }

    public MatchMeta Clone() => new() { Revision = Revision, Seed = Seed };
}

/// <summary>Authoritative battle-side link to a unit's character domain (reference + version only).</summary>
internal sealed class UnitAssemblyLink
{
    public required UnitId Unit { get; init; }
    public int DomainId { get; init; }
    public int Version { get; set; }

    public UnitAssemblyLink Clone() => new() { Unit = Unit, DomainId = DomainId, Version = Version };
}

/// <summary>
/// Assembly partition owned by the battle world: which character domain each unit links to and
/// its authoritative assembly version. Slots/module instances stay in the character domain.
/// Changes are configuration facts: not actions, no lock or action cost, no timing effect.
/// </summary>
internal sealed class AssemblyState
{
    public List<UnitAssemblyLink> Links { get; } = [];

    public UnitAssemblyLink? Find(UnitId unit) => Links.FirstOrDefault(l => l.Unit == unit);

    public void SortLinks() => Links.Sort((a, b) => a.Unit.CompareTo(b.Unit));

    public AssemblyState Clone()
    {
        var copy = new AssemblyState();
        foreach (var link in Links)
        {
            copy.Links.Add(link.Clone());
        }

        return copy;
    }
}

/// <summary>
/// Root state container. Each partition has one owner; snapshots and projections are
/// derived, never stored as a second copy. Domain runtime details stay outside the kernel;
/// the kernel only owns the assembly link/version partition.
/// </summary>
internal sealed class MatchState
{
    public MatchMeta Meta { get; init; } = new();
    public BattleState Battle { get; init; } = new();
    public AssemblyState Assembly { get; init; } = new();
    /// <summary>First-class state facts; kernel-only and cloned with every transaction/preview.</summary>
    public StateFactLedger Facts { get; init; } = new();
    /// <summary>Battle registration book. Populated once at BeginBattle and cloned with state.</summary>
    public BattleRegistry Registry { get; init; } = new();

    public MatchState Clone() => new()
    {
        Meta = Meta.Clone(),
        Battle = Battle.Clone(),
        Assembly = Assembly.Clone(),
        Facts = Facts.Clone(),
        Registry = Registry.Clone(),
    };
}

internal readonly record struct UnitSeed(
    UnitId Id,
    KernelSide Side,
    int Cell,
    int BaseTick,
    int MaxHp,
    int Hp,
    int WeaponTickModifier = 0,
    bool Dead = false,
    WeaponProfile? CurrentWeapon = null,
    WeaponProfile? ReserveWeapon = null,
    IReadOnlyList<string>? CharacterSkillIds = null)
{
    /// <summary>Convenience seed for timing-focused tests: player 0, cell = id, 1 HP.</summary>
    public static UnitSeed Of(int id, int baseTick, int weaponTickModifier = 0, bool dead = false)
        => new(new UnitId(id), KernelSide.Player0, id, baseTick, 1, dead ? 0 : 1, weaponTickModifier, dead);

    /// <summary>Full battle seed: side determines the home half (player 0: cells 1-3, player 1: cells 4-6).</summary>
    public static UnitSeed Battle(
        int id,
        KernelSide side,
        int cell,
        int baseTick,
        int maxHp = 10,
        int? hp = null,
        int weaponTickModifier = 0,
        bool dead = false,
        WeaponProfile? currentWeapon = null,
        WeaponProfile? reserveWeapon = null,
        IReadOnlyList<string>? characterSkillIds = null)
        => new(new UnitId(id), side, cell, baseTick, maxHp, hp ?? (dead ? 0 : maxHp), weaponTickModifier, dead, currentWeapon, reserveWeapon, characterSkillIds);
}
