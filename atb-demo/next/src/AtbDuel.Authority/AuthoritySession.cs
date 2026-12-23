using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;
using ActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
using ContractActionReject = AtbDuel.Contracts.ActionReject;

namespace AtbDuel.Authority;

public enum AuthorityAssemblyTrigger
{
    ExternalCommand = 0,
    ActionEffect = 1,
    PhaseEvent = 2,
}

public sealed record AuthorityChangeResult(
    bool Accepted,
    string? RejectCode,
    int AssemblyVersion,
    long Revision);

/// <summary>
/// Authoritative match runtime (R4.1–R4.6). It coordinates the pure deterministic kernel with
/// one <see cref="AuthorityDomainStore"/> of character domains, a single intent path, optimistic
/// concurrency, lifecycle/quarantine and the single projection filter. Concrete ownership is
/// delegated to focused collaborators (controller registry, intent ledger, preview forks,
/// order port, view builder), none of which holds an independent copy of authoritative state.
/// Every state-changing game operation is an intent; rejected intents and duplicates never
/// mutate state, revision or event streams.
/// </summary>
public sealed partial class AuthoritySession : IDisposable
{
    private readonly AuthoritySetup _setup;
    private readonly KernelMatch _match;
    private readonly IReadOnlyDictionary<string, SkillInstance> _skillInstances;
    private readonly SkillLibrary _skillInventory;
    private readonly Dictionary<UnitId, RoleInstance> _roleInstances = [];
    private readonly AuthorityDomainStore _domains = new();
    private readonly Dictionary<UnitId, KernelSide> _sides;
    private readonly Dictionary<UnitId, (string? Id, string? Name)> _roleIdentities;
    private readonly AuthorityProjector _projector;
    private readonly AuthorityControllerRegistry _controllers = new();
    private readonly AuthorityIntentLedger _intents;
    private readonly AuthorityOrderPort _orderBridge;
    private readonly AuthorityPreviewForks _previewForks;
    private readonly AuthorityConfiguration _configuration;
    private readonly TickBridge _tickBridge;
    private readonly Dictionary<ViewerScope, PlayerView> _initialViews;
    private IReadOnlyDictionary<ViewerScope, PlayerView>? _quarantinedViews;
    private IReadOnlyDictionary<ViewerScope, ProjectedEvent[]>? _quarantinedEvents;
    private int _projectedEventCursor;
    private long _publicRevision;
    private AuthoritySessionStatus _status = AuthoritySessionStatus.Setup;
    private bool _disposed;

