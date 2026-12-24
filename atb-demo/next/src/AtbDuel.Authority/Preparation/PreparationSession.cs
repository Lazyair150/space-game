using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Authority-owned pre-battle preparation. It owns player rosters, equipment, skill-slot
/// placement, skill order configuration, formation, locking, revelation and one-shot compile
/// into a real AuthoritySession. All state is private; callers receive seat-filtered views.
/// </summary>
public sealed class PreparationSession
{
    public const int SupportedWeaponsPerUnit = 2;
    public const int MaxOrderRequirements = 9;
    public const long MaxOrderTotalJars = 99;

    private sealed record Selection(
        string CharacterInstanceId,
        string RoleId,
        string CurrentWeaponId,
        string ReserveWeaponId,
        string CurrentWeaponInstanceId,
        string ReserveWeaponInstanceId,
        IReadOnlyList<PreparationProducerSelection> Producers,
        IReadOnlyList<PreparationWorkbenchSelection> Workbenches,
        IReadOnlyList<SkillInstanceId> CharacterSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> CurrentWeaponSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> ReserveWeaponSkillInstanceIds)
    {
        public IEnumerable<SkillInstanceId> AllSkillIds =>
            CharacterSkillInstanceIds.Concat(CurrentWeaponSkillInstanceIds).Concat(ReserveWeaponSkillInstanceIds);
    }

    private readonly ContentPackV2 _content;
    private readonly Dictionary<string, RoleCoreDefinition> _roles;
    private readonly Dictionary<string, WeaponDefinition> _weapons;
    private readonly int _unitCapacity;
    private readonly int _cellsPerSide;
    private readonly Selection?[][] _selections;
    // Formation is a separate authority-owned relation: roster identity/configuration never owns a cell.
    private readonly int?[][] _positions;
    private readonly SkillLibrary[] _skillInventories;
    private readonly bool[] _locked = [false, false];
    private PreparationStage _stage = PreparationStage.PreparingPlayer0;
    private long _revision;

    private PreparationSession(ContentPackV2 content, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Ruleset is null
            || content.Ruleset.CellsPerSide < 1
            || content.Ruleset.WeaponsPerUnit != SupportedWeaponsPerUnit
            || content.Ruleset.OrderSchedulerBudget <= 0)
        {
            throw new InvalidOperationException(
                "Preparation requires 1..CellsPerSide roster capacity, two weapon slots and a positive scheduler budget.");
        }

