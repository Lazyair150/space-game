using System.Collections.ObjectModel;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Core.Solving;

/// <summary>
/// Owns the per-Execution observation stream; World resource state and World Commit facts remain owned by World.
/// </summary>
internal sealed class ExecutionEventStream
{
    private readonly World _world;
    private readonly List<ExecutionEvent> _events = [];
    private readonly ReadOnlyCollection<ExecutionEvent> _eventsView;
    private readonly List<Exception> _observerErrors = [];
    private readonly ReadOnlyCollection<Exception> _observerErrorsView;
    private readonly Action<ExecutionEvent>? _onEvent;
    private bool _notifying;

    internal ExecutionEventStream(World world, Action<ExecutionEvent>? onEvent)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _onEvent = onEvent;
        _eventsView = _events.AsReadOnly();
        _observerErrorsView = _observerErrors.AsReadOnly();
    }

    internal IReadOnlyList<ExecutionEvent> Events => _eventsView;
    internal IReadOnlyList<Exception> ObserverErrors => _observerErrorsView;
    internal int Count => _events.Count;
    internal bool IsNotifying => _notifying;

    internal ExecutionEvent Publish(ExecutionEvent executionEvent, int? executionId, int stageIndex,
        int nextAction, IReadOnlyList<ModelAction> actions)
    {
        var actionIndex = Math.Min(nextAction, actions.Count);
        var enriched = executionEvent with
        {
            Sequence = _events.Count + 1,
            SchemaVersion = 10,
            ExecutionId = executionId,
            StageIndex = stageIndex,
            Jars = executionEvent.Jars is null ? null : Array.AsReadOnly(executionEvent.Jars.ToArray()),
            JarMoves = executionEvent.JarMoves is null ? null : Array.AsReadOnly(executionEvent.JarMoves.ToArray()),
            JarChanges = executionEvent.JarChanges is null ? null : Array.AsReadOnly(executionEvent.JarChanges.ToArray()),
            LiquidReservationChanges = executionEvent.LiquidReservationChanges is null ? null : Array.AsReadOnly(executionEvent.LiquidReservationChanges.ToArray()),
            JarLockChanges = executionEvent.JarLockChanges is null ? null : Array.AsReadOnly(executionEvent.JarLockChanges.ToArray()),
            QueueCancellationChanges = executionEvent.QueueCancellationChanges is null ? null : Array.AsReadOnly(executionEvent.QueueCancellationChanges.ToArray()),
            StepChecks = executionEvent.StepChecks is null ? null : Array.AsReadOnly(executionEvent.StepChecks.ToArray()),
            ActionIndex = actionIndex,
            ActionCount = actions.Count,
            ActionDescription = actionIndex < actions.Count ? actions[actionIndex].Describe() : "完成",
        };

        _events.Add(enriched);
        _notifying = true;
        _world.EnterObserver();
        try { _onEvent?.Invoke(enriched); }
        catch (Exception exception) { _observerErrors.Add(exception); }
        finally
        {
            _world.ExitObserver();
            _notifying = false;
        }

        return enriched;
    }
}