    private AuthoritySession(AuthoritySetup setup)
    {
        _setup = setup;
        _intents = new AuthorityIntentLedger();
        _sides = [];
        _roleIdentities = [];
        _skillInstances = BuildSkillInstances(setup);
        _skillInventory = setup.SkillInventory ?? new SkillLibrary(_skillInstances.Values);
        var weaponIds = new Dictionary<UnitId, IReadOnlyDictionary<int, string>>();
        var seeds = new List<UnitSeed>();
        var skillInstallations = new SkillInstallationRegistry();

        _previewForks = new AuthorityPreviewForks(_domains, setup.Skills, _skillInstances);
        _orderBridge = new AuthorityOrderPort(_previewForks, setup.OrderSchedulerBudget, setup.Skills, _skillInstances);
        _tickBridge = new TickBridge(this);

        foreach (var unit in setup.Units.OrderBy(u => u.UnitId))
        {
            if (unit.Domain.Id.Value != unit.UnitId)
            {
                throw new ArgumentException(
                    $"Character domain identity {unit.Domain.Id.Value} must equal unit identity {unit.UnitId}.",
                    nameof(setup));
            }

            // Role identity is owned by the domain's role template. Setup-supplied labels are a
            // legacy cross-check only: a mismatch fails closed, and absence is derived from the role.
            var role = unit.Domain.Role;
            if (unit.RoleId is not null && !string.Equals(unit.RoleId, role.Id, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Unit {unit.UnitId} role identity '{unit.RoleId}' does not match domain role '{role.Id}'.",
                    nameof(setup));
            }

            if (unit.RoleName is not null && !string.Equals(unit.RoleName, role.Name, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Unit {unit.UnitId} role name '{unit.RoleName}' does not match domain role name '{role.Name}'.",
                    nameof(setup));
            }

            var id = new UnitId(unit.UnitId);
            var kernelSide = (KernelSide)(int)unit.Side;
            _sides[id] = kernelSide;
            _roleIdentities[id] = (unit.RoleId, unit.RoleName);
            var resourceDomain = CharacterDomain.Create(unit.Domain, unit.BackendFactory, unit.LifecycleFactory?.Invoke());
            _domains.Add(id, resourceDomain);
            var currentWeaponInstance = CreateWeaponInstance(unit.CurrentWeapon, unit.UnitId, 1, skillInstallations, unit.CurrentWeaponInstanceId);
            var reserveWeaponInstance = CreateWeaponInstance(unit.ReserveWeapon, unit.UnitId, 2, skillInstallations, unit.ReserveWeaponInstanceId);
            RoleInstance? roleInstance = null;
            if (currentWeaponInstance is not null && reserveWeaponInstance is not null)
            {
                roleInstance = new RoleInstance(
                    new RoleInstanceId(unit.RoleInstanceId ?? $"unit:{unit.UnitId}"),
                    role,
                    resourceDomain,
                    currentWeaponInstance,
                    reserveWeaponInstance,
                    skillInstallations);
                InstallExistingSkillInstances(roleInstance, _skillInventory, _skillInstances, unit);
                _roleInstances.Add(id, roleInstance);
            }

            var map = new Dictionary<int, string>();
            var current = BuildWeaponProfile(unit, unit.CurrentWeapon, 1);
            var reserve = BuildWeaponProfile(unit, unit.ReserveWeapon, 2);
            if (roleInstance is not null && current is not null)
            {
                var weapon = roleInstance.WeaponAtOrdinal(1);
                current = current with
                {
                    SkillIds = weapon.Skills.ResolveInstalled(_skillInventory).Select(skill => skill.Id.Value).ToArray(),
                };
            }
            if (roleInstance is not null && reserve is not null)
            {
                var weapon = roleInstance.WeaponAtOrdinal(2);
                reserve = reserve with
                {
                    SkillIds = weapon.Skills.ResolveInstalled(_skillInventory).Select(skill => skill.Id.Value).ToArray(),
                };
            }
            if (current is not null)
            {
                map[1] = current.Id;
            }

            if (reserve is not null)
            {
                map[2] = reserve.Id;
            }

            weaponIds[id] = map;
            seeds.Add(UnitSeed.Battle(
                unit.UnitId,
                kernelSide,
                unit.Cell,
                unit.BaseTick,
                unit.MaxHp,
                unit.Hp,
                currentWeapon: current,
                reserveWeapon: reserve,
                characterSkillIds: roleInstance is not null
                    ? roleInstance.Skills.ResolveInstalled(_skillInventory).Select(instance => instance.Id.Value).OrderBy(skillId => skillId, StringComparer.Ordinal).ToArray()
                    : _skillInstances.Values
                        .Where(instance => instance.Owner.Kind == SkillOwnerKind.Character
                            && string.Equals(instance.Owner.OwnerId,
                                unit.UnitId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                StringComparison.Ordinal))
                        .Select(instance => instance.Id.Value)
                        .OrderBy(skillId => skillId, StringComparer.Ordinal)
                        .ToArray()));
        }

        _match = KernelMatch.Create(
            setup.Seed,
            seeds,
            skills: AuthoritySkillCatalog.BuildKernelSkills(_skillInstances, setup.Skills),
            orderActions: _orderBridge,
            tickEndObserver: _tickBridge,
            cellsPerSide: setup.CellsPerSide);
        _configuration = new AuthorityConfiguration(
            _domains,
            _match,
            _intents,
            InvalidateActionDraft,
            EnsureNotClosed,
            SyncLifecycle,
            OnPublicCommandAccepted,
            ProjectNewEvents,
            () => _status,
            () => _publicRevision);
        _projector = new AuthorityProjector(_sides, weaponIds);
        _projector.RecordState(_match.State);
        _initialViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };
    }

    private static IReadOnlyDictionary<string, SkillInstance> BuildSkillInstances(AuthoritySetup setup)
    {
        var instances = new Dictionary<string, SkillInstance>(StringComparer.Ordinal);
        if (setup.SkillInventory is { } publicInventory)
        {
            foreach (var raw in publicInventory.Instances)
            {
                var instance = raw.Validate();
                ValidateSkillInstanceDefinition(instance, setup.Skills);
                if (!instances.TryAdd(instance.Id.Value, instance))
                    throw new ArgumentException($"Duplicate public skill instance id '{instance.Id}'.", nameof(setup));
            }
            return instances;
        }
        foreach (var unit in setup.Units.OrderBy(item => item.UnitId))
        {
            var characterOwnerId = unit.UnitId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var characterSkills = unit.CharacterSkills.ToList();
            var role = unit.Domain.Role;
            var roleSkillIdList = (role.DefaultSkillIds ?? []).ToArray();
            var roleSkillIds = roleSkillIdList.ToHashSet(StringComparer.Ordinal);
            if (roleSkillIds.Count != roleSkillIdList.Length)
                throw new ArgumentException($"Role '{role.Id}' declares a character skill more than once.", nameof(setup));
            var rolePlanIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var grant in role.DefaultSkillOrderPlans ?? [])
            {
                if (grant is null || !roleSkillIds.Contains(grant.SkillDefinitionId)
                    || string.IsNullOrWhiteSpace(grant.Id) || !rolePlanIds.Add(grant.Id))
                    throw new ArgumentException($"Role '{role.Id}' has an invalid or duplicate order-plan grant.", nameof(setup));
            }

            // Role templates grant character-owned skill instances. Preparation may already
            // materialize them; match by definition and merge the authored plans rather than
            // creating a second copy of the same default skill.
            foreach (var definitionId in role.DefaultSkillIds ?? [])
            {
                var rolePlans = (role.DefaultSkillOrderPlans ?? [])
                    .Where(grant => string.Equals(grant.SkillDefinitionId, definitionId, StringComparison.Ordinal))
                    .Select(grant => new SkillOrderPlanDefinition(grant.Id, grant.OrderDefinitionId, grant.Difficulty))
                    .ToArray();
                var existingIndex = characterSkills.FindIndex(skill =>
                    string.Equals(skill.DefinitionId, definitionId, StringComparison.Ordinal));
                if (existingIndex >= 0)
                {
                    var existing = characterSkills[existingIndex];
                    if (existing.Owner.Kind != SkillOwnerKind.Character
                        || !string.Equals(existing.Owner.OwnerId, characterOwnerId, StringComparison.Ordinal))
                        throw new ArgumentException($"Role skill '{definitionId}' is assigned to the wrong owner on character '{characterOwnerId}'.", nameof(setup));
                    characterSkills[existingIndex] = existing with
                    {
                        OrderPlans = MergeSkillOrderPlans(existing.OrderPlans, rolePlans, existing.Id.Value),
                    };
                }
                else
                {
                    characterSkills.Add(new SkillInstance(
                        new SkillInstanceId($"unit:{unit.UnitId}/character/skill:{definitionId}"),
                        definitionId,
                        SkillOwnerRef.Character(characterOwnerId),
                        rolePlans,
                        SkillKind.Character));
                }
            }

            foreach (var raw in characterSkills)
            {
                var validated = raw.Validate();
                ValidateSkillInstanceDefinition(validated, setup.Skills);
                if (validated.Owner.Kind != SkillOwnerKind.Character
                    || !string.Equals(validated.Owner.OwnerId, characterOwnerId, StringComparison.Ordinal))
                    throw new ArgumentException($"Character skill '{validated.Id}' must belong to character '{characterOwnerId}'.", nameof(setup));
                if (!instances.TryAdd(validated.Id.Value, validated))
                    throw new ArgumentException($"Duplicate skill instance id '{validated.Id}'.", nameof(setup));
            }

            AddWeaponSkills(1, unit.CurrentWeapon);
            AddWeaponSkills(2, unit.ReserveWeapon);

            void AddWeaponSkills(int ordinal, DuelWeaponDefinition? weapon)
            {
                if (weapon is null) return;
                var ownerRef = SkillOwnerRef.Weapon($"unit:{unit.UnitId}/weapon:{ordinal}");
                var weaponSkillIdList = (weapon.DefaultSkillIds ?? [])
                    .Concat(weapon.AdditionalSkillIds ?? [])
                    .ToArray();
                var weaponSkillIds = weaponSkillIdList.ToHashSet(StringComparer.Ordinal);
                if (weaponSkillIds.Count != weaponSkillIdList.Length)
                    throw new ArgumentException($"Weapon '{weapon.Id}' grants the same skill more than once.", nameof(setup));
                var weaponPlanIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var grant in weapon.DefaultSkillOrderPlans ?? [])
                {
                    if (grant is null || !weaponSkillIds.Contains(grant.SkillDefinitionId)
                        || string.IsNullOrWhiteSpace(grant.Id) || !weaponPlanIds.Add(grant.Id))
                        throw new ArgumentException($"Weapon '{weapon.Id}' has an invalid or duplicate order-plan grant.", nameof(setup));
                }

                foreach (var definitionId in weaponSkillIds.OrderBy(id => id, StringComparer.Ordinal))
                {
                    if (!setup.Skills.ContainsKey(definitionId))
                        throw new ArgumentException($"Weapon '{weapon.Id}' references unknown skill '{definitionId}'.", nameof(setup));

                    var id = new SkillInstanceId($"unit:{unit.UnitId}/weapon:{ordinal}/skill:{definitionId}");
                    var plans = (weapon.DefaultSkillOrderPlans ?? [])
                        .Where(grant => string.Equals(grant.SkillDefinitionId, definitionId, StringComparison.Ordinal))
                        .Select(grant => new SkillOrderPlanDefinition(grant.Id, grant.OrderDefinitionId, grant.Difficulty))
                        .ToArray();
                    if (plans.Length == 0 && unit.Domain.Role.World.Order.SkillId == definitionId)
                    {
                        var order = unit.Domain.Role.World.Order;
                        plans =
                        [
                            new SkillOrderPlanDefinition(
                                $"default:{order.DefinitionId}:{order.Difficulty}",
                                order.DefinitionId,
                                order.Difficulty),
                        ];
                    }

                    var instance = new SkillInstance(id, definitionId, ownerRef, plans).Validate();
                    ValidateSkillInstanceDefinition(instance, setup.Skills);
                    if (!instances.TryAdd(id.Value, instance))
                        throw new ArgumentException($"Duplicate skill instance id '{id}'.", nameof(setup));
                }
            }
        }

        return instances;
    }

    private static IReadOnlyList<SkillOrderPlanDefinition> MergeSkillOrderPlans(
        IEnumerable<SkillOrderPlanDefinition> first,
        IEnumerable<SkillOrderPlanDefinition> second,
        string skillInstanceId)
    {
        var byId = new Dictionary<string, SkillOrderPlanDefinition>(StringComparer.Ordinal);
        foreach (var plan in first.Concat(second))
        {
            if (byId.TryGetValue(plan.Id, out var existing))
            {
                if (existing != plan)
                    throw new ArgumentException($"Skill instance '{skillInstanceId}' has conflicting definitions for order plan '{plan.Id}'.");
                continue;
            }
            byId.Add(plan.Id, plan);
        }
        return byId.Values.OrderBy(plan => plan.Id, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateSkillInstanceDefinition(
        SkillInstance instance,
        IReadOnlyDictionary<string, SkillDefinition> definitions)
    {
        if (!definitions.TryGetValue(instance.DefinitionId, out var definition))
            throw new ArgumentException($"Skill instance '{instance.Id}' references unknown definition '{instance.DefinitionId}'.");
        if (instance.Kind != definition.Kind)
            throw new ArgumentException($"Skill instance '{instance.Id}' category '{instance.Kind}' does not match definition '{definition.Id}' category '{definition.Kind}'.");
        if ((instance.Owner.Kind == SkillOwnerKind.Character && definition.Kind != SkillKind.Character)
            || (instance.Owner.Kind == SkillOwnerKind.Weapon && definition.Kind != SkillKind.Weapon))
            throw new ArgumentException($"Skill instance '{instance.Id}' owner kind '{instance.Owner.Kind}' is incompatible with skill category '{definition.Kind}'.");

        var tierErrors = SkillPowerTierResolver.Validate(definition);
        if (tierErrors.Count > 0)
            throw new ArgumentException($"Skill definition '{definition.Id}' has invalid power tiers: {string.Join("; ", tierErrors)}.");

        if (definition.PowerTiers is { Count: > 0 })
        {
            foreach (var plan in instance.OrderPlans)
            {
                if (!definition.PowerTiers.Any(tier => tier.Difficulty == plan.Difficulty))
                    throw new ArgumentException(
                        $"Skill instance '{instance.Id}' plan '{plan.Id}' has no matching power tier for difficulty {plan.Difficulty}.");
            }
        }

        else if (instance.OrderPlans.Any(plan => plan.Difficulty != definition.Value))
        {
            throw new ArgumentException(
                $"Skill instance '{instance.Id}' has a non-legacy order difficulty without explicit skill power tiers.");
        }

    }

    private static WeaponInstance? CreateWeaponInstance(
        DuelWeaponDefinition? weapon,
        int unitId,
        int ordinal,
        SkillInstallationRegistry registry,
        string? instanceId)
    {
        if (weapon is null)
            return null;

        var definition = new WeaponDefinition(
            weapon.Id,
            weapon.Id,
            weapon.CategoryId,
            weapon.HitCount,
            weapon.DamagePerHit,
            weapon.Range,
            weapon.AttackMode switch
            {
                DuelAttackMode.Single => WeaponTargetMode.Single,
                DuelAttackMode.Group => WeaponTargetMode.Group,
                DuelAttackMode.Random => WeaponTargetMode.Random,
                _ => throw new ArgumentOutOfRangeException(nameof(weapon), "Unknown weapon attack mode."),
            },
            weapon.TickModifier,
            "runtime",
            SkillSlotCapacity: weapon.SkillSlotCapacity);
        return new WeaponInstance(
            new AtbDuel.Characters.WeaponInstanceId(instanceId ?? $"unit:{unitId}/weapon:{ordinal}"),
            definition,
            registry);
    }

    private static void InstallExistingSkillInstances(
        RoleInstance role,
        SkillLibrary inventory,
        IReadOnlyDictionary<string, SkillInstance> instances,
        AuthorityUnitSetup unit)
    {
        var unitId = unit.UnitId;
        var characterOwnerId = unit.RoleInstanceId ?? unitId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var publicLibraryOwnerId = $"seat:{(int)unit.Side}";
        var publicLibrarySeatAlias = unit.Side == PlayerSide.Player0 ? "seat:p0" : "seat:p1";
        var characterSkills = ResolveAssigned(
            unit.CharacterSkillInstanceIds,
            SkillKind.Character,
            instance => instance.Owner.Kind == SkillOwnerKind.Character
                && string.Equals(instance.Owner.OwnerId, characterOwnerId, StringComparison.Ordinal));
        Install(characterSkills, role.Skills, "character");

        for (var ordinal = 1; ordinal <= 2; ordinal++)
        {
            var weaponOwnerId = (ordinal == 1 ? unit.CurrentWeaponInstanceId : unit.ReserveWeaponInstanceId)
                ?? $"unit:{unitId}/weapon:{ordinal}";
            var explicitIds = ordinal == 1 ? unit.CurrentWeaponSkillInstanceIds : unit.ReserveWeaponSkillInstanceIds;
            var weaponSkills = ResolveAssigned(
                explicitIds,
                SkillKind.Weapon,
                instance => instance.Owner.Kind == SkillOwnerKind.Weapon
                    && string.Equals(instance.Owner.OwnerId, weaponOwnerId, StringComparison.Ordinal));
            Install(weaponSkills, role.WeaponAtOrdinal(ordinal).Skills, $"weapon:{ordinal}");
        }

        IReadOnlyList<SkillInstance> ResolveAssigned(
            IReadOnlyList<SkillInstanceId>? explicitIds,
            SkillKind expectedKind,
            Func<SkillInstance, bool> legacyOwnerFilter)
        {
            if (explicitIds is null)
                return instances.Values.Where(legacyOwnerFilter)
                    .OrderBy(instance => instance.Id.Value, StringComparer.Ordinal)
                    .ToArray();

            var resolved = new List<SkillInstance>(explicitIds.Count);
            foreach (var id in explicitIds)
            {
                if (!instances.TryGetValue(id.Value, out var instance))
                    throw new ArgumentException($"Unit {unitId} references missing skill instance '{id}'.", nameof(unit));

                if (instance.Kind != expectedKind)
                    throw new ArgumentException(
                        $"Unit {unitId} {expectedKind} slot cannot install skill '{id}' of category '{instance.Kind}'.",
                        nameof(unit));

                var belongsToPublicInventory = instance.Owner.Kind == SkillOwnerKind.PublicLibrary
                    && (!instance.Owner.OwnerId.StartsWith("seat:", StringComparison.Ordinal)
                        || string.Equals(instance.Owner.OwnerId, publicLibraryOwnerId, StringComparison.Ordinal)
                        || string.Equals(instance.Owner.OwnerId, publicLibrarySeatAlias, StringComparison.Ordinal));
                if (!belongsToPublicInventory && !legacyOwnerFilter(instance))
                    throw new ArgumentException(
                        $"Unit {unitId} cannot install skill '{id}' from another inventory or owner.",
                        nameof(unit));

                resolved.Add(instance);
            }
            return resolved;
        }

        void Install(IReadOnlyList<SkillInstance> skills, SkillSlotCollection slots, string ownerLabel)
        {
            if (skills.Count > slots.Capacity)
                throw new ArgumentException(
                    $"Unit {unitId} {ownerLabel} has {skills.Count} skills but only {slots.Capacity} skill slots.",
                    nameof(unit));

            for (var index = 0; index < skills.Count; index++)
            {
                var result = slots.Install(index, skills[index].Id, inventory);
                if (!result.Accepted)
                    throw new ArgumentException(
                        $"Unit {unitId} {ownerLabel} could not install skill '{skills[index].Id}': {result.Reject}.",
                        nameof(unit));
            }
        }
    }

    private static WeaponProfile? BuildWeaponProfile(AuthorityUnitSetup unit, DuelWeaponDefinition? weapon, int ordinal)
    {
        var profile = AuthoritySkillCatalog.ToWeaponProfile(weapon);
        if (profile is null) return null;
        var weaponInstanceId = (ordinal == 1 ? unit.CurrentWeaponInstanceId : unit.ReserveWeaponInstanceId)
            ?? $"unit:{unit.UnitId}/weapon:{ordinal}";
        var skillInstanceIds = (weapon!.DefaultSkillIds ?? [])
            .Concat(weapon.AdditionalSkillIds ?? [])
            .Distinct(StringComparer.Ordinal)
            .Select(definitionId => $"{weaponInstanceId}/skill:{definitionId}")
            .ToArray();
        return profile with { SkillIds = skillInstanceIds };
    }

    public static AuthoritySession Create(AuthoritySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Units is null || setup.Units.Count == 0)
        {
            throw new ArgumentException("At least one unit is required.", nameof(setup));
        }

        if (setup.OrderSchedulerBudget < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(setup), "Order scheduler budget must be at least 1.");
        }

        var seen = new HashSet<int>();
        foreach (var unit in setup.Units)
        {
            ArgumentNullException.ThrowIfNull(unit);
            if (unit.UnitId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(setup), "Unit id must be positive.");
            }

            if (!seen.Add(unit.UnitId))
            {
                throw new ArgumentException("Duplicate unit id: " + unit.UnitId, nameof(setup));
            }

            ArgumentNullException.ThrowIfNull(unit.Domain);
            ArgumentNullException.ThrowIfNull(unit.BackendFactory);
        }

        return new AuthoritySession(setup);
    }

    /// <summary>Public revision: advances only on publicly observable authoritative transitions.</summary>
    public long Revision => _publicRevision;

    public AuthoritySessionStatus Status => _status;

    public IReadOnlyList<ControllerPeekRecord> PeekAudit => _controllers.PeekAudit;

    public AuthoritySession BindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        EnsureNotClosed();
        _controllers.Bind(seat, controller, allowPeek);
        return this;
    }

    public ControllerBinding? GetControllerBinding(PlayerSide seat) => _controllers.GetBinding(seat);

    /// <summary>
    /// Replaces the controller bound to one seat before play starts. A compiled preparation
    /// session defaults both seats to external human control; an embedding host may install a
    /// deterministic opponent controller before submitting BeginBattle without changing drafts
    /// or the prepared roster. Rebinding is rejected once the session leaves Setup.
    /// </summary>
    public AuthoritySession RebindController(PlayerSide seat, IPlayerController controller, bool allowPeek = false)
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Setup)
        {
            throw new InvalidOperationException("Controllers can only be rebound while the session is in Setup.");
        }

        _controllers.Rebind(seat, controller, allowPeek);
        return this;
    }

    /// <summary>Invokes the bound controller with its legal projection (and audited peek if explicitly allowed).</summary>
    public ControllerInvocation InvokeController(PlayerSide seat)
    {
        EnsureNotClosed();
        var availableActions = GetActionCandidates(seat);
        var (binding, context) = _controllers.BeginInvocation(seat, BuildView, _publicRevision);
        var intent = binding.Controller.Decide(context with { AvailableActions = availableActions });
        IntentAck? ack = null;
        if (intent is not null)
        {
            ack = SubmitIntent(seat, intent);
        }

        return new ControllerInvocation(seat, intent, ack);
    }

    public void Pause()
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Active)
        {
            throw new InvalidOperationException("Only an active session can be paused.");
        }

        _status = AuthoritySessionStatus.Paused;
        InvalidateActionDraft();
    }

    public void Resume()
    {
        EnsureNotClosed();
        if (_status != AuthoritySessionStatus.Paused)
        {
            throw new InvalidOperationException("Only a paused session can be resumed.");
        }

        _status = AuthoritySessionStatus.Active;
    }

    public void Close()
    {
        // Faulted is a non-recoverable quarantine terminal (ADR-0028). Closing the host must
        // not relabel it as an ordinary close, even through Dispose().
        if (_status is not (AuthoritySessionStatus.Closed or AuthoritySessionStatus.Faulted))
        {
            _status = AuthoritySessionStatus.Closed;
        }

        InvalidateActionDraft();
    }

    /// <summary>Single intent entry shared by local drivers, controllers, transport and tests.</summary>
    public IntentAck SubmitIntent(PlayerSide seat, IntentEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        EnsureNotClosedForIntent();
        if (string.IsNullOrWhiteSpace(envelope.IntentId))
        {
            return RejectAck(string.Empty, AuthorityRejectCode.MalformedIntent);
        }

        var fingerprint = AuthorityIntentLedger.Fingerprint(envelope);
        switch (_intents.TryResolve(seat, envelope, fingerprint, out var prior))
        {
            case IntentReplayLookup.DuplicateConflict:
                return RejectAck(envelope.IntentId, AuthorityRejectCode.DuplicateConflict);
            case IntentReplayLookup.Replayed:
                return prior! with { Replayed = true };
        }

        var ack = ProcessIntent(seat, envelope);
        if (ack.Accepted)
            SyncRoleWeaponOrdinals();
        Action<AuthoritySession>? replay = null;
        if (ack.Accepted)
        {
            var recordedEnvelope = AuthorityIntentLedger.CloneEnvelope(envelope);
            replay = session =>
            {
                var replayAck = session.SubmitIntent(seat, recordedEnvelope);
                if (!replayAck.Accepted)
                {
                    throw new InvalidOperationException(
                        $"Accepted intent {recordedEnvelope.IntentId} was rejected during draft replay ({replayAck.Reject}).");
                }
            };
        }

        _intents.Record(seat, envelope, ack, replay);
        return ack;
    }

    public PlayerView GetView(ViewerScope viewer)
    {
        EnsureValidViewer(viewer);
        SyncRoleWeaponOrdinals();
        return BuildView(viewer);
    }

    private void SyncRoleWeaponOrdinals()
    {
        var state = _match.State;
        foreach (var (unitId, roleInstance) in _roleInstances)
        {
            var unit = state.Battle.Find(unitId);
            if (unit?.Current?.InstanceId.Ordinal is int ordinal)
                roleInstance.SetCurrentWeaponOrdinal(ordinal);
        }
    }

    public IReadOnlyList<ProjectedEvent> GetEventsAfter(ViewerScope viewer, long afterSequence)
    {
        EnsureValidViewer(viewer);
        if (afterSequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(afterSequence));
        }

        if (_quarantinedEvents is not null)
        {
            return _quarantinedEvents[viewer].Where(e => e.Sequence > afterSequence).ToArray();
        }

        return _projector.EventsAfter(viewer, afterSequence);
    }

    /// <summary>Exports the viewer's projected history through the same projection filter as live views.</summary>
    public ProjectedReplay ExportProjectedReplay(ViewerScope viewer)
    {
        EnsureValidViewer(viewer);
        return new ProjectedReplay
        {
            ApiVersion = AtbDuelApi.Version,
            Viewer = viewer,
            InitialView = _initialViews[viewer],
            Events = GetEventsAfter(viewer, 0),
            FinalView = BuildView(viewer),
        };
    }

    /// <summary>Deterministic digest of the authoritative internal replay log (diagnostics/host only).</summary>
    public string ExportReplayDigest() => _match.ExportReplay().FinalDigest;

    // ---- Host-level composition/configuration operations --------------------------------

    public ProducerModuleInstance CreateProducer(int unitId, ProducerModuleDefinition definition)
        => _configuration.CreateProducer(unitId, definition);

    public WorkbenchModuleInstance CreateWorkbench(int unitId, WorkbenchModuleDefinition definition)
        => _configuration.CreateWorkbench(unitId, definition);

    public OrderModuleInstance CreateOrder(int unitId, OrderModuleDefinition definition)
        => _configuration.CreateOrder(unitId, definition);

    public AuthorityChangeResult InstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.InstallModule(unitId, moduleId, trigger);

    public AuthorityChangeResult UninstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.UninstallModule(unitId, moduleId, trigger);

    public AuthorityChangeResult EnableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.EnableModule(unitId, moduleId, trigger);

    public AuthorityChangeResult DisableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => _configuration.DisableModule(unitId, moduleId, trigger);

    public bool AdminKill(int unitId) => _configuration.AdminKill(unitId);

    // ---- Intent processing --------------------------------------------------------------

    private IntentAck ProcessIntent(PlayerSide seat, IntentEnvelope envelope)
    {
        if (!string.Equals(envelope.ApiVersion, AtbDuelApi.Version, StringComparison.Ordinal))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.VersionMismatch);
        }

        if (envelope.PlayerSlot is PlayerSide claimed && claimed != seat)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NotAuthorized);
        }

        if (!_controllers.IsBound(seat))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SeatNotBound);
        }

        if (_status == AuthoritySessionStatus.Closed)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionClosed);
        }

        if (_status == AuthoritySessionStatus.Faulted)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionFaulted);
        }

        if (_status == AuthoritySessionStatus.Paused)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.SessionPaused);
        }

        if (!Enum.IsDefined(envelope.Kind))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.UnknownIntent);
        }

        if (envelope.ExpectedRevision != _publicRevision)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.StaleRevision);
        }

        return envelope.Kind switch
        {
            IntentKind.BeginBattle => ProcessBeginBattle(envelope),
            IntentKind.AdvanceTick => ProcessAdvanceTick(envelope),
            IntentKind.SubmitPlan => ProcessSubmitPlan(seat, envelope),
            IntentKind.RescheduleTarget => ProcessReschedule(envelope),
            _ => RejectAck(envelope.IntentId, AuthorityRejectCode.UnknownIntent),
        };
    }

    private IntentAck ProcessBeginBattle(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_match.State.Battle.Phase != KernelPhase.Setup)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.AlreadyStarted);
        }

        // Configuration is frozen at BeginBattle. Push only orders that are installed and enabled
        // at that moment into the kernel's source registry; no combat-time registration is opened.
        // Validate the whole batch first: RegisterOrderAbility appends an irreversible kernel
        // command, so discovering a bad entry mid-loop would leave orphan registrations on a
        // rejected intent and make every later retry fail on the same stale entry.
        var registrations = new List<(UnitId Unit, int Order)>();
        var seen = new HashSet<(UnitId, int)>();
        foreach (var pair in _domains.ConfirmedDomainsInOrder)
        {
            foreach (var order in pair.Value.Modules
                         .OfType<OrderModuleInstance>()
                         .Where(module => module.Installed && module.Enabled)
                         .OrderBy(module => module.Id.Value))
            {
                if (order.Id.Value <= 0 || !seen.Add((pair.Key, order.Id.Value)))
                {
                    return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
                }

                registrations.Add((pair.Key, order.Id.Value));
            }
        }

        foreach (var registration in registrations.OrderBy(item => item.Unit).ThenBy(item => item.Order))
        {
            if (!_match.RegisterOrderAbility(registration.Unit, registration.Order))
            {
                return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
            }
        }

        if (!_match.BeginBattle())
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        // D1: the accepted kernel begin is the boundary. This lock is distinct from domain
        // lifecycle freeze: world ticks, production and orders continue; configuration does not.
        foreach (var domain in _domains.ConfirmedDomainsInOrder)
        {
            domain.Value.LockConfiguration();
        }

        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
    }

    private IntentAck ProcessAdvanceTick(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (_match.State.Battle.PendingUnitId is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.ActionWindowOpen);
        }

        var beforeViews = CaptureViews();
        var beforeEvents = CaptureEvents();
        var beforeRevision = _publicRevision;
        _domains.BeginTransaction();
        var kernelAccepted = false;
        try
        {
            _orderBridge.BeginPreviewSimulation();
            if (!_match.AdvanceTick())
            {
                _domains.AbortTransaction();
                return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
            }

            kernelAccepted = true;
            _domains.CommitTransaction();
            SyncLifecycle();
            OnPublicCommandAccepted();
            return AcceptAck(envelope.IntentId);
        }
        catch
        {
            _domains.AbortTransaction();
            if (kernelAccepted)
            {
                return Quarantine(envelope.IntentId, beforeViews, beforeEvents, beforeRevision);
            }

            throw;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }
    }

    private IntentAck ProcessSubmitPlan(PlayerSide seat, IntentEnvelope envelope)
    {
        if (envelope.Plan is null || envelope.UnitId is not null || envelope.NewTarget is not null)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (_match.State.Battle.PendingUnitId is not UnitId pending)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NoPendingActor);
        }

        if (_sides[pending] != (KernelSide)(int)seat)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.NotYourTurn);
        }

        if (envelope.Plan.Steps is null
            || envelope.Plan.Steps.Any(s => s is null || string.IsNullOrWhiteSpace(s.ActionId)))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        var steps = envelope.Plan.Steps
            .Select(s => new PlanStep(
                s.ActionId,
                s.TargetUnitId is int target ? new UnitId(target) : null,
                s.OptionId,
                s.OptionVersion,
                s.SkillInstanceId,
                s.SkillOrderPlanId,
                s.TargetPositionId))
            .ToArray();
        var beforeViews = CaptureViews();
        var beforeEvents = CaptureEvents();
        var beforeRevision = _publicRevision;
        _domains.BeginTransaction();
        var kernelAccepted = false;
        PlanSubmission submission;
        try
        {
            _orderBridge.BeginPreviewSimulation();
            submission = _match.SubmitPlan(new KernelPlan(steps));
            if (!submission.Accepted)
            {
                _domains.AbortTransaction();
            }
            else
            {
                kernelAccepted = true;
                _domains.CommitTransaction();
                SyncLifecycle();
                OnPublicCommandAccepted();
                return AcceptAck(envelope.IntentId);
            }
        }
        catch
        {
            _domains.AbortTransaction();
            if (kernelAccepted)
            {
                return Quarantine(envelope.IntentId, beforeViews, beforeEvents, beforeRevision);
            }

            throw;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }

        var reject = submission.Reject;
        ContractActionReject? actionReject = reject is null
            ? null
            : new ContractActionReject
            {
                Code = (ActionRejectCode)(int)reject.Code,
                StepIndex = reject.StepIndex,
                TargetUnitId = reject.Target?.Value,
            };
        return new IntentAck
        {
            IntentId = envelope.IntentId,
            Accepted = false,
            Reject = AuthorityRejectCode.KernelRejected,
            ActionReject = actionReject,
            Revision = _publicRevision,
            Replayed = false,
        };
    }

    private IntentAck ProcessReschedule(IntentEnvelope envelope)
    {
        if (envelope.Plan is not null
            || envelope.UnitId is not int unitId
            || envelope.NewTarget is not int newTarget)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.MalformedIntent);
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.WrongPhase);
        }

        if (!_match.TryRescheduleTarget(new UnitId(unitId), newTarget))
        {
            return RejectAck(envelope.IntentId, AuthorityRejectCode.KernelRejected);
        }

        OnPublicCommandAccepted();
        return AcceptAck(envelope.IntentId);
    }

    private void OnPublicCommandAccepted()
    {
        InvalidateActionDraft();
        _publicRevision++;
        ProjectNewEvents();
        if (_domains.IsWorldFaulted)
        {
            // CommitFaulted is a non-recoverable quarantine terminal (ADR-0026). It must win
            // over the ordinary Active/Completed projection derived from the kernel phase.
            _status = AuthoritySessionStatus.Faulted;
            InvalidateActionDraft();
            return;
        }
        UpdateStatusFromKernel();
    }

    private IReadOnlyDictionary<ViewerScope, PlayerView> CaptureViews()
        => new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = BuildView(ViewerScope.Player0),
            [ViewerScope.Player1] = BuildView(ViewerScope.Player1),
            [ViewerScope.Spectator] = BuildView(ViewerScope.Spectator),
        };

    private IReadOnlyDictionary<ViewerScope, ProjectedEvent[]> CaptureEvents()
        => new Dictionary<ViewerScope, ProjectedEvent[]>
        {
            [ViewerScope.Player0] = _projector.EventsAfter(ViewerScope.Player0, 0).ToArray(),
            [ViewerScope.Player1] = _projector.EventsAfter(ViewerScope.Player1, 0).ToArray(),
            [ViewerScope.Spectator] = _projector.EventsAfter(ViewerScope.Spectator, 0).ToArray(),
        };

    /// <summary>
    /// A failure after the kernel accepted a cross-domain command is an unprovable partial
    /// commit. Quarantine the live session and keep serving the last complete public projection
    /// (with only the terminal Faulted status changed); never expose half-adopted domains.
    /// </summary>
    private IntentAck Quarantine(
        string intentId,
        IReadOnlyDictionary<ViewerScope, PlayerView> beforeViews,
        IReadOnlyDictionary<ViewerScope, ProjectedEvent[]> beforeEvents,
        long beforeRevision)
    {
        _quarantinedViews = new Dictionary<ViewerScope, PlayerView>
        {
            [ViewerScope.Player0] = beforeViews[ViewerScope.Player0] with { Status = AuthoritySessionStatus.Faulted },
            [ViewerScope.Player1] = beforeViews[ViewerScope.Player1] with { Status = AuthoritySessionStatus.Faulted },
            [ViewerScope.Spectator] = beforeViews[ViewerScope.Spectator] with { Status = AuthoritySessionStatus.Faulted },
        };
        _quarantinedEvents = beforeEvents;
        _publicRevision = beforeRevision;
        _status = AuthoritySessionStatus.Faulted;
        InvalidateActionDraft();
        return RejectAck(intentId, AuthorityRejectCode.SessionFaulted);
    }

    private static void RequireAssemblyReplay(AuthorityChangeResult result)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException(
                $"Accepted assembly change was rejected during draft replay ({result.RejectCode}).");
        }
    }

    private void ProjectNewEvents()
    {
        var entries = _match.Events.Skip(_projectedEventCursor).ToArray();
        _projectedEventCursor = _match.Events.Count;
        _projector.RecordState(_match.State);
        _projector.Project(entries, _publicRevision);
    }

    private void UpdateStatusFromKernel()
    {
        if (_match.State.Battle.Phase == KernelPhase.GameOver)
        {
            if (_status is AuthoritySessionStatus.Active or AuthoritySessionStatus.Paused)
            {
                _status = AuthoritySessionStatus.Completed;
            }

            return;
        }

        if (_status == AuthoritySessionStatus.Setup && _match.State.Battle.Phase == KernelPhase.Battle)
        {
            _status = AuthoritySessionStatus.Active;
        }
    }

    private IntentAck AcceptAck(string intentId)
        => new()
        {
            IntentId = intentId,
            Accepted = true,
            Reject = null,
            ActionReject = null,
            Revision = _publicRevision,
            Replayed = false,
        };

    private IntentAck RejectAck(string intentId, AuthorityRejectCode code)
        => new()
        {
            IntentId = intentId,
            Accepted = false,
            Reject = code,
            ActionReject = null,
            Revision = _publicRevision,
            Replayed = false,
        };

    // ---- Projection ----------------------------------------------------------------------

    private PlayerView BuildView(ViewerScope viewer)
        => AuthorityViewBuilder.BuildView(new AuthorityViewState(
            _setup,
            _match,
            _sides,
            _roleIdentities,
            _projector,
            _domains.ActiveDomains,
            _roleInstances,
            _skillInstances,
            _publicRevision,
            _status,
            _quarantinedViews), viewer);

    private ProjectedOrderSkill? ResolveProjectedOrderSkill(CharacterDomain domain, ModuleInstanceId moduleId)
        => AuthoritySkillCatalog.FindProjectedOrderSkill(_setup.Skills, domain, moduleId);

    private void SyncLifecycle()
        => _domains.SyncLifecycle(
            _match.State,
            _match.Events.Skip(_projectedEventCursor).ToArray(),
            _match.IsDead);

    private void OnKernelTickEnded(MatchState state, int worldTick, int? causeEventId)
        => _domains.OnKernelTickEnded(state, causeEventId, _match.IsDead);

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private static void EnsureValidViewer(ViewerScope viewer)
    {
        if (!Enum.IsDefined(viewer))
        {
            throw new ArgumentOutOfRangeException(nameof(viewer));
        }
    }

    private void EnsureNotClosed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_status is AuthoritySessionStatus.Closed or AuthoritySessionStatus.Faulted)
        {
            throw new InvalidOperationException(
                _status == AuthoritySessionStatus.Faulted
                    ? "Authority session is faulted and quarantined; start a new duel."
                    : "Authority session is closed.");
        }
    }

    private void EnsureNotClosedForIntent() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Close();
        _disposed = true;
        _previewForks.Dispose();
        _domains.Dispose();
    }

    private sealed class TickBridge(AuthoritySession owner) : ITickEndObserver
    {
        public void OnTickEnded(MatchState state, int worldTick, int? causeEventId)
            => owner.OnKernelTickEnded(state, worldTick, causeEventId);
    }
}
