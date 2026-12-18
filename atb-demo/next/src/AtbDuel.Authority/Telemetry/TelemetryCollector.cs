using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Read-only telemetry derived exclusively from a viewer's already-filtered projection.
/// It never enters kernel/domain state, never mutates the session and carries no rule
/// semantics: it only counts observed events/facts so emergent behavior can be studied
/// as tuning input (R5.4).
/// </summary>
public sealed record TelemetryReport
{
    public required string ApiVersion { get; init; }
    public required ViewerScope Viewer { get; init; }
    public required long PublicRevision { get; init; }
    public required int EventCount { get; init; }
    public required int RoundCount { get; init; }
    public required int TickCount { get; init; }
    public required int ReadySelections { get; init; }
    public required int ActionStepsExecuted { get; init; }
    public required int ActionStepsSkipped { get; init; }
    public required int DamageEvents { get; init; }
    public required int HealingEvents { get; init; }
    public required int Deaths { get; init; }
    public required int Swaps { get; init; }
    public required int WeaponSwitches { get; init; }
    public required int WeaponConsumptions { get; init; }
    public required int OrderActions { get; init; }
    public required int OrderActionsDelivered { get; init; }
    public required int AssemblyChanges { get; init; }
    public required int PublicRevealedWeaponCount { get; init; }
    public required int PeekAuditCount { get; init; }
    public required IReadOnlyDictionary<string, int> EventsByKind { get; init; }
    public required IReadOnlyDictionary<string, int> ActionsByKind { get; init; }
    public required IReadOnlyDictionary<string, int> OrderOutcomes { get; init; }
}

public static class TelemetryCollector
{
    /// <summary>
    /// Observes a session through one viewer scope. Use <see cref="ViewerScope.Spectator"/>
    /// for public-safe metrics; player scopes include only that player's own private facts.
    /// </summary>
    public static TelemetryReport Collect(AuthoritySession session, ViewerScope viewer = ViewerScope.Spectator)
    {
        ArgumentNullException.ThrowIfNull(session);
        var view = session.GetView(viewer);
        var events = session.GetEventsAfter(viewer, 0);
        var eventsByKind = events
            .GroupBy(e => e.Kind.ToString(), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var actionEvents = events.Where(e => e.Kind == ProjectedEventKind.ActionStepExecuted).ToArray();
        var actionsByKind = actionEvents
            .Where(e => !string.IsNullOrWhiteSpace(e.ActionId))
            .GroupBy(e => e.ActionId!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);


        var orderOutcomes = events
            .Where(e => e.Kind == ProjectedEventKind.OrderActionResolved && !string.IsNullOrWhiteSpace(e.Outcome))
            .GroupBy(e => e.Outcome!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        return new TelemetryReport
        {
            ApiVersion = AtbDuelApi.Version,
            Viewer = viewer,
            PublicRevision = view.Battle.Revision,
            EventCount = events.Count,
            RoundCount = Count(events, ProjectedEventKind.RoundStarted),
            TickCount = Count(events, ProjectedEventKind.TickAdvanced),
            ReadySelections = Count(events, ProjectedEventKind.ReadySelected),
            ActionStepsExecuted = actionEvents.Length,
            ActionStepsSkipped = Count(events, ProjectedEventKind.ActionSkipped),
            DamageEvents = Count(events, ProjectedEventKind.DamageDealt),
            HealingEvents = Count(events, ProjectedEventKind.Healed),
            Deaths = Count(events, ProjectedEventKind.UnitDied),
            Swaps = Count(events, ProjectedEventKind.UnitsSwapped),
            WeaponSwitches = Count(events, ProjectedEventKind.WeaponSwitched),
            WeaponConsumptions = Count(events, ProjectedEventKind.WeaponConsumed),
            OrderActions = Count(events, ProjectedEventKind.OrderActionResolved),
            OrderActionsDelivered = events.Count(e =>
                e.Kind == ProjectedEventKind.OrderActionResolved
                && string.Equals(e.Outcome, "Delivered", StringComparison.Ordinal)),
            AssemblyChanges = Count(events, ProjectedEventKind.AssemblyChanged),
            PublicRevealedWeaponCount = view.Battle.Units.Sum(u => u.RevealedWeaponIds.Count),
            PeekAuditCount = session.PeekAudit.Count,
            EventsByKind = eventsByKind,
            ActionsByKind = actionsByKind,
            OrderOutcomes = orderOutcomes,
        };
    }

    private static int Count(IReadOnlyList<ProjectedEvent> events, ProjectedEventKind kind)
    {
        var count = 0;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Kind == kind)
            {
                count++;
            }
        }

        return count;
    }
}