        _content = content;
        Seed = seed;
        ContentHash = ContentPackV2Codec.ComputeHash(content);
        _roles = content.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _weapons = content.Weapons.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _skillInventories = [BuildSkillInventory(0), BuildSkillInventory(1)];
        _unitCapacity = content.Ruleset.CellsPerSide;
        _cellsPerSide = content.Ruleset.CellsPerSide;
        _selections =
        [
            new Selection?[_unitCapacity],
            new Selection?[_unitCapacity],
        ];
        _positions =
        [
            new int?[_unitCapacity],
            new int?[_unitCapacity],
        ];
    }

    public static PreparationSession Create(ContentPackV2 content, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Pack is null
            || content.Roles is null
            || content.Weapons is null
            || content.Skills is null)
        {
            throw new InvalidOperationException("Content pack is incomplete for preparation.");
        }

        foreach (var role in content.Roles)
        {
            if (role?.World is null
                || role.World.Producer is null
                || role.World.Workbench is null)
            {
                throw new InvalidOperationException($"Role '{role?.Id}' has no complete embedded resource-world construct.");
            }
        }

        if (content.Roles.Any(role => string.IsNullOrWhiteSpace(role.Id))
            || content.Roles.Select(role => role.Id).Distinct(StringComparer.Ordinal).Count() != content.Roles.Count)
        {
            throw new InvalidOperationException("Each role must have a unique non-empty id.");
        }

        return new PreparationSession(content, seed);
    }

    public string ContentHash { get; }

    public ulong Seed { get; }

    public ContentRuleset Ruleset => _content.Ruleset;

    public PreparationStage Stage => _stage;

    public long Revision => _revision;

    /// <summary>Seat-owned concrete skill instances; orders live on these instances, not on roles.</summary>
    public SkillLibrary GetSkillInventory(PlayerSide seat)
        => _skillInventories[SeatIndex(seat)];

    public void RestoreSkillInventory(PlayerSide seat, SkillLibrary inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var seatIndex = SeatIndex(seat);
        if (_selections[seatIndex].Any(selection => selection is not null))
            throw new InvalidOperationException("A skill inventory can only be restored before the seat begins its draft.");
        _skillInventories[seatIndex] = inventory;
    }

    /// <summary>Snapshot of one saved lineup slot for persistence by the Host.</summary>
    public PreparationSlotSelection GetSelection(PlayerSide seat, int slotIndex)
    {
        var seatIndex = SeatIndex(seat);
        if (slotIndex < 0 || slotIndex >= _unitCapacity)
            throw new ArgumentOutOfRangeException(nameof(slotIndex));

        var selection = _selections[seatIndex][slotIndex]
            ?? throw new InvalidOperationException("The requested preparation slot is empty.");
        return new PreparationSlotSelection(
            selection.RoleId,
            _positions[seatIndex][slotIndex] ?? 0,
            selection.CurrentWeaponId,
            selection.ReserveWeaponId,
            selection.Producers,
            selection.Workbenches,
            selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CharacterInstanceId,
            selection.CurrentWeaponInstanceId,
            selection.ReserveWeaponInstanceId);
    }

    public PreparationView GetCurrentView()
    {
        var preparing = _stage is PreparationStage.PreparingPlayer0 or PreparationStage.PreparingPlayer1;
        var acting = _stage switch
        {
            PreparationStage.PreparingPlayer0 => PlayerSide.Player0,
            PreparationStage.PreparingPlayer1 => PlayerSide.Player1,
            _ => (PlayerSide?)null,
        };
        if (preparing)
        {
            var seatIndex = acting == PlayerSide.Player0 ? 0 : 1;
            var slots = new List<PreparationDraftSlotView>(_unitCapacity);
            for (var i = 0; i < _unitCapacity; i++)
            {
                var selection = _selections[seatIndex][i];
                if (selection is null)
                {
                    slots.Add(new PreparationDraftSlotView(i, null, null, null, null, null, null, null));
                }
                else
                {
                    slots.Add(new PreparationDraftSlotView(
                        i,
                        selection.RoleId,
                        _positions[seatIndex][i],
                        selection.CurrentWeaponId,
                        selection.ReserveWeaponId,
                        _roles[selection.RoleId].Name,
                        _weapons[selection.CurrentWeaponId].Name,
                        _weapons[selection.ReserveWeaponId].Name,
                        selection.Producers,
                        selection.Workbenches,
                        selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        $"character:{selection.CharacterInstanceId}",
                        selection.CurrentWeaponInstanceId,
                        selection.ReserveWeaponInstanceId,
                        selection.CharacterInstanceId));
                }
            }

            var inventoryView = _skillInventories[seatIndex].Instances
                .Select(instance =>
                {
                    var definition = _content.Skills.Single(skill => skill.Id == instance.DefinitionId);
                    var orders = instance.Orders
                        .Select(order =>
                        {
                            var total = order.TotalJars;
                            var tier = SkillPowerTierResolver.ResolveForResourceDemand(definition, total);
                            return new PreparationSkillOrderView(
                                order.Id,
                                order.Requirements,
                                order.Enabled,
                                total,
                                tier?.Level ?? 0,
                                tier);
                        })
                        .ToArray();
                    return new PreparationSkillInstanceView(
                        instance.Id.Value,
                        instance.DefinitionId,
                        definition.Name,
                        instance.Kind,
                        definition,
                        orders);
                })
                .ToArray();
            return new PreparationView(_stage, _revision, acting, _locked[0], _locked[1], slots, [], false, _unitCapacity, _cellsPerSide, inventoryView);
        }

        var revealed = BuildRevealedSlots();
        return new PreparationView(_stage, _revision, null, _locked[0], _locked[1], [], revealed, _stage == PreparationStage.Revealed, _unitCapacity, _cellsPerSide, []);
    }

    /// <summary>Seat-addressed read; during preparation only the acting seat can read its own draft.</summary>
    public PreparationView GetView(PlayerSide viewer)
    {
        if (_stage == PreparationStage.PreparingPlayer0 && viewer != PlayerSide.Player0
            || _stage == PreparationStage.PreparingPlayer1 && viewer != PlayerSide.Player1)
        {
            throw new InvalidOperationException("Preparation drafts are visible only to the acting seat.");
        }

        return GetCurrentView();
    }

    /// <summary>
    /// Saves one lineup slot: character individual, two weapon individuals (same template allowed,
    /// same individual not), producers/workbenches and the concrete skill instances installed in
    /// character / current-weapon / reserve-weapon slots. Installing a skill that is already in
    /// another slot of the same seat moves it out of that source slot immediately.
    /// </summary>
    public PreparationCommandResult SetSlot(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        PreparationSlotSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        if (!_roles.TryGetValue(selection.RoleId ?? string.Empty, out var role))
        {
            return Reject(PreparationRejectCode.UnknownRole);
        }

        if (!_weapons.TryGetValue(selection.CurrentWeaponId ?? string.Empty, out var current)
            || !_weapons.TryGetValue(selection.ReserveWeaponId ?? string.Empty, out var reserve))
        {
            return Reject(PreparationRejectCode.UnknownWeapon);
        }

        if (!role.WeaponCategories.Contains(current.Category, StringComparer.Ordinal)
            || !role.WeaponCategories.Contains(reserve.Category, StringComparer.Ordinal))
        {
            return Reject(PreparationRejectCode.WeaponNotAllowed);
        }

        if (!TryResolveLoadout(role, selection, out var producers, out var workbenches))
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        var seatIndex = SeatIndex(seat);
        var characterInstanceId = selection.CharacterInstanceId?.Trim();
        if (string.IsNullOrWhiteSpace(characterInstanceId))
        {
            return Reject(PreparationRejectCode.UnknownCharacter);
        }

        var currentWeaponInstanceId = string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId)
            ? $"weapon:seat{seatIndex}:slot{slotIndex}:current:{current.Id}"
            : selection.CurrentWeaponInstanceId.Trim();
        var reserveWeaponInstanceId = string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId)
            ? $"weapon:seat{seatIndex}:slot{slotIndex}:reserve:{reserve.Id}"
            : selection.ReserveWeaponInstanceId.Trim();
        if (string.Equals(currentWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal))
        {
            return Reject(PreparationRejectCode.DuplicateWeapon);
        }

        var own = _selections[seatIndex];
        for (var i = 0; i < own.Length; i++)
        {
            if (i == slotIndex || own[i] is not { } other)
            {
                continue;
            }

            if (string.Equals(other.CharacterInstanceId, characterInstanceId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateCharacter);
            }

            if (string.Equals(other.RoleId, role.Id, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateRole);
            }

            if (string.Equals(other.CurrentWeaponInstanceId, currentWeaponInstanceId, StringComparison.Ordinal)
                || string.Equals(other.ReserveWeaponInstanceId, currentWeaponInstanceId, StringComparison.Ordinal)
                || string.Equals(other.CurrentWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal)
                || string.Equals(other.ReserveWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateWeapon);
            }
        }

        if (!TryResolveSkillAssignments(
                seatIndex,
                role,
                current,
                reserve,
                selection,
                out var characterSkillIds,
                out var currentWeaponSkillIds,
                out var reserveWeaponSkillIds,
                out var skillReject))
        {
            return Reject(skillReject);
        }

        // Moving a skill instance into this slot removes it from every other slot of the seat.
        // The skill individual keeps one identity and is never copied.
        var moved = characterSkillIds.Concat(currentWeaponSkillIds).Concat(reserveWeaponSkillIds).ToHashSet();
        for (var i = 0; i < own.Length; i++)
        {
            if (i == slotIndex || own[i] is not { } other)
            {
                continue;
            }

            if (!other.AllSkillIds.Any(moved.Contains))
            {
                continue;
            }

            own[i] = other with
            {
                CharacterSkillInstanceIds = other.CharacterSkillInstanceIds.Where(id => !moved.Contains(id)).ToArray(),
                CurrentWeaponSkillInstanceIds = other.CurrentWeaponSkillInstanceIds.Where(id => !moved.Contains(id)).ToArray(),
                ReserveWeaponSkillInstanceIds = other.ReserveWeaponSkillInstanceIds.Where(id => !moved.Contains(id)).ToArray(),
            };
        }

        own[slotIndex] = new Selection(
            characterInstanceId,
            role.Id,
            current.Id,
            reserve.Id,
            currentWeaponInstanceId,
            reserveWeaponInstanceId,
            producers,
            workbenches,
            characterSkillIds,
            currentWeaponSkillIds,
            reserveWeaponSkillIds);
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// Replaces the complete order-slot list of one owned skill instance. Each order instance
    /// carries its own player-configured resource requirements and enabled flag; other skill
    /// instances retain their configured orders untouched.
    /// </summary>
    public PreparationCommandResult ConfigureSkillOrders(
        PlayerSide seat,
        long expectedRevision,
        string skillInstanceId,
        IReadOnlyList<SkillOrderInstance>? orders)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        var inventory = _skillInventories[seatIndex];
        if (string.IsNullOrWhiteSpace(skillInstanceId)
            || !inventory.TryGet(new SkillInstanceId(skillInstanceId), out var instance))
        {
            return Reject(PreparationRejectCode.SkillNotFound);
        }

        if (orders is null)
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        var normalized = new List<SkillOrderInstance>(orders.Count);
        var orderIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in orders)
        {
            if (order is null || !TryValidateOrder(order, out var clean) || !orderIds.Add(clean.Id))
            {
                return Reject(PreparationRejectCode.InvalidLoadout);
            }
            normalized.Add(clean);
        }

        _skillInventories[seatIndex] = inventory.Replace(instance.WithOrders(normalized));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>Assigns a saved roster character to an independent battlefield position.</summary>
    public PreparationCommandResult SetPosition(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        int cell)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (_selections[seatIndex][slotIndex] is null)
        {
            return Reject(PreparationRejectCode.InvalidSlot);
        }

        var (minCell, maxCell) = CellRange(seat);
        if (cell < minCell || cell > maxCell)
        {
            return Reject(PreparationRejectCode.CellOutOfRange);
        }

        if (_positions[seatIndex][slotIndex] == cell)
        {
            return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
        }

        var otherSlot = Array.FindIndex(_positions[seatIndex], position => position == cell);
        var previousCell = _positions[seatIndex][slotIndex];
        if (otherSlot >= 0)
        {
            if (previousCell is null)
            {
                return Reject(PreparationRejectCode.CellOccupied);
            }

            _positions[seatIndex][otherSlot] = previousCell;
        }

        _positions[seatIndex][slotIndex] = cell;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult ClearSlot(PlayerSide seat, long expectedRevision, int slotIndex)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        _selections[seatIndex][slotIndex] = null;
        _positions[seatIndex][slotIndex] = null;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult Lock(PlayerSide seat, long expectedRevision)
    {
        if (_stage == PreparationStage.Consumed)
        {
            return Reject(PreparationRejectCode.AlreadyConsumed);
        }

        if (_stage == PreparationStage.Revealed)
        {
            return Reject(PreparationRejectCode.RosterLocked);
        }

        if (seat != ActingSeat)
        {
            return Reject(PreparationRejectCode.NotCurrentSeat);
        }

        if (expectedRevision != _revision)
        {
            return Reject(PreparationRejectCode.StaleRevision);
        }

        var seatIndex = SeatIndex(seat);
        if (_selections[seatIndex].All(selection => selection is null))
        {
            return Reject(PreparationRejectCode.IncompleteRoster);
        }

        if (Enumerable.Range(0, _unitCapacity)
            .Any(index => _selections[seatIndex][index] is not null && _positions[seatIndex][index] is null))
        {
            return Reject(PreparationRejectCode.PositionUnassigned);
        }

        _locked[seatIndex] = true;
        _revision++;
        _stage = seat == PlayerSide.Player0 ? PreparationStage.PreparingPlayer1 : PreparationStage.Revealed;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// Compiles a Revealed preparation exactly once into a real, not-yet-started AuthoritySession.
    /// Every installed skill instance's enabled/disabled order instances become order modules in
    /// the carrying character's resource domain.
    /// </summary>
    public PreparationCompileResult Compile()
    {
        if (_stage == PreparationStage.Consumed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.AlreadyConsumed, null);
        }

        if (_stage != PreparationStage.Revealed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.NotReady, null);
        }

        AuthoritySession? session = null;
        try
        {
            var units = new List<AuthorityUnitSetup>(_unitCapacity * 2);
            for (var seatIndex = 0; seatIndex < 2; seatIndex++)
            {
                var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
                for (var slotIndex = 0; slotIndex < _unitCapacity; slotIndex++)
                {
                    var selection = _selections[seatIndex][slotIndex];
                    if (selection is null)
                    {
                        continue;
                    }
                    var role = _roles[selection.RoleId];
                    var current = _weapons[selection.CurrentWeaponId];
                    var reserve = _weapons[selection.ReserveWeaponId];
                    var unitId = seatIndex * _unitCapacity + slotIndex + 1;
                    var domainId = new CharacterDomainId(unitId);
                    units.Add(new AuthorityUnitSetup
                    {
                        UnitId = unitId,
                        Side = side,
                        Cell = _positions[seatIndex][slotIndex]
                            ?? throw new InvalidOperationException("A compiled character has no battlefield position."),
                        BaseTick = role.BaseTick,
                        MaxHp = role.MaxHp,
                        RoleId = role.Id,
                        RoleName = role.Name,
                        RoleInstanceId = $"character:{selection.CharacterInstanceId}",
                        CurrentWeaponInstanceId = selection.CurrentWeaponInstanceId,
                        ReserveWeaponInstanceId = selection.ReserveWeaponInstanceId,
                        CurrentWeapon = ToDuelWeapon(current),
                        ReserveWeapon = ToDuelWeapon(reserve),
                        CharacterSkillInstanceIds = selection.CharacterSkillInstanceIds,
                        CurrentWeaponSkillInstanceIds = selection.CurrentWeaponSkillInstanceIds,
                        ReserveWeaponSkillInstanceIds = selection.ReserveWeaponSkillInstanceIds,
                        Domain = CharacterDomainSetup.ForRole(
                            domainId,
                            role,
                            _content.Shapes,
                            resourceAcceptedLiquids: [role.Liquid]),
                    });
                }
            }

            var setup = new AuthoritySetup
            {
                Seed = Seed,
                Units = units,
                CellsPerSide = _cellsPerSide,
                OrderSchedulerBudget = _content.Ruleset.OrderSchedulerBudget,
                Skills = _content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal),
                SkillInventory = new SkillLibrary(_skillInventories.SelectMany(inventory => inventory.Instances)),
            };
            session = AuthoritySession.Create(setup);
            foreach (var unit in units)
            {
                var selection = FindSelection(unit.Side, unit.UnitId, out var seatIndex);
                foreach (var item in selection.Producers
                    .OrderBy(p => p.Definition.DefinitionId, StringComparer.Ordinal)
                    .ThenBy(p => p.Key, StringComparer.Ordinal))
                {
                    var producer = session.CreateProducer(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer disable");
                    }
                }
                foreach (var item in selection.Workbenches
                    .OrderBy(w => w.Definition.Slot)
                    .ThenBy(w => w.Definition.DefinitionId, StringComparer.Ordinal)
                    .ThenBy(w => w.Key, StringComparer.Ordinal))
                {
                    var workbench = session.CreateWorkbench(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench disable");
                    }
                }

                var inventory = _skillInventories[seatIndex];
                foreach (var skillInstanceId in selection.AllSkillIds
                    .Distinct()
                    .OrderBy(id => id.Value, StringComparer.Ordinal))
                {
                    if (!inventory.TryGet(skillInstanceId, out var skillInstance))
                    {
                        throw new InvalidOperationException($"Installed skill instance '{skillInstanceId}' is missing from the seat inventory.");
                    }

                    foreach (var order in skillInstance.Orders.OrderBy(item => item.Id, StringComparer.Ordinal))
                    {
                        var orderModule = session.CreateOrder(
                            unit.UnitId,
                            new OrderModuleDefinition(
                                AuthoritySkillCatalog.OrderModuleKey(skillInstance.Id, order.Id),
                                OrderType.A,
                                order.Requirements));
                        RequireInstall(session.InstallModule(unit.UnitId, orderModule.Id.Value), unit.UnitId, "order");
                        if (!order.Enabled)
                        {
                            RequireInstall(session.DisableModule(unit.UnitId, orderModule.Id.Value), unit.UnitId, "order disable");
                        }
                    }
                }
            }

            session.BindController(PlayerSide.Player0, new LocalHumanController("local-human-p0"));
            session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
            _stage = PreparationStage.Consumed;
            _revision++;
            return new PreparationCompileResult(true, PreparationRejectCode.None, session);
        }
        catch
        {
            session?.Dispose();
            throw;
        }
    }

    private bool CanMutate(PlayerSide seat, long expectedRevision, int slotIndex, out PreparationRejectCode reject)
    {
        reject = PreparationRejectCode.None;
        if (_stage == PreparationStage.Consumed)
        {
            reject = PreparationRejectCode.AlreadyConsumed;
            return false;
        }

        if (_stage == PreparationStage.Revealed)
        {
            reject = PreparationRejectCode.RosterLocked;
            return false;
        }

        if (seat != ActingSeat)
        {
            reject = PreparationRejectCode.NotCurrentSeat;
            return false;
        }

        if (expectedRevision != _revision)
        {
            reject = PreparationRejectCode.StaleRevision;
            return false;
        }

        if (slotIndex < 0 || slotIndex >= _unitCapacity)
        {
            reject = PreparationRejectCode.InvalidSlot;
            return false;
        }

        return true;
    }

    private PreparationCommandResult Reject(PreparationRejectCode code)
        => new(false, code, _revision);

    private PlayerSide ActingSeat => _stage == PreparationStage.PreparingPlayer0 ? PlayerSide.Player0 : PlayerSide.Player1;

    private static int SeatIndex(PlayerSide seat) => seat == PlayerSide.Player0 ? 0 : 1;

    private (int Min, int Max) CellRange(PlayerSide seat)
        => seat == PlayerSide.Player0 ? (1, _cellsPerSide) : (_cellsPerSide + 1, _cellsPerSide * 2);

    private Selection FindSelection(PlayerSide side, int unitId, out int seatIndex)
    {
        seatIndex = SeatIndex(side);
        var slotIndex = unitId - seatIndex * _unitCapacity - 1;
        if (slotIndex < 0 || slotIndex >= _unitCapacity || _selections[seatIndex][slotIndex] is not { } selection)
        {
            throw new InvalidOperationException($"Compiled unit {unitId} has no preparation selection.");
        }

        return selection;
    }

    private SkillLibrary BuildSkillInventory(int seatIndex)
    {
        var instances = new List<SkillInstance>();
        foreach (var skill in _content.Skills.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            instances.Add(new SkillInstance(
                new SkillInstanceId($"seat:{seatIndex}/skill:{skill.Id}"),
                skill.Id,
                skill.Kind,
                []).Validate());
        }

        return new SkillLibrary(instances);
    }

    private bool TryValidateOrder(SkillOrderInstance order, out SkillOrderInstance normalized)
    {
        normalized = order;
        if (string.IsNullOrWhiteSpace(order.Id)
            || order.Requirements is null
            || order.Requirements.Count == 0
            || order.Requirements.Count > MaxOrderRequirements)
        {
            return false;
        }

        var seen = new HashSet<(ShapeId Shape, LiquidKind Liquid)>();
        var normalizedRequirements = new List<OrderRequirement>(order.Requirements.Count);
        long totalJars = 0;
        foreach (var requirement in order.Requirements)
        {
            if (requirement is null
                || requirement.Count <= 0
                || !_content.Shapes.Contains(requirement.Shape)
                || !LiquidSemantics.IsValidJarLiquid(requirement.Liquid)
                || !seen.Add((requirement.Shape, requirement.Liquid)))
            {
                return false;
            }

            totalJars += requirement.Count;
            normalizedRequirements.Add(requirement);
        }

        if (totalJars > MaxOrderTotalJars)
        {
            return false;
        }

        normalized = new SkillOrderInstance(order.Id, Array.AsReadOnly(normalizedRequirements.ToArray()), order.Enabled);
        return true;
    }

    private bool TryResolveSkillAssignments(
        int seatIndex,
        RoleCoreDefinition role,
        WeaponDefinition currentWeapon,
        WeaponDefinition reserveWeapon,
        PreparationSlotSelection selection,
        out IReadOnlyList<SkillInstanceId> characterSkillIds,
        out IReadOnlyList<SkillInstanceId> currentWeaponSkillIds,
        out IReadOnlyList<SkillInstanceId> reserveWeaponSkillIds,
        out PreparationRejectCode reject)
    {
        characterSkillIds = [];
        currentWeaponSkillIds = [];
        reserveWeaponSkillIds = [];
        reject = PreparationRejectCode.None;
        var inventory = _skillInventories[seatIndex];

        var chosenCharacter = selection.CharacterSkillInstanceIds ?? [];
        var chosenCurrent = selection.CurrentWeaponSkillInstanceIds ?? [];
        var chosenReserve = selection.ReserveWeaponSkillInstanceIds ?? [];

        if (chosenCharacter.Count > role.SkillSlotCapacity
            || chosenCurrent.Count > currentWeapon.SkillSlotCapacity
            || chosenReserve.Count > reserveWeapon.SkillSlotCapacity)
        {
            reject = PreparationRejectCode.SkillSlotCapacityExceeded;
            return false;
        }

        var assigned = new HashSet<string>(StringComparer.Ordinal);
        if (!Resolve(chosenCharacter, SkillKind.Character, out characterSkillIds, out reject)
            || !Resolve(chosenCurrent, SkillKind.Weapon, out currentWeaponSkillIds, out reject)
            || !Resolve(chosenReserve, SkillKind.Weapon, out reserveWeaponSkillIds, out reject))
        {
            return false;
        }

        return true;

        bool Resolve(
            IReadOnlyList<string> selectedIds,
            SkillKind expectedKind,
            out IReadOnlyList<SkillInstanceId> resolved,
            out PreparationRejectCode localReject)
        {
            localReject = PreparationRejectCode.None;
            var values = new List<SkillInstanceId>(selectedIds.Count);
            foreach (var selectedId in selectedIds)
            {
                if (string.IsNullOrWhiteSpace(selectedId)
                    || !inventory.TryGet(new SkillInstanceId(selectedId), out var instance))
                {
                    localReject = PreparationRejectCode.SkillNotFound;
                    resolved = [];
                    return false;
                }

                if (instance.Kind != expectedKind)
                {
                    localReject = PreparationRejectCode.SkillKindMismatch;
                    resolved = [];
                    return false;
                }

                if (!assigned.Add(selectedId))
                {
                    localReject = PreparationRejectCode.SkillAlreadyInstalled;
                    resolved = [];
                    return false;
                }

                values.Add(instance.Id);
            }

            resolved = Array.AsReadOnly(values.ToArray());
            return true;
        }
    }

    private bool TryResolveLoadout(
        RoleCoreDefinition role,
        PreparationSlotSelection selection,
        out IReadOnlyList<PreparationProducerSelection> producers,
        out IReadOnlyList<PreparationWorkbenchSelection> workbenches)
    {
        producers = [];
        workbenches = [];
        var defaults = role.Defaults;
        var defaultProducers = new List<ProducerModuleDefinition>();
        if (defaults is null)
        {
            defaultProducers.Add(role.World.Producer);
        }
        else
        {
            foreach (var producerId in defaults.ProducerIds)
            {
                var found = _content.ProducerLibrary.FirstOrDefault(p => p.DefinitionId == producerId)
                    ?? (role.World.Producer.DefinitionId == producerId ? role.World.Producer : null);
                if (found is null)
                {
                    return false;
                }
                defaultProducers.Add(found);
            }
            if (defaultProducers.Count == 0)
            {
                return false;
            }
        }
        var defaultWorkbench = (defaults is not null
                ? _content.WorkbenchLibrary.FirstOrDefault(w => w.DefinitionId == defaults.WorkbenchId)
                : null)
            ?? role.World.Workbench;
        if (defaultWorkbench is null)
        {
            return false;
        }

        var chosenProducers = selection.Producers
            ?? defaultProducers.Select((producer, index) => new PreparationProducerSelection($"p{index + 1}", producer, true)).ToArray();
        var chosenWorkbenches = selection.Workbenches
            ?? [new PreparationWorkbenchSelection("w1", defaultWorkbench, true)];

        var producerKeys = new HashSet<string>(StringComparer.Ordinal);
        var producerTemplates = new HashSet<string>(StringComparer.Ordinal);
        var resolvedProducers = new List<PreparationProducerSelection>(chosenProducers.Count);
        foreach (var item in chosenProducers)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !producerKeys.Add(item.Key)
                || !producerTemplates.Add(item.Definition.DefinitionId))
            {
                return false;
            }

            var definition = item.Definition;
            if (ContentValidation.Validate(definition, _content.Shapes).Count > 0
                || (definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.Liquid && definition.Liquid != role.World.Liquid)
                || definition.IntervalTicks <= 0
                || definition.AmountPerCycle <= 0
                || definition.BufferCapacity <= 0
                || (definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar && definition.Shape is null))
            {
                return false;
            }

            resolvedProducers.Add(item);
        }

        var workbenchKeys = new HashSet<string>(StringComparer.Ordinal);
        var workbenchTemplates = new HashSet<string>(StringComparer.Ordinal);
        var slots = new HashSet<WorkbenchSlot>();
        var resolvedWorkbenches = new List<PreparationWorkbenchSelection>(chosenWorkbenches.Count);
        foreach (var item in chosenWorkbenches)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !workbenchKeys.Add(item.Key)
                || !workbenchTemplates.Add(item.Definition.DefinitionId))
            {
                return false;
            }

            var definition = item.Definition;
            if (ContentValidation.Validate(definition, _content.Shapes).Count > 0
                || definition.JarCapacity <= 0
                || definition.LiquidCapacity <= 0
                || definition.AcceptedLiquids is null
                || !slots.Add(definition.Slot)
                || !definition.MainShapes.Concat(definition.ExtraShapes).Contains(role.World.Shape))
            {
                return false;
            }

            var normalized = definition with
            {
                AcceptedLiquids = [role.World.Liquid],
                StoredLiquidType = role.World.Liquid,
            };
            resolvedWorkbenches.Add(item with { Definition = normalized });
        }

        producers = resolvedProducers;
        workbenches = resolvedWorkbenches;
        return true;
    }

    private static DuelWeaponDefinition ToDuelWeapon(WeaponDefinition weapon)
        => new(
            weapon.Id,
            weapon.Category,
            weapon.TickModifier,
            weapon.DamagePerHit,
            weapon.HitCount,
            weapon.Range,
            (DuelAttackMode)(int)weapon.TargetMode,
            SkillSlotCapacity: weapon.SkillSlotCapacity);

    private static void RequireInstall(AuthorityChangeResult result, int unitId, string kind)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Could not install {kind} for unit {unitId}: {result.RejectCode}");
        }
    }

    private IReadOnlyList<PreparationRevealedSlotView> BuildRevealedSlots()
    {
        var slots = new List<PreparationRevealedSlotView>(_unitCapacity * 2);
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
            for (var slotIndex = 0; slotIndex < _unitCapacity; slotIndex++)
            {
                if (_selections[seatIndex][slotIndex] is not { } selection)
                {
                    continue;
                }

                slots.Add(new PreparationRevealedSlotView(
                    seatIndex * _unitCapacity + slotIndex + 1,
                    slotIndex,
                    side,
                    _positions[seatIndex][slotIndex]
                        ?? throw new InvalidOperationException("A revealed character has no battlefield position."),
                    selection.RoleId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId,
                    _weapons[selection.CurrentWeaponId].Name,
                    selection.CharacterInstanceId));
            }
        }

        return slots;
    }
}
