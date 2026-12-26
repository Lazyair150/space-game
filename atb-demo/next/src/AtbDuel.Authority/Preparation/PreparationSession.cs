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

    /// <summary>
    /// Composition owned by one character individual in a seat's roster: equipment and slot
    /// placement. It never carries deployment (roster slot index, battlefield cell): that is a
    /// separate relation held by <see cref="_deployments"/>.
    /// </summary>
    private sealed record Composition(
        string CharacterInstanceId,
        string RoleId,
        string? CurrentWeaponId,
        string? ReserveWeaponId,
        string? CurrentWeaponInstanceId,
        string? ReserveWeaponInstanceId,
        IReadOnlyList<PreparationProducerSelection> Producers,
        IReadOnlyList<PreparationWorkbenchSelection> Workbenches,
        IReadOnlyList<SkillInstanceId> CharacterSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> CurrentWeaponSkillInstanceIds,
        IReadOnlyList<SkillInstanceId> ReserveWeaponSkillInstanceIds,
        IReadOnlyList<string> ArmorIds)
    {
        public IEnumerable<SkillInstanceId> AllSkillIds =>
            CharacterSkillInstanceIds.Concat(CurrentWeaponSkillInstanceIds).Concat(ReserveWeaponSkillInstanceIds);
    }

    private readonly ContentPackV2 _content;
    private readonly Dictionary<string, RoleCoreDefinition> _roles;
    private readonly Dictionary<string, WeaponDefinition> _weapons;
    private readonly Dictionary<string, ArmorDefinition> _armors;
    private readonly BattlefieldDefinition _battlefield;
    private readonly PhaseGraphDefinition _phaseGraph;
    private readonly TempoDefinition _tempo;
    private readonly VisibilityDefinition _visibility;
    private readonly RuleSetDefinition _ruleSet;
    private readonly int[] _seatCapacity;
    private readonly int[] _seatUnitOffset;
    private readonly int _maxSeatsPerSide;
    // One composition per character individual, keyed by character instance id across the seat.
    private readonly Dictionary<string, Composition>[] _compositions;
    // Deployment relation: which character individual occupies each roster slot. Slots own no
    // equipment or configuration.
    private readonly string?[][] _deployments;
    // Formation is a separate authority-owned relation: roster identity/configuration never owns a cell.
    private readonly int?[][] _positions;
    // Skill libraries are owned by character individuals (keyed by character instance id), not by seats.
    private readonly Dictionary<string, SkillLibrary>[] _skillLibraries;
    private readonly Dictionary<string, SkillDefinition> _skills;
    // Skill definition id -> role ids allowed to install it. Unmapped skills are general
    // character skills every role may equip.
    private readonly Dictionary<string, HashSet<string>> _exclusiveSkillRoles;
    private readonly bool[] _locked = [false, false];
    private readonly PreparationProtocolDefinition _protocol;
    private PreparationNode _node;
    private long _revision;

    private PreparationSession(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition battlefield,
        PreparationProtocolDefinition protocol,
        PhaseGraphDefinition phaseGraph,
        TempoDefinition tempo,
        VisibilityDefinition visibility,
        RuleSetDefinition ruleSet)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Ruleset is null
            || content.Ruleset.WeaponsPerUnit != SupportedWeaponsPerUnit
            || content.Ruleset.OrderSchedulerBudget <= 0)
        {
            throw new InvalidOperationException(
                "Preparation requires two weapon slots on each unit and a positive scheduler budget.");
        }

        _battlefield = battlefield ?? throw new ArgumentNullException(nameof(battlefield));
        _protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
        _phaseGraph = phaseGraph ?? throw new ArgumentNullException(nameof(phaseGraph));
        _tempo = tempo ?? throw new ArgumentNullException(nameof(tempo));
        _visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
        _ruleSet = ruleSet ?? throw new ArgumentNullException(nameof(ruleSet));
        _node = _protocol.Initial;
        _seatCapacity =
        [
            battlefield.SeatCapacity(BattlefieldSide.Player0),
            battlefield.SeatCapacity(BattlefieldSide.Player1),
        ];
        if (_seatCapacity[0] < 1 || _seatCapacity[1] < 1)
        {
            throw new InvalidOperationException("Preparation requires at least one deployable seat per side on the battlefield.");
        }

        _seatUnitOffset = [0, _seatCapacity[0]];
        _maxSeatsPerSide = Math.Max(_seatCapacity[0], _seatCapacity[1]);

        _content = content;
        Seed = seed;
        ContentHash = ContentPackV2Codec.ComputeHash(content);
        _roles = content.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _weapons = content.Weapons.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _armors = content.ArmorLibrary.ToDictionary(armor => armor.Id, StringComparer.Ordinal);
        _skills = content.Skills.ToDictionary(skill => skill.Id, StringComparer.Ordinal);
        _exclusiveSkillRoles = content.Skills
            .Where(skill => skill?.ExclusiveRoleIds is { Count: > 0 })
            .ToDictionary(
                skill => skill.Id,
                skill => skill.ExclusiveRoleIds!.ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
        _skillLibraries =
        [
            new Dictionary<string, SkillLibrary>(StringComparer.Ordinal),
            new Dictionary<string, SkillLibrary>(StringComparer.Ordinal),
        ];
        _compositions =
        [
            new Dictionary<string, Composition>(StringComparer.Ordinal),
            new Dictionary<string, Composition>(StringComparer.Ordinal),
        ];
        _deployments =
        [
            new string?[_seatCapacity[0]],
            new string?[_seatCapacity[1]],
        ];
        _positions =
        [
            new int?[_seatCapacity[0]],
            new int?[_seatCapacity[1]],
        ];
    }

    public static PreparationSession Create(
        ContentPackV2 content,
        ulong seed,
        BattlefieldDefinition? battlefield = null,
        PreparationProtocolDefinition? protocol = null,
        PhaseGraphDefinition? phaseGraph = null,
        TempoDefinition? tempo = null,
        VisibilityDefinition? visibility = null,
        RuleSetDefinition? ruleSet = null)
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
            // A null World is a legal role shape (no resource system). Only a present world must
            // be complete enough to build an embedded resource domain from.
            if (role?.World is { } world
                && (world.Producer is null || world.Workbench is null))
            {
                throw new InvalidOperationException($"Role '{role.Id}' has an incomplete embedded resource-world construct.");
            }
        }

        if (content.Roles.Any(role => string.IsNullOrWhiteSpace(role.Id))
            || content.Roles.Select(role => role.Id).Distinct(StringComparer.Ordinal).Count() != content.Roles.Count)
        {
            throw new InvalidOperationException("Each role must have a unique non-empty id.");
        }

        var field = battlefield ?? BattlefieldDefinition.Linear(content.Ruleset.CellsPerSide);
        return new PreparationSession(
            content,
            seed,
            field,
            protocol ?? PreparationProtocolDefinition.Standard,
            phaseGraph ?? PhaseGraphDefinition.Standard,
            tempo ?? TempoDefinition.Standard,
            visibility ?? VisibilityDefinition.Standard,
            ruleSet ?? RuleSetDefinition.Standard);
    }

    public string ContentHash { get; }

    public ulong Seed { get; }

    public ContentRuleset Ruleset => _content.Ruleset;

    public PreparationStage Stage => (PreparationStage)(int)_node;

    public PreparationProtocolDefinition Protocol => _protocol;

    public PlayerSide? InitialActingSeat =>
        _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer0)
            ? PlayerSide.Player0
            : _protocol.Allows(_protocol.Initial, PreparationCapability.DraftPlayer1)
                ? PlayerSide.Player1
                : null;
    public BattlefieldDefinition Battlefield => _battlefield;
    public PhaseGraphDefinition PhaseGraph => _phaseGraph;
    public TempoDefinition Tempo => _tempo;
    public VisibilityDefinition Visibility => _visibility;
    public RuleSetDefinition RuleSet => _ruleSet;

    private bool IsConsumed => _protocol.Allows(_node, PreparationCapability.Consumed);
    private bool IsRevealed => _protocol.Allows(_node, PreparationCapability.Reveal);
    private bool IsDrafting => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        || _protocol.Allows(_node, PreparationCapability.DraftPlayer1);
    private PlayerSide? DraftingSeat => _protocol.Allows(_node, PreparationCapability.DraftPlayer0)
        ? PlayerSide.Player0
        : _protocol.Allows(_node, PreparationCapability.DraftPlayer1)
            ? PlayerSide.Player1
            : null;

    public long Revision => _revision;

    /// <summary>Advances the optimistic-concurrency token for a Host-owned collection mutation.</summary>
    public void AdvanceRevisionForExternalMutation() => _revision++;

    /// <summary>Character-owned skill library; the individual's library is materialized on first use.</summary>
    public SkillLibrary GetSkillInventory(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a skill library.", nameof(characterInstanceId));
        return GetOrCreateSkillLibrary(SeatIndex(seat), characterInstanceId);
    }

    /// <summary>Restores persisted per-character skill libraries before the seat begins its draft.</summary>
    public void RestoreSkillLibraries(PlayerSide seat, IReadOnlyDictionary<string, SkillLibrary> libraries)
    {
        ArgumentNullException.ThrowIfNull(libraries);
        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex].Any(id => id is not null))
            throw new InvalidOperationException("Skill libraries can only be restored before the seat begins its draft.");
        _skillLibraries[seatIndex].Clear();
        foreach (var pair in libraries)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
                continue;
            _skillLibraries[seatIndex][pair.Key] = pair.Value;
        }
    }

    /// <summary>Registers one character individual's skill library while its seat is still drafting.</summary>
    public void RegisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId, SkillLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a skill library.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill libraries can only be registered while the seat is drafting.");
        _skillLibraries[seatIndex][characterInstanceId] = library;
    }

    /// <summary>Removes an individual's skill library from its previous seat during an ownership transfer.</summary>
    public bool UnregisterCharacterSkillLibrary(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            throw new ArgumentException("A character instance id is required for a skill library.", nameof(characterInstanceId));
        var seatIndex = SeatIndex(seat);
        if (_locked[seatIndex] || !IsDrafting)
            throw new InvalidOperationException("Skill libraries can only be removed while the seat is drafting.");
        return _skillLibraries[seatIndex].Remove(characterInstanceId);
    }

    public bool IsCharacterDeployed(PlayerSide seat, string characterInstanceId)
    {
        if (string.IsNullOrWhiteSpace(characterInstanceId))
            return false;
        var seatIndex = SeatIndex(seat);
        return _deployments[seatIndex].Any(id => string.Equals(id, characterInstanceId, StringComparison.Ordinal));
    }

    /// <summary>Finds which character individual owns an installed skill individual within a seat.</summary>
    public bool TryResolveSkillLibraryOwner(PlayerSide seat, string skillInstanceId, out string characterInstanceId)
    {
        var seatIndex = SeatIndex(seat);
        if (!string.IsNullOrWhiteSpace(skillInstanceId))
        {
            var skillId = new SkillInstanceId(skillInstanceId);
            foreach (var pair in _skillLibraries[seatIndex])
            {
                if (pair.Value.Contains(skillId))
                {
                    characterInstanceId = pair.Key;
                    return true;
                }
            }
        }

        characterInstanceId = string.Empty;
        return false;
    }

    /// <summary>Snapshot of one saved lineup slot for persistence by the Host.</summary>
    public PreparationSlotSelection GetSelection(PlayerSide seat, int slotIndex)
    {
        var seatIndex = SeatIndex(seat);
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex])
            throw new ArgumentOutOfRangeException(nameof(slotIndex));

        var characterInstanceId = _deployments[seatIndex][slotIndex]
            ?? throw new InvalidOperationException("The requested preparation slot is empty.");
        var selection = _compositions[seatIndex][characterInstanceId];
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
            selection.ReserveWeaponInstanceId,
            selection.ArmorIds);
    }

    public PreparationView GetCurrentView()
    {
        var acting = DraftingSeat;
        if (acting is not null)
        {
            var seatIndex = acting == PlayerSide.Player0 ? 0 : 1;
            var slots = new List<PreparationDraftSlotView>(_seatCapacity[seatIndex]);
            for (var i = 0; i < _seatCapacity[seatIndex]; i++)
            {
                if (_deployments[seatIndex][i] is not { } deployedCharacterId)
                {
                    slots.Add(new PreparationDraftSlotView(i, null, null, null, null, null, null, null));
                }
                else
                {
                    var selection = _compositions[seatIndex][deployedCharacterId];
                    slots.Add(new PreparationDraftSlotView(
                        i,
                        selection.RoleId,
                        _positions[seatIndex][i],
                        selection.CurrentWeaponId,
                        selection.ReserveWeaponId,
                        _roles[selection.RoleId].Name,
                        selection.CurrentWeaponId is null ? null : _weapons[selection.CurrentWeaponId].Name,
                        selection.ReserveWeaponId is null ? null : _weapons[selection.ReserveWeaponId].Name,
                        selection.Producers,
                        selection.Workbenches,
                        selection.CharacterSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.CurrentWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        selection.ReserveWeaponSkillInstanceIds.Select(id => id.Value).ToArray(),
                        $"character:{selection.CharacterInstanceId}",
                        selection.CurrentWeaponInstanceId,
                        selection.ReserveWeaponInstanceId,
                        selection.CharacterInstanceId,
                        selection.ArmorIds,
                        selection.ArmorIds.Select(id => _armors.TryGetValue(id, out var armor) ? armor.Name : id).ToArray()));
                }
            }

            var libraryViews = _skillLibraries[seatIndex]
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new PreparationCharacterSkillLibraryView(
                    pair.Key,
                    BuildSkillInstanceViews(pair.Value)))
                .ToArray();
            return new PreparationView(Stage, _revision, acting, _locked[0], _locked[1], slots, [], false, _maxSeatsPerSide, _battlefield, libraryViews, _protocol.Id)
            {
                InitialActingSeat = InitialActingSeat,
            };
        }

        var revealed = BuildRevealedSlots();
        return new PreparationView(Stage, _revision, null, _locked[0], _locked[1], [], revealed, IsRevealed, _maxSeatsPerSide, _battlefield, [], _protocol.Id)
        {
            InitialActingSeat = InitialActingSeat,
        };
    }

    /// <summary>Seat-addressed read; during preparation only the acting seat can read its own draft.</summary>
    public PreparationView GetView(PlayerSide viewer)
    {
        if (DraftingSeat is { } draftingSeat && viewer != draftingSeat)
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

        // Empty weapon ids are legal: the character simply wields nothing in that slot. Any
        // non-empty id must resolve to a known template allowed by the role.
        var current = FindWeapon(selection.CurrentWeaponId, out var currentWeaponReject);
        if (currentWeaponReject is not null)
        {
            return Reject(currentWeaponReject.Value);
        }

        var reserve = FindWeapon(selection.ReserveWeaponId, out var reserveWeaponReject);
        if (reserveWeaponReject is not null)
        {
            return Reject(reserveWeaponReject.Value);
        }

        if ((current is not null && !role.WeaponCategories.Contains(current.Category, StringComparer.Ordinal))
            || (reserve is not null && !role.WeaponCategories.Contains(reserve.Category, StringComparer.Ordinal)))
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

        string? currentWeaponInstanceId = current is null
            ? null
            : string.IsNullOrWhiteSpace(selection.CurrentWeaponInstanceId)
                ? $"weapon:seat{seatIndex}:slot{slotIndex}:current:{current.Id}"
                : selection.CurrentWeaponInstanceId.Trim();
        string? reserveWeaponInstanceId = reserve is null
            ? null
            : string.IsNullOrWhiteSpace(selection.ReserveWeaponInstanceId)
                ? $"weapon:seat{seatIndex}:slot{slotIndex}:reserve:{reserve.Id}"
                : selection.ReserveWeaponInstanceId.Trim();
        if (currentWeaponInstanceId is not null
            && reserveWeaponInstanceId is not null
            && string.Equals(currentWeaponInstanceId, reserveWeaponInstanceId, StringComparison.Ordinal))
        {
            return Reject(PreparationRejectCode.DuplicateWeapon);
        }

        var deployments = _deployments[seatIndex];
        for (var i = 0; i < deployments.Length; i++)
        {
            if (i == slotIndex || deployments[i] is not { } otherId)
            {
                continue;
            }

            if (string.Equals(otherId, characterInstanceId, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateCharacter);
            }

            var other = _compositions[seatIndex][otherId];
            if (string.Equals(other.RoleId, role.Id, StringComparison.Ordinal))
            {
                return Reject(PreparationRejectCode.DuplicateRole);
            }

            if (WeaponsClash(other, currentWeaponInstanceId) || WeaponsClash(other, reserveWeaponInstanceId))
            {
                return Reject(PreparationRejectCode.DuplicateWeapon);
            }
        }

        static bool WeaponsClash(Composition other, string? instanceId)
            => instanceId is not null
               && (string.Equals(other.CurrentWeaponInstanceId, instanceId, StringComparison.Ordinal)
                   || string.Equals(other.ReserveWeaponInstanceId, instanceId, StringComparison.Ordinal));

        var armorIds = selection.ArmorIds ?? role.Defaults?.ArmorIds ?? [];
        var seenArmors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var armorId in armorIds)
        {
            if (string.IsNullOrWhiteSpace(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
            if (!seenArmors.Add(armorId))
            {
                return Reject(PreparationRejectCode.DuplicateArmor);
            }
            if (!_armors.ContainsKey(armorId))
            {
                return Reject(PreparationRejectCode.UnknownArmor);
            }
        }

        if (!TryResolveSkillAssignments(
                seatIndex,
                characterInstanceId,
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

        // Skill individuals are owned by the character; the selection only references instances
        // from this character's own library, so no cross-character movement is possible.
        _compositions[seatIndex][characterInstanceId] = new Composition(
            characterInstanceId,
            role.Id,
            current?.Id,
            reserve?.Id,
            currentWeaponInstanceId,
            reserveWeaponInstanceId,
            producers,
            workbenches,
            characterSkillIds,
            currentWeaponSkillIds,
            reserveWeaponSkillIds,
            armorIds);
        _deployments[seatIndex][slotIndex] = characterInstanceId;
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
        if (string.IsNullOrWhiteSpace(skillInstanceId)
            || !TryResolveSkillLibraryOwner(seat, skillInstanceId, out var ownerCharacterId)
            || !_skillLibraries[seatIndex][ownerCharacterId].TryGet(new SkillInstanceId(skillInstanceId), out var instance))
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

        var definition = _skills[instance.DefinitionId];
        var belowFloor = ValidateOrderTierFloor(definition, normalized);
        if (belowFloor is not null)
        {
            return Reject(belowFloor.Value);
        }

        foreach (var composition in _compositions[seatIndex].Values)
        {
            if (!composition.AllSkillIds.Any(id => string.Equals(id.Value, skillInstanceId, StringComparison.Ordinal)))
            {
                continue;
            }

            var installedReject = ValidateOrdersForRole(definition, normalized, _roles[composition.RoleId]);
            if (installedReject is not null)
            {
                return Reject(installedReject.Value);
            }
        }

        _skillLibraries[seatIndex][ownerCharacterId] = _skillLibraries[seatIndex][ownerCharacterId].Replace(instance.WithOrders(normalized));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// Enabled orders must at least reach the skill's lowest effect level; an order below Lv.1
    /// can never produce an action, so it is rejected at configuration time instead of silently
    /// disappearing from the candidate list.
    /// </summary>
    private static PreparationRejectCode? ValidateOrderTierFloor(
        SkillDefinition definition,
        IReadOnlyList<SkillOrderInstance> orders)
    {
        var minimum = definition.PowerTiers?.OrderBy(tier => tier.Level).FirstOrDefault()?.MinimumTotalJars;
        if (minimum is not { } floor)
        {
            return null;
        }

        foreach (var order in orders)
        {
            if (order.Enabled && order.TotalJars < floor)
            {
                return PreparationRejectCode.OrderBelowMinimumTier;
            }
        }

        return null;
    }

    /// <summary>
    /// The resource domain only accepts the installing role's liquid, so an enabled order that
    /// demands another liquid can never be delivered by this role. Checked both when installing
    /// a skill into a slot and when later editing orders of an already installed skill.
    /// </summary>
    private static PreparationRejectCode? ValidateOrdersForRole(
        SkillDefinition definition,
        IReadOnlyList<SkillOrderInstance> orders,
        RoleCoreDefinition role)
    {
        // A role without a resource system has no domain liquid to contradict; its configured
        // orders remain valid skill configuration but can never be delivered (no order modules exist).
        if (role.World is { } world)
        {
            foreach (var order in orders)
            {
                if (!order.Enabled)
                {
                    continue;
                }

                foreach (var requirement in order.Requirements)
                {
                    if (requirement.Liquid != world.Liquid)
                    {
                        return PreparationRejectCode.OrderLiquidMismatch;
                    }
                }
            }
        }

        return ValidateOrderTierFloor(definition, orders);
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
        if (_deployments[seatIndex][slotIndex] is null)
        {
            return Reject(PreparationRejectCode.InvalidSlot);
        }

        if (!_battlefield.IsHomeCell(BattlefieldCompiler.ToFieldSide(seat), cell))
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
        if (_deployments[seatIndex][slotIndex] is { } characterInstanceId)
        {
            _compositions[seatIndex].Remove(characterInstanceId);
        }

        _deployments[seatIndex][slotIndex] = null;
        _positions[seatIndex][slotIndex] = null;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult Lock(PlayerSide seat, long expectedRevision)
    {
        if (IsConsumed)
        {
            return Reject(PreparationRejectCode.AlreadyConsumed);
        }

        if (IsRevealed)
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
        if (_deployments[seatIndex].All(id => id is null))
        {
            return Reject(PreparationRejectCode.IncompleteRoster);
        }

        if (Enumerable.Range(0, _seatCapacity[seatIndex])
            .Any(index => _deployments[seatIndex][index] is not null && _positions[seatIndex][index] is null))
        {
            return Reject(PreparationRejectCode.PositionUnassigned);
        }

        _locked[seatIndex] = true;
        _revision++;
        _node = _protocol.Next(_node, seat == PlayerSide.Player0
            ? PreparationTrigger.LockPlayer0
            : PreparationTrigger.LockPlayer1);
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// Compiles a Revealed preparation exactly once into a real, not-yet-started AuthoritySession.
    /// Every installed skill instance's enabled/disabled order instances become order modules in
    /// the carrying character's resource domain.
    /// </summary>
    public PreparationCompileResult Compile()
    {
        if (IsConsumed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.AlreadyConsumed, null);
        }

        if (!IsRevealed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.NotReady, null);
        }

        AuthoritySession? session = null;
        try
        {
            var units = new List<AuthorityUnitSetup>(_seatCapacity[0] + _seatCapacity[1]);
            for (var seatIndex = 0; seatIndex < 2; seatIndex++)
            {
                var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
                for (var slotIndex = 0; slotIndex < _seatCapacity[seatIndex]; slotIndex++)
                {
                    if (_deployments[seatIndex][slotIndex] is not { } characterInstanceId)
                    {
                        continue;
                    }

                    var selection = _compositions[seatIndex][characterInstanceId];
                    var role = _roles[selection.RoleId];
                    var unitId = _seatUnitOffset[seatIndex] + slotIndex + 1;
                    var domainId = new CharacterDomainId(unitId);
                    var equippedArmors = new List<ArmorEquipment>();
                    foreach (var armorId in selection.ArmorIds ?? [])
                    {
                        var armor = _armors[armorId];
                        var instance = new ArmorInstance(
                            new ArmorInstanceId($"character:{selection.CharacterInstanceId}/armor:{armorId}"),
                            armor);
                        equippedArmors.Add(new ArmorEquipment(ArmorComposition.SlotIdAt(equippedArmors.Count + 1), instance));
                    }

                    var currentWeapon = selection.CurrentWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.CurrentWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:current:{selection.CurrentWeaponId}"),
                            _weapons[selection.CurrentWeaponId],
                            1);
                    var reserveWeapon = selection.ReserveWeaponId is null
                        ? null
                        : WeaponComposition.Slot(
                            new WeaponInstanceId(selection.ReserveWeaponInstanceId
                                ?? $"weapon:seat{seatIndex}:slot{slotIndex}:reserve:{selection.ReserveWeaponId}"),
                            _weapons[selection.ReserveWeaponId],
                            2);

                    units.Add(new AuthorityUnitSetup
                    {
                        UnitId = unitId,
                        Side = side,
                        Cell = _positions[seatIndex][slotIndex]
                            ?? throw new InvalidOperationException("A compiled character has no battlefield position."),
                        RoleInstanceId = new CharacterInstanceId($"character:{selection.CharacterInstanceId}"),
                        Weapons = WeaponComposition.Of(currentWeapon, reserveWeapon),
                        CharacterSkillInstanceIds = selection.CharacterSkillInstanceIds,
                        CurrentWeaponSkillInstanceIds = selection.CurrentWeaponSkillInstanceIds,
                        ReserveWeaponSkillInstanceIds = selection.ReserveWeaponSkillInstanceIds,
                        EquippedArmors = equippedArmors,
                        Role = role,
                        Domain = role.World is null
                            ? null
                            : CharacterDomainSetup.ForRole(
                                domainId,
                                role,
                                _content.Shapes,
                                resourceAcceptedLiquids: [role.World.Liquid]),
                    });
                }
            }

            var setup = new AuthoritySetup
            {
                Seed = Seed,
                Units = units,
                Battlefield = _battlefield,
                PhaseGraph = _phaseGraph,
                Tempo = _tempo,
                Visibility = _visibility,
                RuleSet = _ruleSet,
                OrderSchedulerBudget = _content.Ruleset.OrderSchedulerBudget,
                Skills = _skills,
                SkillInventory = new SkillLibrary(_skillLibraries
                    .SelectMany(seatLibraries => seatLibraries.Values)
                    .SelectMany(inventory => inventory.Instances)
                    .GroupBy(instance => instance.Id)
                    .Select(group => group.First())
                    .OrderBy(instance => instance.Id.Value, StringComparer.Ordinal)),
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

                var inventory = GetOrCreateSkillLibrary(seatIndex, selection.CharacterInstanceId);
                // A role without a resource system has no domain to host order modules: its
                // skills keep their configured orders, but no order-backed action ever appears.
                if (_roles[selection.RoleId].World is not null)
                {
                    foreach (var skillInstanceId in selection.AllSkillIds
                        .Distinct()
                        .OrderBy(id => id.Value, StringComparer.Ordinal))
                    {
                        if (!inventory.TryGet(skillInstanceId, out var skillInstance))
                        {
                            throw new InvalidOperationException($"Installed skill instance '{skillInstanceId}' is missing from its owning character's skill library.");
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
            }

            session.BindController(PlayerSide.Player0, new LocalHumanController("local-human-p0"));
            session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
            _node = _protocol.Next(_node, PreparationTrigger.Compile);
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
        if (IsConsumed)
        {
            reject = PreparationRejectCode.AlreadyConsumed;
            return false;
        }

        if (IsRevealed)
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

        if (slotIndex < 0 || slotIndex >= _seatCapacity[SeatIndex(seat)])
        {
            reject = PreparationRejectCode.InvalidSlot;
            return false;
        }

        return true;
    }

    private PreparationCommandResult Reject(PreparationRejectCode code)
        => new(false, code, _revision);

    private PlayerSide ActingSeat => DraftingSeat
        ?? throw new InvalidOperationException($"Preparation protocol '{_protocol.Id}' has no drafting seat at node '{_node}'.");

    private static int SeatIndex(PlayerSide seat) => seat == PlayerSide.Player0 ? 0 : 1;

    private WeaponDefinition? FindWeapon(string? weaponId, out PreparationRejectCode? reject)
    {
        reject = null;
        if (string.IsNullOrWhiteSpace(weaponId))
            return null;
        if (_weapons.TryGetValue(weaponId, out var weapon))
            return weapon;
        reject = PreparationRejectCode.UnknownWeapon;
        return null;
    }

    private Composition FindSelection(PlayerSide side, int unitId, out int seatIndex)
    {
        seatIndex = SeatIndex(side);
        var slotIndex = unitId - _seatUnitOffset[seatIndex] - 1;
        if (slotIndex < 0 || slotIndex >= _seatCapacity[seatIndex]
            || _deployments[seatIndex][slotIndex] is not { } characterInstanceId
            || !_compositions[seatIndex].TryGetValue(characterInstanceId, out var composition))
        {
            throw new InvalidOperationException($"Compiled unit {unitId} has no deployed character composition.");
        }

        return composition;
    }

    private SkillLibrary GetOrCreateSkillLibrary(int seatIndex, string characterInstanceId)
    {
        if (_skillLibraries[seatIndex].TryGetValue(characterInstanceId, out var existing))
            return existing;
        var library = CharacterSkillLibrary.BuildFresh(new CharacterInstanceId(characterInstanceId), _content.Skills);
        _skillLibraries[seatIndex][characterInstanceId] = library;
        return library;
    }

    private IReadOnlyList<PreparationSkillInstanceView> BuildSkillInstanceViews(SkillLibrary library)
    {
        return library.Instances
            .Select(instance =>
            {
                var definition = _skills[instance.DefinitionId];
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
        string characterInstanceId,
        RoleCoreDefinition role,
        WeaponDefinition? currentWeapon,
        WeaponDefinition? reserveWeapon,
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
        var inventory = GetOrCreateSkillLibrary(seatIndex, characterInstanceId);

        var chosenCharacter = selection.CharacterSkillInstanceIds ?? [];
        var chosenCurrent = selection.CurrentWeaponSkillInstanceIds ?? [];
        var chosenReserve = selection.ReserveWeaponSkillInstanceIds ?? [];

        if (chosenCharacter.Count > role.SkillSlotCapacity
            || chosenCurrent.Count > (currentWeapon?.SkillSlotCapacity ?? 0)
            || chosenReserve.Count > (reserveWeapon?.SkillSlotCapacity ?? 0))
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

                if (expectedKind == SkillKind.Character && !IsGrantedToRole(instance.DefinitionId, role))
                {
                    localReject = PreparationRejectCode.ExclusiveSkillMismatch;
                    resolved = [];
                    return false;
                }

                if (ValidateOrdersForRole(_skills[instance.DefinitionId], instance.Orders, role) is { } orderReject)
                {
                    localReject = orderReject;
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

        bool IsGrantedToRole(string skillId, RoleCoreDefinition owner)
        {
            if (!_exclusiveSkillRoles.TryGetValue(skillId, out var allowedRoleIds))
            {
                return true;
            }

            return allowedRoleIds.Contains(owner.Id);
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
        if (role.World is null)
        {
            // Without a resource system no producer/workbench can exist. Omitted or empty lists
            // are the canonical absence; a non-empty selection has no domain to live in.
            return (selection.Producers is null or { Count: 0 })
                && (selection.Workbenches is null or { Count: 0 });
        }

        var world = role.World;
        var defaults = role.Defaults;
        var defaultProducers = new List<ProducerModuleDefinition>();
        if (defaults is null)
        {
            defaultProducers.Add(world.Producer);
        }
        else
        {
            foreach (var producerId in defaults.ProducerIds)
            {
                var found = _content.ProducerLibrary.FirstOrDefault(p => p.DefinitionId == producerId)
                    ?? (world.Producer.DefinitionId == producerId ? world.Producer : null);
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
            ?? world.Workbench;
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
                || (definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.Liquid && definition.Liquid != world.Liquid)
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
                || !definition.MainShapes.Concat(definition.ExtraShapes).Contains(world.Shape))
            {
                return false;
            }

            var normalized = definition with
            {
                AcceptedLiquids = [world.Liquid],
                StoredLiquidType = world.Liquid,
            };
            resolvedWorkbenches.Add(item with { Definition = normalized });
        }

        producers = resolvedProducers;
        workbenches = resolvedWorkbenches;
        return true;
    }

    private static void RequireInstall(AuthorityChangeResult result, int unitId, string kind)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Could not install {kind} for unit {unitId}: {result.RejectCode}");
        }
    }

    private IReadOnlyList<PreparationRevealedSlotView> BuildRevealedSlots()
    {
        var slots = new List<PreparationRevealedSlotView>(_seatCapacity[0] + _seatCapacity[1]);
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            var side = seatIndex == 0 ? PlayerSide.Player0 : PlayerSide.Player1;
            for (var slotIndex = 0; slotIndex < _seatCapacity[seatIndex]; slotIndex++)
            {
                if (_deployments[seatIndex][slotIndex] is not { } characterInstanceId)
                {
                    continue;
                }

                var selection = _compositions[seatIndex][characterInstanceId];
                slots.Add(new PreparationRevealedSlotView(
                    _seatUnitOffset[seatIndex] + slotIndex + 1,
                    slotIndex,
                    side,
                    _positions[seatIndex][slotIndex]
                        ?? throw new InvalidOperationException("A revealed character has no battlefield position."),
                    selection.RoleId,
                    _roles[selection.RoleId].Name,
                    selection.CurrentWeaponId ?? string.Empty,
                    selection.CurrentWeaponId is null ? string.Empty : _weapons[selection.CurrentWeaponId].Name,
                    selection.CharacterInstanceId));
            }
        }

        return slots;
    }
}
