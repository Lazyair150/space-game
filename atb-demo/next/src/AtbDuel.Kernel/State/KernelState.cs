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
    /// <summary>Stable identity of the independent battlefield position currently occupied by this unit.</summary>
    public string PositionId { get; set; } = string.Empty;
    /// <summary>Compatibility coordinate synchronized by BattleState.</summary>
    public int Cell { get; set; }
    public int MaxHp { get; init; }
    public int Hp { get; set; }
    public int MaxPhysicalArmor { get; init; }
    public int PhysicalArmor { get; set; }
    public int MaxMagicArmor { get; init; }
    public int MagicArmor { get; set; }
    /// <summary>Per-channel k_c in basis points (10000 = 1.00). Length is always 7.</summary>
    public int[] ChannelResistanceBasisPoints { get; init; } = DefaultResistance();
    public int PhysicalAttack { get; init; }
    public int MagicAttack { get; init; }
    public required int BaseTick { get; init; }

    private static int[] DefaultResistance()
        => Enumerable.Repeat((int)CombatChannelRules.Scale, CombatChannelRules.ChannelCount).ToArray();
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
        PositionId = PositionId,
        Cell = Cell,
        MaxHp = MaxHp,
        Hp = Hp,
        MaxPhysicalArmor = MaxPhysicalArmor,
        PhysicalArmor = PhysicalArmor,
        MaxMagicArmor = MaxMagicArmor,
        MagicArmor = MagicArmor,
        ChannelResistanceBasisPoints = ChannelResistanceBasisPoints.ToArray(),
        PhysicalAttack = PhysicalAttack,
        MagicAttack = MagicAttack,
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

/// <summary>First-class battlefield location; occupancy is a relationship, not a character field.</summary>
internal sealed class BattlePositionState
{
    public required string Id { get; init; }
    public required KernelSide Side { get; init; }
    public required int Slot { get; init; }
    public required int Cell { get; init; }
    public required IReadOnlyList<string> AdjacentPositionIds { get; init; }
    public UnitId? OccupantUnitId { get; set; }
    public BattlePositionState Clone() => new()
    {
        Id = Id, Side = Side, Slot = Slot, Cell = Cell,
        AdjacentPositionIds = AdjacentPositionIds.ToArray(),
        OccupantUnitId = OccupantUnitId,
    };
}

internal sealed class BattleState
{
    /// <summary>Battlefield environment concept this battle runs on (immutable, shared across clones).</summary>
    public BattlefieldLayout Battlefield { get; set; } = BattlefieldLayout.Default;
    /// <summary>Phase graph environment concept this battle runs on (immutable, shared across clones).</summary>
    public PhaseGraphLayout PhaseGraph { get; set; } = PhaseGraphLayout.Default;
    /// <summary>Visibility environment concept this battle runs on (immutable, shared across clones).</summary>
    public VisibilityLayout Visibility { get; set; } = VisibilityLayout.Default;
    /// <summary>Stable id of the current phase node declared by <see cref="PhaseGraph"/>.</summary>
    public string PhaseId { get; set; } = PhaseGraphLayout.Default.InitialPhaseId;
    public int Round { get; set; }
    public int WorldTick { get; set; }
    public int? StopTick { get; set; }
    public UnitId? PendingUnitId { get; set; }
    public KernelOutcome Outcome { get; set; } = KernelOutcome.Ongoing;
    public List<UnitState> Units { get; } = [];
    public List<BattlePositionState> Positions { get; } = [];

    public UnitState? Find(UnitId id) => Units.FirstOrDefault(u => u.Id == id);
    public BattlePositionState? FindPosition(string id) => Positions.FirstOrDefault(position => position.Id == id);
    public BattlePositionState? PositionFor(UnitId unitId) => Positions.FirstOrDefault(position => position.OccupantUnitId == unitId);

    /// <summary>Starts the match in the initial phase declared by the injected phase graph concept.</summary>
    public void InitializePhaseGraph(PhaseGraphLayout phaseGraph)
    {
        ArgumentNullException.ThrowIfNull(phaseGraph);
        PhaseGraph = phaseGraph;
        PhaseId = phaseGraph.InitialPhaseId;
    }

    /// <summary>Capability query against the current phase node; flow never compares phase names.</summary>
    public bool PhaseAllows(KernelPhaseCapability capability) => PhaseGraph.Allows(PhaseId, capability);

