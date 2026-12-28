using AtbDuel.Contracts;
using ActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
using WeaponComposition = AtbDuel.Characters.WeaponComposition;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// The single projection filter (R4.3). Every viewer-visible snapshot, event stream and
/// exported projected replay is produced here. Kernel-only facts never leave this class;
/// owner-private facts go only to the owning player's stream; public facts go to all
/// viewers. Each viewer stream is independently contiguous, so hidden events cannot be
/// inferred from sequence gaps.
/// </summary>
internal sealed class AuthorityProjector
{
    private static readonly ViewerScope[] AllViewers =
    [
        ViewerScope.Player0,
        ViewerScope.Player1,
        ViewerScope.Spectator,
    ];

    private readonly Dictionary<ViewerScope, List<ProjectedEvent>> _streams = new()
    {
        [ViewerScope.Player0] = [],
        [ViewerScope.Player1] = [],
        [ViewerScope.Spectator] = [],
    };

    private readonly Dictionary<UnitId, KernelSide> _sides;
    private readonly Dictionary<UnitId, WeaponComposition> _weapons;
    private readonly Dictionary<UnitId, SortedSet<string>> _revealed = new();
    private readonly HashSet<WeaponInstanceId> _revealedInstances = new();
    private readonly Dictionary<ViewerScope, Dictionary<int, long>> _kernelSequences = new()
    {
        [ViewerScope.Player0] = new Dictionary<int, long>(),
        [ViewerScope.Player1] = new Dictionary<int, long>(),
        [ViewerScope.Spectator] = new Dictionary<int, long>(),
    };

    public AuthorityProjector(
        IReadOnlyDictionary<UnitId, KernelSide> sides,
        IReadOnlyDictionary<UnitId, WeaponComposition> weapons)
    {
        _sides = sides.ToDictionary(p => p.Key, p => p.Value);
        _weapons = weapons.ToDictionary(p => p.Key, p => p.Value);
    }

    public long LastSequence(ViewerScope viewer) => _streams[viewer].Count;

    public IReadOnlyList<ProjectedEvent> EventsAfter(ViewerScope viewer, long afterSequence)
        => _streams[viewer].Where(e => e.Sequence > afterSequence).ToArray();

    public IReadOnlyList<string> RevealedWeaponIds(UnitId unit)
        => _revealed.TryGetValue(unit, out var set) ? set.ToArray() : [];

    /// <summary>
    /// Translates a global kernel event id to the Sequence of that event inside the viewer's
    /// own contiguous stream when it was projected there; null when hidden or unknown.
    /// Exposed causal links never carry global counters, so hidden events stay invisible.
    /// </summary>
    public long? CauseSequenceOf(ViewerScope viewer, int? kernelEventId)
        => kernelEventId is int id
           && _kernelSequences.TryGetValue(viewer, out var sequences)
           && sequences.TryGetValue(id, out var sequence)
            ? sequence
            : null;

    /// <summary>
    /// Rebuilds the monotonic public reveal view from authoritative reveal state after a commit:
    /// the battle's weapon slots are the live mirror and the weapon registry records are the
    /// persistent ledger (so a revealed weapon stays revealed after its record loses usability).
    /// </summary>
    public void RecordState(MatchState state)
    {
        var next = new Dictionary<UnitId, SortedSet<string>>();
        var nextInstances = new HashSet<WeaponInstanceId>();

        void Mark(WeaponInstanceId weapon)
        {
            if (!nextInstances.Add(weapon))
            {
                return;
            }

            var publicId = WeaponId(weapon);
            if (!next.TryGetValue(weapon.Owner, out var set))
            {
                set = new SortedSet<string>(StringComparer.Ordinal);
                next[weapon.Owner] = set;
            }

            set.Add(publicId);
        }

        foreach (var record in state.Registry.Records)
        {
            if (record.Kind != RegistryRecordKind.Weapon
                || !record.Revealed
                || record.WeaponInstance is not WeaponInstanceId registered)
            {
                continue;
            }

            Mark(registered);
        }

        foreach (var unit in state.Battle.Units)
        {
            if (unit.Current is { Revealed: true } current)
            {
                Mark(current.InstanceId);
            }

            if (unit.Reserve is { Revealed: true } reserve)
            {
                Mark(reserve.InstanceId);
            }
        }

        _revealed.Clear();
        foreach (var pair in next)
        {
            _revealed[pair.Key] = pair.Value;
        }

        _revealedInstances.Clear();
        foreach (var instance in nextInstances)
        {
            _revealedInstances.Add(instance);
        }
    }

