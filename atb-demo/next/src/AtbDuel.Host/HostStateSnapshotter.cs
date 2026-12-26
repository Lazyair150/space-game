using AtbDuel.Authority;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

internal sealed record HostSessionState(
    HostContentRuntime Content,
    AuthoritySession? Session,
    PreparationSession? Preparation,
    ulong Seed,
    string? AiNote,
    string? DraftId,
    PlayerSide ActiveSeat,
    bool HotSeat,
    HostConceptSelection Concepts);

/// <summary>
/// Builds the host's owner-shaped state projection. This is the single place where the hot-seat
/// privacy boundary is enforced: while the pending actor belongs to the other seat only the
/// public spectator snapshot is returned, with no owner domain, draft, order readout, private
/// events or action candidates.
/// </summary>
internal static class HostStateSnapshotter
{
    public static HostStateDto SnapshotSpectator(HostSessionState state)
    {
        var session = state.Session
            ?? throw new InvalidOperationException("A spectator battle view is available only after the battle has started.");
        var spectator = session.GetView(ViewerScope.Spectator);
        var publicPending = spectator.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == spectator.Battle.PendingUnitId);
        return new HostStateDto(
            spectator,
            session.GetEventsAfter(ViewerScope.Spectator, 0),
            false,
            state.Seed,
            state.AiNote,
            null,
            null,
            null,
            [],
            null,
            state.HotSeat,
            state.ActiveSeat,
            publicPending?.Side,
            BuildTelemetry(session, ViewerScope.Spectator),
            null,
            HostConceptCatalog.StateOf(state.Concepts));
    }

    public static (HostStateDto State, string? EffectiveDraftId) Snapshot(HostSessionState state)
    {
        if (state.Session is null)
        {
            var preparation = state.Preparation
                ?? throw new InvalidOperationException("Local host has neither a preparation nor a battle session.");
            var document = state.Content.Document;
            return (new HostStateDto(
                null,
                [],
                false,
                state.Seed,
                null,
                null,
                null,
                new HostPreparationDto(
                    preparation.GetCurrentView(),
                    document.Roles,
                    document.Weapons,
                    document.WeaponCategories,
                    document.Skills,
                    document.ProducerLibrary ?? [],
                    document.WorkbenchLibrary ?? [],
                    document.OrderLibrary ?? [],
                    document.Shapes.Shapes.Select(shape => new HostShapeDto(shape.Id.Value, shape.Name)).ToArray(),
                    document.ArmorLibrary),
                null,
                null,
                state.HotSeat,
                state.ActiveSeat,
                null,
                null,
                null,
                HostConceptCatalog.StateOf(state.Concepts)), state.DraftId);
        }

        var session = state.Session;
        var spectator = session.GetView(ViewerScope.Spectator);
        var publicPending = spectator.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == spectator.Battle.PendingUnitId);
        if (state.HotSeat && publicPending is not null && publicPending.Side != state.ActiveSeat)
        {
            return (new HostStateDto(
                spectator,
                session.GetEventsAfter(ViewerScope.Spectator, 0),
                false,
                state.Seed,
                state.AiNote,
                null,
                null,
                null,
                [],
                null,
                true,
                state.ActiveSeat,
                publicPending.Side,
                BuildTelemetry(session, ViewerScope.Spectator),
                null,
                HostConceptCatalog.StateOf(state.Concepts)), null);
        }

        var viewer = SeatViewer(state.ActiveSeat);
        var view = session.GetView(viewer);
        var events = session.GetEventsAfter(viewer, 0);
        var pending = view.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == view.Battle.PendingUnitId);
        var awaitingHuman = view.Status == AuthoritySessionStatus.Active
            && pending is not null
            && pending.Side == state.ActiveSeat;
        var digest = view.Status == AuthoritySessionStatus.Completed
            ? session.ExportReplayDigest()
            : null;
        var draft = state.DraftId is null
            ? null
            : session.GetActionDraftView(state.ActiveSeat, state.DraftId);
        var candidates = awaitingHuman
            ? session.GetActionCandidates(state.ActiveSeat)
            : Array.Empty<AuthorityActionCandidate>();
        var preview = awaitingHuman && draft is { Depth: > 0 }
            ? session.PreviewActionPlan(
                state.ActiveSeat,
                new ActionPlan { Steps = draft.Steps.ToArray() })
            : null;
        return (new HostStateDto(
            view,
            events,
            awaitingHuman,
            state.Seed,
            state.AiNote,
            digest,
            draft,
            null,
            candidates,
            preview,
            state.HotSeat,
            state.ActiveSeat,
            pending?.Side,
            BuildTelemetry(session, viewer),
            null,
            HostConceptCatalog.StateOf(state.Concepts)), draft?.DraftId);
    }

    private static HostTelemetryDto BuildTelemetry(AuthoritySession session, ViewerScope viewer)
    {
        var report = TelemetryCollector.Collect(session, viewer);
        return new HostTelemetryDto(report.Viewer, report.PublicRevision, report.EventCount, report.RoundCount, report.TickCount, report.ReadySelections, report.ActionStepsExecuted, report.ActionStepsSkipped, report.DamageEvents, report.HealingEvents, report.Deaths, report.Swaps, report.WeaponSwitches, report.WeaponConsumptions, report.OrderActions, report.OrderActionsDelivered, report.AssemblyChanges, report.EventsByKind, report.ActionsByKind, report.OrderOutcomes);
    }

    /// <summary>
    /// While a hot-seat handoff is pending, the previous seat's private replay must not be
    /// exportable through the device; only the public spectator replay is returned.
    /// </summary>
    public static ViewerScope ResolveReplayViewer(HostSessionState state)
    {
        var session = state.Session
            ?? throw new InvalidOperationException("Battle has not started; complete preparation first.");
        var spectator = session.GetView(ViewerScope.Spectator);
        var publicPending = spectator.Battle.Units.FirstOrDefault(
            unit => unit.UnitId == spectator.Battle.PendingUnitId);
        return state.HotSeat && publicPending is not null && publicPending.Side != state.ActiveSeat
            ? ViewerScope.Spectator
            : SeatViewer(state.ActiveSeat);
    }

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;
}