    /// <summary>Installs the visibility environment concept before weapon seeds are materialized.</summary>
    public void InitializeVisibility(VisibilityLayout visibility)
        => Visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));

    /// <summary>Materializes the position nodes of the given battlefield concept (single source: the concept).</summary>
    public void InitializePositions(BattlefieldLayout battlefield)
    {
        ArgumentNullException.ThrowIfNull(battlefield);
        Battlefield = battlefield;
        Positions.Clear();
        foreach (var position in battlefield.Positions.OrderBy(item => item.Cell))
        {
            Positions.Add(new BattlePositionState
            {
                Id = position.Id,
                Side = position.Side,
                Slot = position.Slot,
                Cell = position.Cell,
                AdjacentPositionIds = position.AdjacentPositionIds.ToArray(),
            });
        }
    }

    public void PlaceUnit(UnitState unit, int cell)
    {
        var position = Positions.FirstOrDefault(item => item.Cell == cell)
            ?? throw new InvalidOperationException($"Battle position for cell {cell} does not exist.");
        if (position.OccupantUnitId is not null)
            throw new InvalidOperationException($"Battle position '{position.Id}' is already occupied.");
        position.OccupantUnitId = unit.Id;
        unit.PositionId = position.Id;
        unit.Cell = position.Cell;
        Units.Add(unit);
    }

    /// <summary>Exchange two occupants. An empty destination naturally becomes a move.</summary>
    public bool ExchangeOccupants(UnitId actorId, string targetPositionId)
    {
        var actor = Find(actorId);
        var source = PositionFor(actorId);
        var target = FindPosition(targetPositionId);
        if (actor is null || source is null || target is null || source.Id == target.Id || source.OccupantUnitId != actorId)
            return false;
        var targetOccupantId = target.OccupantUnitId;
        var targetOccupant = targetOccupantId is UnitId id ? Find(id) : null;
        if (targetOccupantId is not null && targetOccupant is null) return false;
        source.OccupantUnitId = targetOccupantId;
        target.OccupantUnitId = actorId;
        actor.PositionId = target.Id;
        actor.Cell = target.Cell;
        if (targetOccupant is not null)
        {
            targetOccupant.PositionId = source.Id;
            targetOccupant.Cell = source.Cell;
        }
        return true;
    }

    public UnitState? RemoveUnit(UnitId id)
    {
        var position = PositionFor(id);
        if (position is not null) position.OccupantUnitId = null;
        var unit = Find(id);
        if (unit is not null) Units.Remove(unit);
        return unit;
    }

    /// <summary>Atomic area compaction with no transient duplicate occupants.</summary>
    public void CompactSide(KernelSide side, IReadOnlyList<UnitState> orderedUnits, IReadOnlyList<int> targetCells)
    {
        if (orderedUnits.Count != targetCells.Count) throw new ArgumentException("Compaction counts must match.");
        foreach (var position in Positions.Where(item => item.Side == side)) position.OccupantUnitId = null;
        for (var index = 0; index < orderedUnits.Count; index++)
        {
            var unit = orderedUnits[index];
            var position = Positions.FirstOrDefault(item => item.Side == side && item.Cell == targetCells[index])
                ?? throw new InvalidOperationException($"Compaction target {targetCells[index]} does not exist.");
            if (position.OccupantUnitId is not null) throw new InvalidOperationException($"Duplicate occupancy at {position.Id}.");
            position.OccupantUnitId = unit.Id;
            unit.PositionId = position.Id;
            unit.Cell = position.Cell;
        }
    }

    public bool IsCellOccupied(int cell) => Positions.Any(position => position.Cell == cell && position.OccupantUnitId is not null);
    public void SortUnits() => Units.Sort((a, b) => a.Id.CompareTo(b.Id));

    public BattleState Clone()
    {
        var copy = new BattleState
        {
            Battlefield = Battlefield,
            PhaseGraph = PhaseGraph,
            Visibility = Visibility,
            PhaseId = PhaseId,
            Round = Round,
            WorldTick = WorldTick,
            StopTick = StopTick,
            PendingUnitId = PendingUnitId,
            Outcome = Outcome,
        };
        foreach (var position in Positions) copy.Positions.Add(position.Clone());
        foreach (var unit in Units) copy.Units.Add(unit.Clone());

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
    IReadOnlyList<string>? CharacterSkillIds = null,
    int PhysicalAttack = 0,
    int MagicAttack = 0,
    int PhysicalArmor = 0,
    int MagicArmor = 0,
    IReadOnlyList<int>? ChannelResistanceBasisPoints = null)
{
    /// <summary>Convenience seed for timing-focused tests: player 0, cell = id, 1 HP.</summary>
    public static UnitSeed Of(int id, int baseTick, int weaponTickModifier = 0, bool dead = false)
        => new(new UnitId(id), KernelSide.Player0, id, baseTick, 1, dead ? 0 : 1, weaponTickModifier, dead);

    /// <summary>Full battle seed: the cell must be one of the side's home positions on the battlefield concept.</summary>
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
        IReadOnlyList<string>? characterSkillIds = null,
        int physicalAttack = 0,
        int magicAttack = 0,
        int physicalArmor = 0,
        int magicArmor = 0,
        IReadOnlyList<int>? channelResistanceBasisPoints = null)
        => new(new UnitId(id), side, cell, baseTick, maxHp, hp ?? (dead ? 0 : maxHp), weaponTickModifier, dead, currentWeapon, reserveWeapon, characterSkillIds, physicalAttack, magicAttack, physicalArmor, magicArmor, channelResistanceBasisPoints);
}