    /// <summary>
    /// Whether a weapon identity may appear in public fields of a fact. Owner streams do not
    /// consult this: a unit's owner always knows its own weapons.
    /// </summary>
    public bool IsWeaponRevealed(WeaponInstanceId weapon) => _revealedInstances.Contains(weapon);

    public void Project(IReadOnlyList<LoggedKernelEvent> events, long publicRevision)
    {
        foreach (var entry in events)
        {
            ProjectOne(entry, publicRevision);
        }
    }

    /// <summary>
    /// Generic projection: the semantics come from the fact's own Describe() declaration —
    /// audience, kind and field sets — never from a switch over concrete event types (G1 / ADR 18).
    /// Public facts reach every viewer; Owner facts reach only the owning player's stream (with
    /// OwnerExtra fields added); AuthorityOnly / Unknown facts reach nobody. Hidden events never
    /// occupy a sequence slot because each viewer stream is stamped independently.
    /// </summary>
    private void ProjectOne(LoggedKernelEvent entry, long revision)
    {
        var desc = entry.Event.Describe();

        if (desc.Audience == FactAudience.AuthorityOnly || desc.Kind == FactKind.Unknown)
        {
            return;
        }

        var projectedKind = (ProjectedEventKind)(int)desc.Kind;
        var ownerView = desc.Owner is UnitId ownerUnit ? OwnerView(ownerUnit) : (ViewerScope?)null;

        if (desc.Audience == FactAudience.Public)
        {
            var publicFields = DisclosePublicWeaponIdentities(desc.Public);
            foreach (var viewer in AllViewers)
            {
                var fields = viewer == ownerView
                    ? Merge(desc.Public, desc.OwnerExtra)
                    : publicFields;
                var template = Translate(projectedKind, fields) with
                {
                    CauseSequence = CauseSequenceOf(viewer, entry.CauseEventId),
                };
                Add(viewer, template, revision, entry.Sequence);
            }

            return;
        }

        // Owner-only default: the owning player's stream alone, public fields plus owner extras.
        if (ownerView is ViewerScope ownerViewer)
        {
            var template = Translate(projectedKind, Merge(desc.Public, desc.OwnerExtra)) with
            {
                CauseSequence = CauseSequenceOf(ownerViewer, entry.CauseEventId),
            };
            Add(ownerViewer, template, revision, entry.Sequence);
        }
    }

    /// <summary>
    /// Removes still-undisclosed weapon identities from the non-owner portion of a public fact.
    /// The fact itself stays visible (its kind, unit and outcome are public); only the weapon
    /// identity fields are withheld until the visibility rules reveal them. The owner's merged
    /// stream is built from the original public fields and therefore never loses its own ids.
    /// </summary>
    private FactFields DisclosePublicWeaponIdentities(FactFields fields)
    {
        var weapon = fields.Weapon is WeaponInstanceId current && !IsWeaponRevealed(current)
            ? null
            : fields.Weapon;
        var other = fields.OtherWeapon is WeaponInstanceId otherWeapon && !IsWeaponRevealed(otherWeapon)
            ? null
            : fields.OtherWeapon;
        return weapon == fields.Weapon && other == fields.OtherWeapon
            ? fields
            : fields with { Weapon = weapon, OtherWeapon = other };
    }

    /// <summary>Mechanically overlay owner-only fields onto the public field set.</summary>
    private static FactFields Merge(FactFields publicFields, FactFields ownerExtra)
        => new(
            UnitId: ownerExtra.UnitId ?? publicFields.UnitId,
            TargetUnitId: ownerExtra.TargetUnitId ?? publicFields.TargetUnitId,
            Amount: ownerExtra.Amount ?? publicFields.Amount,
            BeforeHp: ownerExtra.BeforeHp ?? publicFields.BeforeHp,
            AfterHp: ownerExtra.AfterHp ?? publicFields.AfterHp,
            FromCell: ownerExtra.FromCell ?? publicFields.FromCell,
            ToCell: ownerExtra.ToCell ?? publicFields.ToCell,
            Round: ownerExtra.Round ?? publicFields.Round,
            WorldTick: ownerExtra.WorldTick ?? publicFields.WorldTick,
            FromVersion: ownerExtra.FromVersion ?? publicFields.FromVersion,
            ToVersion: ownerExtra.ToVersion ?? publicFields.ToVersion,
            ActionId: ownerExtra.ActionId ?? publicFields.ActionId,
            RejectCode: ownerExtra.RejectCode ?? publicFields.RejectCode,
            Outcome: ownerExtra.Outcome ?? publicFields.Outcome,
            Weapon: ownerExtra.Weapon ?? publicFields.Weapon,
            OtherWeapon: ownerExtra.OtherWeapon ?? publicFields.OtherWeapon,
            Detail: ownerExtra.Detail ?? publicFields.Detail,
            OrderId: ownerExtra.OrderId ?? publicFields.OrderId,
            DeliveredJars: ownerExtra.DeliveredJars ?? publicFields.DeliveredJars,
            TotalJars: ownerExtra.TotalJars ?? publicFields.TotalJars,
            EventCount: ownerExtra.EventCount ?? publicFields.EventCount,
            ActualCost: ownerExtra.ActualCost ?? publicFields.ActualCost,
            SkillInstanceId: ownerExtra.SkillInstanceId ?? publicFields.SkillInstanceId,
            SkillOrderInstanceId: ownerExtra.SkillOrderInstanceId ?? publicFields.SkillOrderInstanceId,
            SchedulerTick: ownerExtra.SchedulerTick ?? publicFields.SchedulerTick,
            StageIndex: ownerExtra.StageIndex ?? publicFields.StageIndex,
            StageName: ownerExtra.StageName ?? publicFields.StageName,
            StageOk: ownerExtra.StageOk ?? publicFields.StageOk,
            DamageOutcomes: ownerExtra.DamageOutcomes ?? publicFields.DamageOutcomes);

