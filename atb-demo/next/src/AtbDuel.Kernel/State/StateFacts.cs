namespace AtbDuel.Kernel;

/// <summary>First-class state kinds owned by the authoritative battle state.</summary>
internal enum StateFactKind
{
    Exists = 0,
    Frozen = 1,
    Dead = 2,
    Lost = 3,
    /// <summary>Latest observed order-execution stage on an order-instance subject.</summary>
    OrderStage = 4,
}

internal enum StateFactVisibility
{
    OwnerPrivate = 0,
    Public = 1,
}

internal readonly record struct StateFactKey(string Subject, StateFactKind Kind);

// StateFactEntry.CauseEventId: global id of the kernel event that caused this fact write
// (null for command-rooted writes). Kept on the entry so "why did this change" is traceable.
internal sealed record StateFactEntry(
    string Subject,
    StateFactKind Kind,
    bool Value,
    string Source,
    string Reason,
    long Revision,
    int RegisteredTick,
    StateFactVisibility Visibility,
    OrderStageTransition? OrderStage = null,
    int? CauseEventId = null);

/// <summary>Derived query result. Raw facts remain inspectable for owner-authorized projection.</summary>
internal readonly record struct StateFactReadout(
    string Subject,
    bool Exists,
    bool Frozen,
    bool Dead,
    bool Lost)
{
    /// <summary>Exists=false dominates; dead dominates frozen. Lost never revives or kills.</summary>
    public bool CanAct => Exists && !Dead;
}

/// <summary>
/// Unified state truth for one MatchState. Facts carry provenance (source/reason/revision/tick/
/// visibility); consumers ask this ledger instead of consulting scattered outer booleans.
/// </summary>
internal sealed class StateFactLedger
{
    private Dictionary<StateFactKey, StateFactEntry> _entries = [];
    private long _revision;

    public long Revision => _revision;

    public StateFactEntry SetTruth(
        StateFactKind kind,
        string subject,
        bool value,
        string source,
        string reason,
        int registeredTick,
        StateFactVisibility visibility,
        int? causeEventId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        _revision++;
        var entry = new StateFactEntry(
            subject, kind, value, source, reason, _revision, registeredTick, visibility, null, causeEventId);
        _entries[new StateFactKey(subject, kind)] = entry;
        return entry;
    }

    /// <summary>
    /// Records the latest observed execution stage of an order-instance subject. Stage facts
    /// are owned by the subject and stay owner-private; the typed stage payload travels with
    /// the entry so consumers never parse display strings.
    /// </summary>
    public StateFactEntry SetOrderStage(
        string subject,
        OrderStageTransition stage,
        string source,
        string reason,
        int registeredTick,
        StateFactVisibility visibility,
        int? causeEventId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        _revision++;
        var entry = new StateFactEntry(
            subject,
            StateFactKind.OrderStage,
            true,
            source,
            reason,
            _revision,
            registeredTick,
            visibility,
            stage,
            causeEventId);
        _entries[new StateFactKey(subject, StateFactKind.OrderStage)] = entry;
        return entry;
    }

    public bool Value(string subject, StateFactKind kind)
        => _entries.TryGetValue(new StateFactKey(subject, kind), out var entry) && entry.Value;

    public StateFactReadout Query(string subject)
    {
        var exists = Value(subject, StateFactKind.Exists);
        if (!exists)
        {
            return new StateFactReadout(subject, false, false, false, false);
        }

        var dead = Value(subject, StateFactKind.Dead);
        var frozen = !dead && Value(subject, StateFactKind.Frozen);
        var lost = Value(subject, StateFactKind.Lost);
        return new StateFactReadout(subject, true, frozen, dead, lost);
    }

    public StateFactEntry? Find(string subject, StateFactKind kind)
        => _entries.GetValueOrDefault(new StateFactKey(subject, kind));

