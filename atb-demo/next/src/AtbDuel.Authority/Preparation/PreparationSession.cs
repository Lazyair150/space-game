using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Authority-owned pre-battle preparation (ADR-0021). It is deliberately outside
/// AuthoritySession/Kernel: it owns only roster selection, locking, revelation and one-shot
/// compilation into a real AuthoritySetup. All state is private; callers receive seat-filtered
/// views and never the underlying selections of both seats.
/// </summary>
public sealed class PreparationSession
{
    public const int SupportedWeaponsPerUnit = 2;

    private sealed record Selection(
        string CharacterInstanceId,
        string RoleId,
        string CurrentWeaponId,
        string ReserveWeaponId,
        IReadOnlyList<PreparationProducerSelection> Producers,
        IReadOnlyList<PreparationWorkbenchSelection> Workbenches,
        IReadOnlyList<PreparationOrderSelection> Orders,
        IReadOnlyList<SkillInstanceId> CharacterSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> CurrentWeaponSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> ReserveWeaponSkillInstanceIds,
        IReadOnlyList<PreparationSkillOrderPlanSelection> SkillOrderPlans,
        IReadOnlyList<PreparationSkillLevelSelection> SkillLevels);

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
        // CellsPerSide is the only authority for roster capacity. ContentRuleset.UnitsPerSide is
        // retained solely as a legacy v2 serialization alias and never limits a seat.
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
            || content.Weapons is null)
        {
            throw new InvalidOperationException("Content pack is incomplete for preparation.");
        }

        foreach (var role in content.Roles)
        {
            if (role?.World is null
                || role.World.Producer is null
                || role.World.Workbench is null
                || role.World.Order is null)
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

    /// <summary>Current seat view without a browser-supplied viewer. During preparation it returns only the acting seat's drafts.</summary>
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
            selection.Orders,
            selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
            selection.SkillOrderPlans,
            selection.SkillLevels,
            selection.CharacterInstanceId);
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
                        selection.Orders,
                        selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        $"character:{selection.CharacterInstanceId}",
                        $"character:{selection.CharacterInstanceId}/weapon:{selection.CurrentWeaponId}",
                        $"character:{selection.CharacterInstanceId}/weapon:{selection.ReserveWeaponId}",
                        selection.CharacterInstanceId));
                }
            }

            var inventoryView = _skillInventories[seatIndex].Instances
                .Select(instance =>
                {
                    var definition = _content.Skills.Single(skill => skill.Id == instance.DefinitionId);
                    return new PreparationSkillInstanceView(
                        instance.Id.Value,
                        instance.DefinitionId,
                        definition.Name,
                        instance.Kind,
                        instance.Level,
                        instance.OrderPlans,
                        definition);
                })
                .ToArray();
            return new PreparationView(_stage, _revision, acting, _locked[0], _locked[1], slots, [], false, _unitCapacity, _cellsPerSide, inventoryView);
        }

        var revealed = BuildRevealedSlots();
        return new PreparationView(_stage, _revision, null, _locked[0], _locked[1], [], revealed, _stage == PreparationStage.Revealed, _unitCapacity, _cellsPerSide, []);
    }

    /// <summary>
    /// Seat-addressed read. During preparation only the acting seat can read; no seat can read the
    /// other seat's drafts, and there is no omniscient browser-facing snapshot.
    /// </summary>
    public PreparationView GetView(PlayerSide viewer)
    {
        if (_stage == PreparationStage.PreparingPlayer0 && viewer != PlayerSide.Player0
            || _stage == PreparationStage.PreparingPlayer1 && viewer != PlayerSide.Player1)
        {
            throw new InvalidOperationException("Preparation drafts are visible only to the acting seat.");
        }

        return GetCurrentView();
    }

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

        if (string.Equals(current.Id, reserve.Id, StringComparison.Ordinal))
        {
            return Reject(PreparationRejectCode.DuplicateWeapon);
        }

        if (!TryResolveLoadout(role, selection, out var producers, out var workbenches, out var orders))
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        var seatIndex = SeatIndex(seat);
        var characterInstanceId = string.IsNullOrWhiteSpace(selection.CharacterInstanceId)
            ? $"legacy-seat:{seatIndex}:slot:{slotIndex}"
            : selection.CharacterInstanceId.Trim();
        if (!TryResolveSkillAssignments(
                seatIndex,
                slotIndex,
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

        }

        if (!TryResolveSkillLevels(seatIndex, selection.SkillLevels, out var leveledInventory, out var levelReject))
            return Reject(levelReject);
        if (!TryResolveSkillOrderPlans(seatIndex, selection.SkillOrderPlans, leveledInventory, out var updatedInventory, out var orderPlanReject))
            return Reject(orderPlanReject);

        own[slotIndex] = new Selection(
            characterInstanceId,
            role.Id,
            current.Id,
            reserve.Id,
            producers,
            workbenches,
            orders,
            characterSkillIds,
            currentWeaponSkillIds,
            reserveWeaponSkillIds,
            selection.SkillOrderPlans ?? [],
            selection.SkillLevels ?? []);
        _skillInventories[seatIndex] = updatedInventory;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// Assigns a roster character to an independent battlefield position. This command changes
    /// formation only; role, weapon, skill and resource configuration remain untouched.
    /// </summary>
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

        // Assigning an occupied formation cell swaps the two roster occupants atomically.
        // A formation rearrangement never mutates either character's loadout or identity.
        var otherSlot = Array.FindIndex(_positions[seatIndex], position => position == cell);
        var previousCell = _positions[seatIndex][slotIndex];
        if (otherSlot >= 0)
        {
            // An unplaced character cannot displace an already placed character. Place it in an
            // empty cell first; once placed, occupied destinations become ordinary swaps.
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
    /// Any failure disposes every partially created object; the session is not marked Consumed
    /// unless compilation fully succeeds. After success the original preparation is immutable.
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
                        CurrentWeaponInstanceId = $"character:{selection.CharacterInstanceId}/weapon:{selection.CurrentWeaponId}",
                        ReserveWeaponInstanceId = $"character:{selection.CharacterInstanceId}/weapon:{selection.ReserveWeaponId}",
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
                var selection = FindSelection(unit.Side, unit.UnitId);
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
                foreach (var item in selection.Orders
                    .OrderBy(o => o.Definition.DefinitionId, StringComparer.Ordinal)
                    .ThenBy(o => o.Key, StringComparer.Ordinal))
                {
                    var order = session.CreateOrder(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, order.Id.Value), unit.UnitId, "order");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, order.Id.Value), unit.UnitId, "order disable");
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

    private Selection FindSelection(PlayerSide side, int unitId)
    {
        var seatIndex = SeatIndex(side);
        var slotIndex = unitId - seatIndex * _unitCapacity - 1;
        if (slotIndex < 0 || slotIndex >= _unitCapacity || _selections[seatIndex][slotIndex] is not { } selection)
        {
            throw new InvalidOperationException($"Compiled unit {unitId} has no preparation selection.");
        }

        return selection;
    }

    private SkillLibrary BuildSkillInventory(int seatIndex)
    {
        var libraryId = $"seat:{seatIndex}";
        var grants = (_content.Roles ?? [])
            .SelectMany(role => role.DefaultSkillOrderPlans ?? [])
            .Concat((_content.Weapons ?? []).SelectMany(weapon => weapon.DefaultSkillOrderPlans ?? []))
            .ToArray();
        var orderDefinitions = (_content.OrderLibrary ?? []).ToArray();
        var instances = new List<SkillInstance>();

        foreach (var skill in _content.Skills.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            var plans = new List<SkillOrderPlanDefinition>();
            plans.AddRange(grants
                .Where(grant => string.Equals(grant.SkillDefinitionId, skill.Id, StringComparison.Ordinal))
                .Select(grant => new SkillOrderPlanDefinition(grant.Id, grant.OrderDefinitionId, grant.Difficulty)));

            plans.AddRange(orderDefinitions
                .Where(order => string.Equals(order.SkillId, skill.Id, StringComparison.Ordinal))
                .Select(order => new SkillOrderPlanDefinition(
                    $"order:{order.DefinitionId}:difficulty:{order.Difficulty}",
                    order.DefinitionId,
                    order.Difficulty)));

            plans.AddRange((_content.Roles ?? [])
                .Where(role => string.Equals(role.World.Order.SkillId, skill.Id, StringComparison.Ordinal))
                .Select(role => role.World.Order)
                .Select(order => new SkillOrderPlanDefinition(
                    $"order:{order.DefinitionId}:difficulty:{order.Difficulty}",
                    order.DefinitionId,
                    order.Difficulty)));

            var byOrder = new Dictionary<string, SkillOrderPlanDefinition>(StringComparer.Ordinal);
            foreach (var plan in plans.OrderBy(item => item.Id, StringComparer.Ordinal))
            {
                var order = orderDefinitions.FirstOrDefault(item =>
                    string.Equals(item.DefinitionId, plan.OrderDefinitionId, StringComparison.Ordinal))
                    ?? (_content.Roles ?? []).Select(role => role.World.Order).FirstOrDefault(item =>
                        string.Equals(item.DefinitionId, plan.OrderDefinitionId, StringComparison.Ordinal));
                if (order is null)
                    continue;

                // Keep the plan even when this order is below the first skill-level
                // threshold. Such an order remains a valid configured order but cannot
                // trigger the skill until its actual Jar demand reaches level 1.
                var normalizedPlan = plan;

                if (byOrder.ContainsKey(plan.OrderDefinitionId))
                    continue;
                byOrder.Add(plan.OrderDefinitionId, normalizedPlan);
            }

            // Inventory multiplicity is authored per skill definition. Every copy has a
            // stable identity; installation uniqueness applies to the instance, not definition.
            for (var copyIndex = 1; copyIndex <= skill.InventoryCopies; copyIndex++)
            {
                instances.Add(new SkillInstance(
                    new SkillInstanceId($"{libraryId}/skill:{skill.Id}:copy:{copyIndex}"),
                    skill.Id,
                    SkillOwnerRef.PublicLibrary(libraryId),
                    Array.AsReadOnly(byOrder.Values.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray()),
                    skill.Kind,
                    skill.DefaultLevel).Validate());
            }
        }

        return new SkillLibrary(instances);
    }

    private bool TryResolveSkillLevels(
        int seatIndex,
        IReadOnlyList<PreparationSkillLevelSelection>? selections,
        out SkillLibrary updatedInventory,
        out PreparationRejectCode reject)
    {
        // Kept for request compatibility with older clients. Skill level is never
        // selected on an instance; every order resolves it from its actual Jar demand.
        updatedInventory = _skillInventories[seatIndex];
        reject = PreparationRejectCode.None;
        return true;
    }

    private bool TryResolveSkillOrderPlans(
        int seatIndex,
        IReadOnlyList<PreparationSkillOrderPlanSelection>? selections,
        SkillLibrary sourceInventory,
        out SkillLibrary updatedInventory,
        out PreparationRejectCode reject)
    {
        var currentInventory = sourceInventory;
        updatedInventory = currentInventory;
        reject = PreparationRejectCode.None;
        if (selections is null)
            return true;

        var bySkill = new Dictionary<string, List<SkillOrderPlanDefinition>>(StringComparer.Ordinal);
        var seenPlanIds = new HashSet<(string SkillId, string PlanId)>();
        foreach (var selection in selections)
        {
            if (selection is null
                || string.IsNullOrWhiteSpace(selection.SkillInstanceId)
                || string.IsNullOrWhiteSpace(selection.PlanId)
                || string.IsNullOrWhiteSpace(selection.OrderDefinitionId)
                || !currentInventory.TryGet(new SkillInstanceId(selection.SkillInstanceId), out _))
            {
                reject = PreparationRejectCode.SkillNotFound;
                return false;
            }

            if (!seenPlanIds.Add((selection.SkillInstanceId, selection.PlanId)))
            {
                reject = PreparationRejectCode.InvalidLoadout;
                return false;
            }

            var order = (_content.OrderLibrary ?? [])
                .FirstOrDefault(item => string.Equals(item.DefinitionId, selection.OrderDefinitionId, StringComparison.Ordinal))
                ?? (_content.Roles ?? [])
                    .Select(role => role.World.Order)
                    .FirstOrDefault(item => string.Equals(item.DefinitionId, selection.OrderDefinitionId, StringComparison.Ordinal));
            if (order is null
                || !currentInventory.TryGet(new SkillInstanceId(selection.SkillInstanceId), out var selectedSkillInstance))
            {
                reject = PreparationRejectCode.InvalidLoadout;
                return false;
            }

            var selectedSkillDefinition = _content.Skills.FirstOrDefault(skill => skill.Id == selectedSkillInstance.DefinitionId);
            if (selectedSkillDefinition is null)
            {
                reject = PreparationRejectCode.InvalidLoadout;
                return false;
            }

            // Order plans bind an instance to an order definition only. A recipe below
            // level 1 is still a valid plan; it simply cannot trigger the skill on delivery.
            var resolvedDifficulty = selection.Difficulty;

            if (!IsValidEffectProfile(selection.EffectProfile))
            {
                reject = PreparationRejectCode.InvalidLoadout;
                return false;
            }

            if (!bySkill.TryGetValue(selection.SkillInstanceId, out var plans))
            {
                plans = [];
                bySkill.Add(selection.SkillInstanceId, plans);
            }

            if (plans.Any(plan => string.Equals(plan.OrderDefinitionId, selection.OrderDefinitionId, StringComparison.Ordinal)))
            {
                reject = PreparationRejectCode.InvalidLoadout;
                return false;
            }

            plans.Add(new SkillOrderPlanDefinition(
                selection.PlanId,
                selection.OrderDefinitionId,
                resolvedDifficulty,
                selection.EffectProfile));
        }

        var updated = new List<SkillInstance>(currentInventory.Instances.Count);
        foreach (var instance in currentInventory.Instances)
        {
            var plans = bySkill.TryGetValue(instance.Id.Value, out var configured)
                ? Array.AsReadOnly(configured.OrderBy(plan => plan.Id, StringComparer.Ordinal).ToArray())
                : [];
            updated.Add((instance with { OrderPlans = plans }).Validate());
        }

        updatedInventory = new SkillLibrary(updated);
        return true;
    }

    private static bool IsValidEffectProfile(SkillEffectProfileDefinition? profile) =>
        profile is null
        || (profile.EffectMultiplier is null or > 0)
        && (profile.Value is null or > 0)
        && (profile.Range is null or >= 0)
        && (profile.MaxTargets is null or > 0)
        && (profile.Effect is null || Enum.IsDefined(profile.Effect.Value))
        && (profile.TargetSide is null || Enum.IsDefined(profile.TargetSide.Value))
        && (profile.TargetMode is null || Enum.IsDefined(profile.TargetMode.Value));

    private bool TryResolveSkillAssignments(
        int seatIndex,
        int slotIndex,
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
        var libraryId = $"seat:{seatIndex}";

        var chosenCharacter = selection.CharacterSkillInstanceIds
            ?? (role.DefaultSkillIds ?? []).Select(id => $"{libraryId}/skill:{id}:copy:{slotIndex + 1}").ToArray();
        var chosenCurrent = selection.CurrentWeaponSkillInstanceIds
            ?? (currentWeapon.DefaultSkillIds ?? []).Select(id => $"{libraryId}/skill:{id}:copy:{slotIndex * 2 + 1}").ToArray();
        var chosenReserve = selection.ReserveWeaponSkillInstanceIds
            ?? (reserveWeapon.DefaultSkillIds ?? []).Select(id => $"{libraryId}/skill:{id}:copy:{slotIndex * 2 + 2}").ToArray();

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
            return false;

        foreach (var other in _selections[seatIndex].Where((item, index) => index != slotIndex && item is not null).Cast<Selection>())
        {
            foreach (var existingId in other.CharacterSkillInstanceIds
                         .Concat(other.CurrentWeaponSkillInstanceIds)
                         .Concat(other.ReserveWeaponSkillInstanceIds))
            {
                if (assigned.Contains(existingId.Value))
                {
                    reject = PreparationRejectCode.SkillAlreadyInstalled;
                    return false;
                }
            }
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
        out IReadOnlyList<PreparationWorkbenchSelection> workbenches,
        out IReadOnlyList<PreparationOrderSelection> orders)
    {
        producers = [];
        workbenches = [];
        orders = [];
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
        var defaultOrder = (defaults is not null
                ? _content.OrderLibrary.FirstOrDefault(o => o.DefinitionId == defaults.OrderId)
                : null)
            ?? role.World.Order;
        if (defaultWorkbench is null || defaultOrder is null)
        {
            return false;
        }

        var chosenProducers = selection.Producers
            ?? defaultProducers.Select((producer, index) => new PreparationProducerSelection($"p{index + 1}", producer, true)).ToArray();
        var chosenWorkbenches = selection.Workbenches
            ?? [new PreparationWorkbenchSelection("w1", defaultWorkbench, true)];
        var chosenOrders = selection.Orders
            ?? [new PreparationOrderSelection("o1", defaultOrder, true)];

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

        var orderKeys = new HashSet<string>(StringComparer.Ordinal);
        var orderTemplates = new HashSet<string>(StringComparer.Ordinal);
        var resolvedOrders = new List<PreparationOrderSelection>(chosenOrders.Count);
        foreach (var item in chosenOrders)
        {
            if (item?.Definition is null
                || string.IsNullOrWhiteSpace(item.Key)
                || string.IsNullOrWhiteSpace(item.Definition.DefinitionId)
                || !orderKeys.Add(item.Key)
                || !orderTemplates.Add(item.Definition.DefinitionId))
            {
                return false;
            }

            var definition = item.Definition;
            if (ContentValidation.Validate(definition, _content.Shapes).Count > 0
                || definition.Requirements is null
                || definition.Requirements.Any(r => r is null || r.Liquid != role.World.Liquid || r.Count <= 0))
            {
                return false;
            }

            var currentWeapon = _weapons[selection.CurrentWeaponId];
            var reserveWeapon = _weapons[selection.ReserveWeaponId];
            var grants = (role.DefaultSkillOrderPlans ?? [])
                .Concat(currentWeapon.DefaultSkillOrderPlans ?? [])
                .Concat(reserveWeapon.DefaultSkillOrderPlans ?? [])
                .Where(grant => string.Equals(grant.OrderDefinitionId, definition.DefinitionId, StringComparison.Ordinal))
                .ToArray();
            if (definition.SkillId is null && grants.Length == 0)
                return false;

            if (definition.SkillId is { } legacySkillId)
            {
                var boundSkill = _content.Skills.FirstOrDefault(skill => skill.Id == legacySkillId);
                if (boundSkill is null)
                    return false;
                var legacyTier = boundSkill.PowerTiers is { Count: > 0 }
                    ? boundSkill.PowerTiers.SingleOrDefault(candidate => candidate.Difficulty == definition.Difficulty)
                    : new SkillPowerTierDefinition(definition.Difficulty, boundSkill.Value, boundSkill.MaxTargets);
                if (legacyTier is null || definition.Requirements.Sum(requirement => (long)requirement.Count) < legacyTier.MinimumTotalJars)
                    return false;
            }

            foreach (var grant in grants)
            {
                if (grant.Difficulty != definition.Difficulty)
                    return false;
                var boundSkill = _content.Skills.FirstOrDefault(skill => skill.Id == grant.SkillDefinitionId);
                if (boundSkill is null)
                    return false;
                var tier = boundSkill.PowerTiers is { Count: > 0 }
                    ? boundSkill.PowerTiers.SingleOrDefault(candidate => candidate.Difficulty == grant.Difficulty)
                    : grant.Difficulty == boundSkill.Value
                        ? new SkillPowerTierDefinition(grant.Difficulty, boundSkill.Value, boundSkill.MaxTargets)
                        : null;
                if (tier is null || definition.Requirements.Sum(requirement => (long)requirement.Count) < tier.MinimumTotalJars)
                    return false;
            }

            resolvedOrders.Add(item);
        }

        producers = resolvedProducers;
        workbenches = resolvedWorkbenches;
        orders = resolvedOrders;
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
            weapon.DefaultSkillIds,
            weapon.DefaultSkillOrderPlans,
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