    /// <summary>
    /// Translate neutral Kernel fields into the Contracts projection type. No event-type logic:
    /// only id translation (WeaponInstanceId → string id) via session context and value copying.
    /// </summary>
    private ProjectedEvent Translate(ProjectedEventKind kind, FactFields f)
        => new()
        {
            Sequence = 0,
            Revision = 0,
            Kind = kind,
            UnitId = f.UnitId,
            TargetUnitId = f.TargetUnitId,
            Amount = f.Amount,
            BeforeHp = f.BeforeHp,
            AfterHp = f.AfterHp,
            FromCell = f.FromCell,
            ToCell = f.ToCell,
            Round = f.Round,
            WorldTick = f.WorldTick,
            OrderId = f.OrderId,
            DeliveredJars = f.DeliveredJars,
            TotalJars = f.TotalJars,
            ActualCost = f.ActualCost,
            SkillInstanceId = f.SkillInstanceId,
            SkillOrderInstanceId = f.SkillOrderInstanceId,
            EventCount = f.EventCount,
            FromVersion = f.FromVersion,
            ToVersion = f.ToVersion,
            ActionId = f.ActionId,
            RejectCode = f.RejectCode is int code ? (ActionRejectCode)code : null,
            Outcome = f.Outcome,
            WeaponId = f.Weapon is WeaponInstanceId weapon ? WeaponId(weapon) : null,
            OtherWeaponId = f.OtherWeapon is WeaponInstanceId other ? WeaponId(other) : null,
            Detail = f.Detail,
            SchedulerTick = f.SchedulerTick,
            StageIndex = f.StageIndex,
            StageName = f.StageName,
            StageOk = f.StageOk,
            DamageOutcomes = f.DamageOutcomes is null
                ? null
                : Array.AsReadOnly(f.DamageOutcomes.Select(outcome => new ProjectedDamageOutcome(
                    outcome.Channel is CombatChannel channel ? (ProjectedDamageChannel)(int)channel : null,
                    outcome.Layer is ArmorLayerKind layer ? (ProjectedArmorLayer)(int)layer : null,
                    outcome.RawDamageFixed,
                    outcome.ConsumeFixed,
                    outcome.ArmorSpentFixed,
                    outcome.OverflowFixed,
                    outcome.BrokeArmor,
                    outcome.BypassedArmor)).ToArray()),
        };

    /// <summary>
    /// Public weapon template id resolved directly from the weapon composition concept, with no
    /// intermediate ordinal-to-id copy. The individual's identity stays on the weapon instance.
    /// </summary>
    private string WeaponId(WeaponInstanceId instance)
    {
        if (_weapons.TryGetValue(instance.Owner, out var composition)
            && composition.WeaponAtOrdinal(instance.Ordinal) is { } equipment)
        {
            return equipment.Definition.Id;
        }

        throw new InvalidOperationException(
            $"No weapon definition recorded for unit {instance.Owner.Value} ordinal {instance.Ordinal}.");
    }

    private ViewerScope OwnerView(UnitId unit)
        => _sides[unit] == KernelSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private void Add(ViewerScope viewer, ProjectedEvent template, long revision, int kernelEventId)
    {
        var stream = _streams[viewer];
        var sequence = stream.Count + 1;
        stream.Add(template with
        {
            Sequence = sequence,
            Revision = revision,
        });
        _kernelSequences[viewer][kernelEventId] = sequence;
    }

}
