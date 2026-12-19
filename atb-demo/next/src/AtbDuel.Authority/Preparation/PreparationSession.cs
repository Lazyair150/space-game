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
    public const int SupportedUnitsPerSide = 3;
    public const int SupportedCellsPerSide = 3;
    public const int SupportedWeaponsPerUnit = 2;

    private sealed record Selection(string RoleId, int Cell, string CurrentWeaponId, string ReserveWeaponId);

    private readonly ContentPackV2 _content;
    private readonly Dictionary<string, RoleCoreDefinition> _roles;
    private readonly Dictionary<string, WeaponDefinition> _weapons;
    private readonly Dictionary<string, ProducerModuleDefinition> _producers;
    private readonly Dictionary<string, WorkbenchModuleDefinition> _workbenches;
    private readonly Dictionary<string, OrderModuleDefinition> _orders;
    private readonly Dictionary<string, RoleKitDefinition> _roleKits;
    private readonly Selection?[][] _selections;
    private readonly bool[] _locked = [false, false];
    private PreparationStage _stage = PreparationStage.PreparingPlayer0;
    private long _revision;

    private PreparationSession(ContentPackV2 content, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Ruleset is null
            || content.Ruleset.UnitsPerSide != SupportedUnitsPerSide
            || content.Ruleset.CellsPerSide != SupportedCellsPerSide
            || content.Ruleset.WeaponsPerUnit != SupportedWeaponsPerUnit
            || content.Ruleset.OrderSchedulerBudget <= 0)
        {
            throw new InvalidOperationException(
                "S1-c preparation supports exactly UnitsPerSide=3, CellsPerSide=3, WeaponsPerUnit=2 and a positive scheduler budget.");
        }

        _content = content;
        Seed = seed;
        ContentHash = ContentPackV2Codec.ComputeHash(content);
        _roles = content.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _weapons = content.Weapons.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _producers = content.Producers.ToDictionary(p => p.DefinitionId, StringComparer.Ordinal);
        _workbenches = content.Workbenches.ToDictionary(w => w.DefinitionId, StringComparer.Ordinal);
        _orders = content.Orders.ToDictionary(o => o.DefinitionId, StringComparer.Ordinal);
        _roleKits = content.RoleKits.ToDictionary(k => k.RoleId, StringComparer.Ordinal);
        _selections =
        [
            new Selection?[SupportedUnitsPerSide],
            new Selection?[SupportedUnitsPerSide],
        ];
    }

    public static PreparationSession Create(ContentPackV2 content, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Pack is null
            || content.Roles is null
            || content.Weapons is null
            || content.Producers is null
            || content.Workbenches is null
            || content.Orders is null
            || content.RoleKits is null)
        {
            throw new InvalidOperationException("Content pack is incomplete for preparation.");
        }

        if (content.RoleKits.Count != content.Roles.Count
            || content.Roles.Any(role => content.RoleKits.Count(k => k.RoleId == role.Id) != 1))
        {
            throw new InvalidOperationException("Each role must have exactly one explicit initial kit.");
        }

        var session = new PreparationSession(content, seed);
        foreach (var role in content.Roles)
        {
            if (!session._roleKits.ContainsKey(role.Id))
            {
                throw new InvalidOperationException($"Role '{role.Id}' has no explicit initial kit.");
            }
        }

        if (content.RoleKits.Any(kit =>
                !session._roles.ContainsKey(kit.RoleId)
                || !session._producers.ContainsKey(kit.ProducerId)
                || !session._workbenches.ContainsKey(kit.WorkbenchId)
                || !session._orders.ContainsKey(kit.OrderId)))
        {
            throw new InvalidOperationException("A role kit references a definition outside this content pack.");
        }

        return session;
    }

    public string ContentHash { get; }

    public ulong Seed { get; }

    public ContentRuleset Ruleset => _content.Ruleset;

    public PreparationStage Stage => _stage;

    public long Revision => _revision;

    /// <summary>Current seat view without a browser-supplied viewer. During preparation it returns only the acting seat's drafts.</summary>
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
            var slots = new List<PreparationDraftSlotView>(SupportedUnitsPerSide);
            for (var i = 0; i < SupportedUnitsPerSide; i++)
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
                        selection.Cell,
                        selection.CurrentWeaponId,
                        selection.ReserveWeaponId,
                        _roles[selection.RoleId].Name,
                        _weapons[selection.CurrentWeaponId].Name,
                        _weapons[selection.ReserveWeaponId].Name));
                }
            }

            return new PreparationView(_stage, _revision, acting, _locked[0], _locked[1], slots, [], false);
        }

        var revealed = BuildRevealedSlots();
        return new PreparationView(_stage, _revision, null, _locked[0], _locked[1], [], revealed, _stage == PreparationStage.Revealed);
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

        var seatIndex = SeatIndex(seat);
        var own = _selections[seatIndex];
        for (var i = 0; i < own.Length; i++)
        {
            if (i == slotIndex || own[i] is not { } other)
            {
                continue;
            }

            if (string.Equals(other.RoleId, selection.RoleId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateRole);
            }

            if (other.CurrentWeaponId == current.Id || other.ReserveWeaponId == current.Id
                || other.CurrentWeaponId == reserve.Id || other.ReserveWeaponId == reserve.Id)
            {
                return Reject(PreparationRejectCode.DuplicateWeapon);
            }

            if (other.Cell == selection.Cell)
            {
                return Reject(PreparationRejectCode.CellOccupied);
            }
        }

        var (minCell, maxCell) = CellRange(seat);
        if (selection.Cell < minCell || selection.Cell > maxCell)
        {
            return Reject(PreparationRejectCode.CellOutOfRange);
        }

        own[slotIndex] = new Selection(role.Id, selection.Cell, current.Id, reserve.Id);
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult ClearSlot(PlayerSide seat, long expectedRevision, int slotIndex)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        _selections[SeatIndex(seat)][slotIndex] = null;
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
        if (_selections[seatIndex].Any(selection => selection is null))
        {
            return Reject(PreparationRejectCode.IncompleteRoster);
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
            var units = new List<AuthorityUnitSetup>(SupportedUnitsPerSide * 2);
            var kitByUnit = new List<(int UnitId, RoleKitDefinition Kit)>();
            for (var seatIndex = 0; seatIndex < 2; seatIndex++)
            {
                var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
                for (var slotIndex = 0; slotIndex < SupportedUnitsPerSide; slotIndex++)
                {
                    var selection = _selections[seatIndex][slotIndex]
                        ?? throw new InvalidOperationException("Cannot compile an incomplete preparation.");
                    var role = _roles[selection.RoleId];
                    var current = _weapons[selection.CurrentWeaponId];
                    var reserve = _weapons[selection.ReserveWeaponId];
                    var unitId = seatIndex * SupportedUnitsPerSide + slotIndex + 1;
                    var domainId = new CharacterDomainId(unitId);
                    units.Add(new AuthorityUnitSetup
                    {
                        UnitId = unitId,
                        Side = side,
                        Cell = selection.Cell,
                        BaseTick = role.BaseTick,
                        MaxHp = role.MaxHp,
                        RoleId = role.Id,
                        RoleName = role.Name,
                        CurrentWeapon = ToDuelWeapon(current),
                        ReserveWeapon = ToDuelWeapon(reserve),
                        Domain = CharacterDomainSetup.ForRole(domainId, role, _content.Shapes),
                    });
                    kitByUnit.Add((unitId, _roleKits[role.Id]));
                }
            }

            var setup = new AuthoritySetup
            {
                Seed = Seed,
                Units = units,
                OrderSchedulerBudget = _content.Ruleset.OrderSchedulerBudget,
            };
            session = AuthoritySession.Create(setup);
            foreach (var (unitId, kit) in kitByUnit)
            {
                var producer = session.CreateProducer(unitId, _producers[kit.ProducerId]);
                RequireInstall(session.InstallModule(unitId, producer.Id.Value), unitId, "producer");
                var workbench = session.CreateWorkbench(unitId, _workbenches[kit.WorkbenchId]);
                RequireInstall(session.InstallModule(unitId, workbench.Id.Value), unitId, "workbench");
                var order = session.CreateOrder(unitId, _orders[kit.OrderId]);
                RequireInstall(session.InstallModule(unitId, order.Id.Value), unitId, "order");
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

        if (slotIndex < 0 || slotIndex >= SupportedUnitsPerSide)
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

    private static (int Min, int Max) CellRange(PlayerSide seat)
        => seat == PlayerSide.Player0 ? (1, SupportedCellsPerSide) : (SupportedCellsPerSide + 1, SupportedCellsPerSide * 2);

    private static DuelWeaponDefinition ToDuelWeapon(WeaponDefinition weapon)
        => new(
            weapon.Id,
            weapon.Category,
            weapon.TickModifier,
            weapon.DamagePerHit,
            weapon.HitCount,
            weapon.Range,
            (DuelAttackMode)(int)weapon.TargetMode);

    private static void RequireInstall(AuthorityChangeResult result, int unitId, string kind)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Could not install {kind} for unit {unitId}: {result.RejectCode}");
        }
    }

    private IReadOnlyList<PreparationRevealedSlotView> BuildRevealedSlots()
    {
        var slots = new List<PreparationRevealedSlotView>(SupportedUnitsPerSide * 2);
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
            for (var slotIndex = 0; slotIndex < SupportedUnitsPerSide; slotIndex++)
            {
                if (_selections[seatIndex][slotIndex] is not { } selection)
                {
                    continue;
                }

                slots.Add(new PreparationRevealedSlotView(
                    seatIndex * SupportedUnitsPerSide + slotIndex + 1,
                    slotIndex,
                    side,
                    selection.Cell,
                    selection.RoleId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId,
                    _weapons[selection.CurrentWeaponId].Name));
            }
        }

        return slots;
    }
}