    /// <summary>Stable ordering for canonical digests and owner projections.</summary>
    public IReadOnlyList<StateFactEntry> Export()
        => _entries.Values
            .OrderBy(entry => entry.Subject, StringComparer.Ordinal)
            .ThenBy(entry => (int)entry.Kind)
            .Select(entry => entry with { })
            .ToArray();

    public StateFactLedger Clone()
    {
        var copy = new StateFactLedger { _revision = _revision };
        foreach (var pair in _entries)
        {
            copy._entries[pair.Key] = pair.Value with { };
        }

        return copy;
    }
}

internal enum RegistryRecordKind
{
    Entity = 0,
    ActionSlot = 1,
    AbilitySource = 2,
    Weapon = 3,
    /// <summary>Installed order instance subject; carries its latest observed macro stage.</summary>
    OrderExecution = 4,
}

internal enum AbilitySourceKind
{
    WeaponSkill = 0,
    OrderSkill = 1,
    CharacterSkill = 2,
}

/// <summary>One batch-registered entity/slot. Identity is the subject, never a list index.</summary>
internal sealed record RegistryRecord(
    string Subject,
    RegistryRecordKind Kind,
    string OwnerSubject,
    string SourceId,
    int RegisteredTick,
    StateFactVisibility Visibility,
    ActionLockSlot? LockSlot = null,
    AbilitySourceKind? AbilityKind = null,
    WeaponInstanceId? WeaponInstance = null,
    int? OrderId = null,
    SkillProfile? WeaponSkill = null,
    SkillProfile? Skill = null,
    bool Revealed = false,
    OrderStageTransition? OrderStage = null);

/// <summary>
/// Per-battle registration book. Registration is a single batch at BeginBattle in this
/// version; the registry itself is domain state and is cloned with the match.
/// </summary>
internal sealed class BattleRegistry
{
    private Dictionary<string, RegistryRecord> _records = new(StringComparer.Ordinal);
    private long _revision;

    public long Revision => _revision;

    public bool IsRegistered(string subject) => _records.ContainsKey(subject);

    public bool Contains(string subject) => IsRegistered(subject);

    public RegistryRecord? Find(string subject) => _records.GetValueOrDefault(subject);

    public IEnumerable<RegistryRecord> Records => _records.Values
        .OrderBy(record => record.Subject, StringComparer.Ordinal);

    public bool Register(RegistryRecord record, StateFactLedger facts)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (_records.ContainsKey(record.Subject))
        {
            return false;
        }

        _records.Add(record.Subject, record);
        facts.SetTruth(
            StateFactKind.Exists,
            record.Subject,
            true,
            record.SourceId,
            "registered",
            record.RegisteredTick,
            record.Visibility);
        _revision++;
        return true;
    }

    public bool Unregister(string subject, StateFactLedger facts, string reason, int tick)
    {
        if (!_records.TryGetValue(subject, out var record))
        {
            return false;
        }

        _records.Remove(subject);
        facts.SetTruth(StateFactKind.Exists, subject, false, record.SourceId, reason, tick, record.Visibility);
        _revision++;
        return true;
    }

    /// <summary>Marks a registered weapon record as publicly revealed; reveal is monotonic.</summary>
    public bool MarkWeaponRevealed(WeaponInstanceId weapon)
    {
        var subject = StateSubjects.Weapon(weapon.Owner, weapon);
        if (!_records.TryGetValue(subject, out var record)
            || record.Kind != RegistryRecordKind.Weapon
            || record.Revealed)
        {
            return false;
        }

        _records[subject] = record with { Revealed = true };
        _revision++;
        return true;
    }

    /// <summary>Updates the latest observed stage on an already-registered order instance.</summary>
    public bool SetOrderStage(string subject, OrderStageTransition stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (!_records.TryGetValue(subject, out var record)
            || record.Kind != RegistryRecordKind.OrderExecution)
        {
            return false;
        }

        _records[subject] = record with { OrderStage = stage };
        _revision++;
        return true;
    }

    public BattleRegistry Clone()
    {
        var copy = new BattleRegistry { _revision = _revision };
        foreach (var pair in _records)
        {
            copy._records[pair.Key] = pair.Value with { };
        }

        return copy;
    }
}

