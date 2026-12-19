using AtbDuel.Contracts;
using ActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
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
    private readonly Dictionary<UnitId, Dictionary<int, string>> _weaponIds;
    private readonly Dictionary<UnitId, SortedSet<string>> _revealed = new();

    public AuthorityProjector(
        IReadOnlyDictionary<UnitId, KernelSide> sides,
        IReadOnlyDictionary<UnitId, IReadOnlyDictionary<int, string>> weaponIds)
    {
        _sides = sides.ToDictionary(p => p.Key, p => p.Value);
        _weaponIds = weaponIds.ToDictionary(
            p => p.Key,
            p => new Dictionary<int, string>(p.Value.ToDictionary(w => w.Key, w => w.Value)));
    }

    public long LastSequence(ViewerScope viewer) => _streams[viewer].Count;

    public IReadOnlyList<ProjectedEvent> EventsAfter(ViewerScope viewer, long afterSequence)
        => _streams[viewer].Where(e => e.Sequence > afterSequence).ToArray();

    public IReadOnlyList<string> RevealedWeaponIds(UnitId unit)
        => _revealed.TryGetValue(unit, out var set) ? set.ToArray() : [];

    /// <summary>Updates the monotonic public reveal set from authoritative state after a commit.</summary>
    public void RecordState(MatchState state)
    {
        foreach (var unit in state.Battle.Units)
        {
            if (unit.Current is not null)
            {
                Reveal(unit.Id, unit.Current.Profile.Id);
            }

            if (unit.Reserve is { Revealed: true } reserve)
            {
                Reveal(unit.Id, reserve.Profile.Id);
            }
        }
    }

    public void Project(IReadOnlyList<LoggedKernelEvent> events, long publicRevision)
    {
        foreach (var entry in events)
        {
            ProjectOne(entry.Event, publicRevision);
        }
    }

    /// <summary>
    /// Generic projection: the semantics come from the fact's own Describe() declaration —
    /// audience, kind and field sets — never from a switch over concrete event types (G1 / ADR 18).
    /// Public facts reach every viewer; Owner facts reach only the owning player's stream (with
    /// OwnerExtra fields added); AuthorityOnly / Unknown facts reach nobody. Hidden events never
    /// occupy a sequence slot because each viewer stream is stamped independently.
    /// </summary>
    private void ProjectOne(KernelEvent kernelEvent, long revision)
    {
        var desc = kernelEvent.Describe();

        if (desc.Audience == FactAudience.AuthorityOnly || desc.Kind == FactKind.Unknown)
        {
            return;
        }

        var projectedKind = (ProjectedEventKind)(int)desc.Kind;
        var ownerView = desc.Owner is UnitId ownerUnit ? OwnerView(ownerUnit) : (ViewerScope?)null;

        if (desc.Audience == FactAudience.Public)
        {
            foreach (var viewer in AllViewers)
            {
                var fields = viewer == ownerView ? Merge(desc.Public, desc.OwnerExtra) : desc.Public;
                Add(viewer, Translate(projectedKind, fields), revision);
            }

            return;
        }

        // Owner-only default: the owning player's stream alone, public fields plus owner extras.
        if (ownerView is ViewerScope ownerViewer)
        {
            Add(ownerViewer, Translate(projectedKind, Merge(desc.Public, desc.OwnerExtra)), revision);
        }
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
            ActualCost: ownerExtra.ActualCost ?? publicFields.ActualCost);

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
            EventCount = f.EventCount,
            FromVersion = f.FromVersion,
            ToVersion = f.ToVersion,
            ActionId = f.ActionId,
            RejectCode = f.RejectCode is int code ? (ActionRejectCode)code : null,
            Outcome = f.Outcome,
            WeaponId = f.Weapon is WeaponInstanceId weapon ? WeaponId(weapon) : null,
            OtherWeaponId = f.OtherWeapon is WeaponInstanceId other ? WeaponId(other) : null,
            Detail = f.Detail,
        };

    private void Reveal(UnitId unit, string weaponId)
    {
        if (!_revealed.TryGetValue(unit, out var set))
        {
            set = new SortedSet<string>(StringComparer.Ordinal);
            _revealed[unit] = set;
        }

        set.Add(weaponId);
    }

    private string WeaponId(WeaponInstanceId instance)
    {
        if (_weaponIds.TryGetValue(instance.Owner, out var byOrdinal)
            && byOrdinal.TryGetValue(instance.Ordinal, out var id))
        {
            return id;
        }

        throw new InvalidOperationException(
            $"No weapon definition recorded for unit {instance.Owner.Value} ordinal {instance.Ordinal}.");
    }

    private ViewerScope OwnerView(UnitId unit)
        => _sides[unit] == KernelSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;

    private void Add(ViewerScope viewer, ProjectedEvent template, long revision)
    {
        var stream = _streams[viewer];
        stream.Add(template with
        {
            Sequence = stream.Count + 1,
            Revision = revision,
        });
    }

}
