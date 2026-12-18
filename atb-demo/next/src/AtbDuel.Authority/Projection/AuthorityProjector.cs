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

    private void ProjectOne(KernelEvent kernelEvent, long revision)
    {
        switch (kernelEvent)
        {
            case RoundStarted e:
                AddPublic(Event(ProjectedEventKind.RoundStarted, round: e.Round), revision);
                break;

            case TickAdvanced e:
                AddPublic(Event(ProjectedEventKind.TickAdvanced, worldTick: e.WorldTick), revision);
                break;

            case RandomResolved:
                // AuthorityOnly: raw RNG outcomes never enter any viewer stream.
                break;

            case ReadySelected e:
                AddPublic(
                    Event(
                        ProjectedEventKind.ReadySelected,
                        unitId: e.Unit.Value,
                        amount: e.Ready.Count,
                        detail: e.RandomTie ? "RandomTie" : "Order"),
                    revision);
                break;

            case PendingCancelled e:
                AddPublic(
                    Event(
                        ProjectedEventKind.PendingCancelled,
                        unitId: e.Unit.Value,
                        detail: e.Reason.ToString()),
                    revision);
                break;

            case ActionConsumed e:
                AddPublic(Event(ProjectedEventKind.ActionConsumed, unitId: e.Unit.Value), revision);
                break;

            case ActionStepExecuted e:
                AddPublic(
                    Event(
                        ProjectedEventKind.ActionStepExecuted,
                        unitId: e.Target?.Value,
                        actionId: e.ActionId,
                        detail: e.LockSlot.ToString()),
                    revision);
                break;

            case ActionSkipped e:
                AddPublic(
                    Event(
                        ProjectedEventKind.ActionSkipped,
                        actionId: e.ActionId,
                        rejectCode: (ActionRejectCode)(int)e.Reason),
                    revision);
                break;

            case DamageDealt e:
                AddPublic(
                    Event(
                        ProjectedEventKind.DamageDealt,
                        unitId: e.Source.Value,
                        targetUnitId: e.Target.Value,
                        amount: e.Amount,
                        beforeHp: e.BeforeHp,
                        afterHp: e.AfterHp),
                    revision);
                break;

            case Healed e:
                AddPublic(
                    Event(
                        ProjectedEventKind.Healed,
                        unitId: e.Source.Value,
                        targetUnitId: e.Target.Value,
                        amount: e.Amount,
                        beforeHp: e.BeforeHp,
                        afterHp: e.AfterHp),
                    revision);
                break;

            case UnitDied e:
                AddPublic(Event(ProjectedEventKind.UnitDied, unitId: e.Unit.Value), revision);
                break;

            case UnitsSwapped e:
                AddPublic(
                    Event(
                        ProjectedEventKind.UnitsSwapped,
                        unitId: e.Actor.Value,
                        targetUnitId: e.Target.Value,
                        fromCell: e.ActorCell,
                        toCell: e.TargetCell),
                    revision);
                break;

            case WeaponSwitched e:
            {
                var ownerView = OwnerView(e.Unit);
                var newCurrentId = WeaponId(e.NewCurrent);
                foreach (var viewer in AllViewers)
                {
                    var projected = Event(
                        ProjectedEventKind.WeaponSwitched,
                        unitId: e.Unit.Value,
                        weaponId: newCurrentId);
                    if (viewer == ownerView && e.NewReserve is WeaponInstanceId reserve)
                    {
                        // The owner knows their own reserve slot; other viewers only see the
                        // public current weapon identity.
                        projected = projected with { OtherWeaponId = WeaponId(reserve) };
                    }

                    Add(viewer, projected, revision);
                }

                break;
            }

            case WeaponConsumed e:
            {
                // The consumed current weapon was public; a promoted reserve becomes the new
                // public current weapon and is therefore revealed irreversibly.
                AddPublic(
                    Event(
                        ProjectedEventKind.WeaponConsumed,
                        unitId: e.Unit.Value,
                        weaponId: WeaponId(e.Consumed),
                        otherWeaponId: e.Promoted is WeaponInstanceId promoted ? WeaponId(promoted) : null),
                    revision);
                break;
            }

            case OrderActionResolved e:
            {
                var ownerView = OwnerView(e.Actor);
                foreach (var viewer in AllViewers)
                {
                    var projected = Event(
                        ProjectedEventKind.OrderActionResolved,
                        unitId: e.Actor.Value,
                        outcome: e.Outcome.ToString());
                    if (viewer == ownerView)
                    {
                        // Order instance id, jar counts and cost are owner-private by default.
                        projected = projected with
                        {
                            OrderId = e.OrderId,
                            DeliveredJars = e.DeliveredJars,
                            TotalJars = e.TotalJars,
                            ActualCost = e.ActualCost,
                            EventCount = e.EventCount,
                        };
                    }

                    Add(viewer, projected, revision);
                }

                break;
            }

            case AssemblyChanged e:
            {
                // Assembly/config change is owner-private by default; other viewers get no
                // event at all (not even a placeholder, and no sequence gap).
                var projected = Event(
                    ProjectedEventKind.AssemblyChanged,
                    unitId: e.Unit.Value,
                    fromVersion: e.FromVersion,
                    toVersion: e.ToVersion,
                    detail: e.Trigger.ToString());
                Add(OwnerView(e.Unit), projected, revision);
                break;
            }

            case RoundEnded e:
                AddPublic(
                    Event(ProjectedEventKind.RoundEnded, round: e.Round, worldTick: e.StopTick),
                    revision);
                break;

            case UnitRemoved e:
                AddPublic(Event(ProjectedEventKind.UnitRemoved, unitId: e.Unit.Value), revision);
                break;

            case UnitAdvanced e:
                AddPublic(
                    Event(
                        ProjectedEventKind.UnitAdvanced,
                        unitId: e.Unit.Value,
                        fromCell: e.FromCell,
                        toCell: e.ToCell),
                    revision);
                break;

            case GameEnded e:
                AddPublic(Event(ProjectedEventKind.GameEnded, outcome: e.Outcome.ToString()), revision);
                break;

            default:
                throw new InvalidOperationException("Unprojected kernel event: " + kernelEvent.GetType().Name);
        }
    }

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

    private void AddPublic(ProjectedEvent template, long revision)
    {
        foreach (var viewer in AllViewers)
        {
            Add(viewer, template, revision);
        }
    }

    private void Add(ViewerScope viewer, ProjectedEvent template, long revision)
    {
        var stream = _streams[viewer];
        stream.Add(template with
        {
            Sequence = stream.Count + 1,
            Revision = revision,
        });
    }

    private static ProjectedEvent Event(
        ProjectedEventKind kind,
        int? unitId = null,
        int? targetUnitId = null,
        int? amount = null,
        int? beforeHp = null,
        int? afterHp = null,
        int? fromCell = null,
        int? toCell = null,
        int? round = null,
        int? worldTick = null,
        int? fromVersion = null,
        int? toVersion = null,
        string? actionId = null,
        ActionRejectCode? rejectCode = null,
        string? outcome = null,
        string? weaponId = null,
        string? otherWeaponId = null,
        string? detail = null)
        => new()
        {
            Sequence = 0,
            Revision = 0,
            Kind = kind,
            UnitId = unitId,
            TargetUnitId = targetUnitId,
            Amount = amount,
            BeforeHp = beforeHp,
            AfterHp = afterHp,
            FromCell = fromCell,
            ToCell = toCell,
            Round = round,
            WorldTick = worldTick,
            FromVersion = fromVersion,
            ToVersion = toVersion,
            ActionId = actionId,
            RejectCode = rejectCode,
            Outcome = outcome,
            WeaponId = weaponId,
            OtherWeaponId = otherWeaponId,
            Detail = detail,
        };
}