internal static class StateSubjects
{
    public static string Unit(UnitId unit)
        => "unit:" + unit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string ActionSlot(UnitId unit, ActionLockSlot slot) => Unit(unit) + "/slot/" + slot;
    public static string Ability(UnitId unit, string sourceKey) => Unit(unit) + "/ability/" + sourceKey;
    public static string Weapon(UnitId unit, WeaponInstanceId weapon) => Unit(unit) + "/weapon/" + weapon.Ordinal;
    public static string WeaponSource(UnitId unit, WeaponInstanceId weapon) => Ability(unit, "weapon:" + weapon.Ordinal);
    public static string WeaponSkillSource(UnitId unit, WeaponInstanceId weapon, string skillId)
        => Ability(unit, "weapon:" + weapon.Ordinal + "/skill:" + skillId);
    public static string CharacterSkillSource(UnitId unit, string skillInstanceId)
        => Ability(unit, "character/skill:" + skillInstanceId);
    public static string OrderSource(UnitId unit, int orderId) => Ability(unit, "order:" + orderId);
    /// <summary>Stable subject of one installed order instance owned by a unit.</summary>
    public static string OrderRun(UnitId unit, int orderId) => Unit(unit) + "/order/" + orderId;
}

/// <summary>Push registration commands gathered before the single BeginBattle batch commit.</summary>
internal sealed record PendingOrderAbility(UnitId Owner, int OrderId);

/// <summary>A source slot that survived derivation: ownership is attached, not reverse looked up.</summary>
internal sealed record DerivedActionSource(
    string ActionId,
    UnitId Actor,
    string? slot,
    int? OrderId = null,
    string? SourceSubject = null,
    SkillProfile? WeaponSkill = null);

/// <summary>
/// Pure candidate-source derivation from registered slots and state facts. This does not decide
/// targets or execute anything; ActionPipeline remains the single validator/simulator.
/// </summary>
internal static class ActionSourceDeriver
{
    public static IReadOnlyList<DerivedActionSource> Derive(MatchState state, ActionRegistry registry, UnitId actorId)
    {
        var actor = state.Battle.Find(actorId);
        var actorFact = state.Facts.Query(StateSubjects.Unit(actorId));
        if (actor is null || !actorFact.CanAct || actorFact.Frozen)
        {
            return [];
        }

        var result = new List<DerivedActionSource>();
        void Add(
            string actionId,
            string? slot = null,
            int? orderId = null,
            string? subject = null,
            SkillProfile? weaponSkill = null)
        {
            if (registry.TryGet(actionId, out _))
            {
                result.Add(new DerivedActionSource(actionId, actorId, slot, orderId, subject, weaponSkill));
            }
        }

        bool SlotAvailable(ActionLockSlot slot)
        {
            if (state.Battle.Phase != KernelPhase.Battle)
            {
                return true;
            }

            var subject = StateSubjects.ActionSlot(actorId, slot);
            var record = state.Registry.Find(subject);
            var fact = state.Facts.Query(subject);
            return record is { Kind: RegistryRecordKind.ActionSlot }
                   && record.LockSlot == slot
                   && fact.Exists
                   && !fact.Dead
                   && !fact.Frozen;
        }

        foreach (var action in registry.Definitions.OrderBy(definition => definition.ActionId, StringComparer.Ordinal))
        {
            if (!SlotAvailable(action.LockSlot))
            {
                continue;
            }

            if (action.ActionId == BaselineActions.CombatAttack)
            {
                // Rules 02 §10.5: no current weapon still attacks with the fixed barehand
                // profile (1 hit, 1 damage, range 1, single target). It is never a skill
                // carrier, but attack sources must not vanish when both weapons are spent.
                Add(action.ActionId, actor.Current is null ? "attack-barehand" : "attack");
            }
            else if (action.ActionId == BaselineActions.CombatSkill)
            {
                var current = actor.Current;
                if (current is null)
                {
                    continue;
                }

                foreach (var record in state.Registry.Records
                             .Where(record => record.Kind == RegistryRecordKind.AbilitySource
                                 && record.AbilityKind == AbilitySourceKind.WeaponSkill
                                 && record.WeaponInstance == current.InstanceId)
                             .OrderBy(record => record.Subject, StringComparer.Ordinal))
                {
                    var fact = state.Facts.Query(record.Subject);
                    if (fact.CanAct && !fact.Lost && record.WeaponSkill is not null)
                    {
                        Add(action.ActionId, "weapon-skill", subject: record.Subject, weaponSkill: record.WeaponSkill);
                    }
                }
            }
            else if (action.ActionId == BaselineActions.CombatUseSkill)
            {
                foreach (var record in state.Registry.Records                foreach (var record in state.Registry.Records
                             .Where(record => record.Kind == RegistryRecordKind.AbilitySource
                                 && record.OwnerSubject == StateSubjects.Unit(actorId)
                                 && record.AbilityKind == AbilitySourceKind.OrderSkill
                                 && record.OrderId is not null)
                             .OrderBy(record => record.Subject, StringComparer.Ordinal))
                {
                    var fact = state.Facts.Query(record.Subject);
                    if (fact.Exists && !fact.Dead && !fact.Frozen && !fact.Lost && record.OrderId is int orderId)
                        Add(BaselineActions.CombatOrder, "legacy-order-binding", orderId, record.Subject);
                }


                             .Where(record => record.Kind == RegistryRecordKind.AbilitySource
                                 && record.OwnerSubject == StateSubjects.Unit(actorId)
                                 && record.AbilityKind is AbilitySourceKind.CharacterSkill or AbilitySourceKind.WeaponSkill)
                             .Where(record => record.AbilityKind == AbilitySourceKind.CharacterSkill
                                 || (actor.Current is not null && record.WeaponInstance == actor.Current.InstanceId))
                             .OrderBy(record => record.Subject, StringComparer.Ordinal))
                {
                    var fact = state.Facts.Query(record.Subject);
                    if (fact.CanAct && !fact.Lost && (record.Skill ?? record.WeaponSkill) is not null)
                    {
                        Add(action.ActionId, "skill-order", subject: record.Subject,
                            weaponSkill: record.Skill ?? record.WeaponSkill);
                    }
                }
            }
            else if (action.ActionId == BaselineActions.CombatOrder)
            {
                foreach (var record in state.Registry.Records)
                {
                    if (record.Kind != RegistryRecordKind.AbilitySource
                        || record.AbilityKind != AbilitySourceKind.OrderSkill
                        || record.OwnerSubject != StateSubjects.Unit(actorId)
                        || record.OrderId is not int orderId)
                    {
                        continue;
                    }

                    var fact = state.Facts.Query(record.Subject);
                    if (fact.Exists && !fact.Dead && !fact.Frozen && !fact.Lost)
                    {
                        Add(action.ActionId, "order-skill", orderId, record.Subject);
                    }
                }
            }
            else if (action.ActionId == BaselineActions.PrepSwitch)
            {
                if (actor.Reserve is not null)
                {
                    Add(action.ActionId, "weapon-switch");
                }
            }
            else if (action.ActionId == BaselineActions.PrepSwap)
            {
                var hasAlly = state.Battle.Units.Any(other =>
                    other.Id != actorId
                    && other.Side == actor.Side
                    && state.Facts.Query(StateSubjects.Unit(other.Id)) is { CanAct: true, Frozen: false });
                if (hasAlly)
                {
                    Add(action.ActionId, "swap");
                }
            }
        }

        return result;
    }
}
