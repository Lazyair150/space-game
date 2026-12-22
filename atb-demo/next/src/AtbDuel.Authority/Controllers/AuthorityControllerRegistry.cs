using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// Owns seat-to-controller bindings and the audited opponent-peek log. Controllers are
/// external decision drivers, not confirmed game state: bindings are never replayed into a
/// draft branch, but peeks are audited against the live public revision.
/// </summary>
internal sealed class AuthorityControllerRegistry
{
    private readonly Dictionary<PlayerSide, ControllerBinding> _controllers = [];
    private readonly List<ControllerPeekRecord> _peekAudit = [];
    private long _peekAuditSequence;

    public IReadOnlyList<ControllerPeekRecord> PeekAudit => _peekAudit.ToArray();

    public IReadOnlyCollection<PlayerSide> BoundSeats => _controllers.Keys;

    public ControllerBinding? GetBinding(PlayerSide seat)
        => _controllers.TryGetValue(seat, out var binding) ? binding : null;

    public bool IsBound(PlayerSide seat) => _controllers.ContainsKey(seat);

    public void Bind(PlayerSide seat, IPlayerController controller, bool allowPeek)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (_controllers.ContainsKey(seat))
        {
            throw new InvalidOperationException($"Seat {seat} already has a bound controller.");
        }

        _controllers[seat] = new ControllerBinding(seat, controller, allowPeek);
    }

    public void Rebind(PlayerSide seat, IPlayerController controller, bool allowPeek)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controllers[seat] = new ControllerBinding(seat, controller, allowPeek);
    }

    /// <summary>
    /// Builds the legal decision context for one seat, recording an audited peek when the
    /// binding explicitly allows it. The caller owns submitting the resulting intent through
    /// the single public intent path.
    /// </summary>
    public (ControllerBinding Binding, ControllerDecisionContext Context) BeginInvocation(
        PlayerSide seat,
        Func<ViewerScope, PlayerView> buildView,
        long publicRevision)
    {
        if (!_controllers.TryGetValue(seat, out var binding))
        {
            throw new InvalidOperationException($"No controller bound for seat {seat}.");
        }

        var projection = buildView(SeatViewer(seat));
        PlayerView? peek = null;
        long auditSequence = 0;
        if (binding.AllowPeek)
        {
            var opponent = seat == PlayerSide.Player0 ? PlayerSide.Player1 : PlayerSide.Player0;
            peek = buildView(SeatViewer(opponent));
            auditSequence = ++_peekAuditSequence;
            _peekAudit.Add(new ControllerPeekRecord(auditSequence, seat, binding.Controller.ControllerId, publicRevision));
        }

        return (binding, new ControllerDecisionContext(seat, projection, peek, auditSequence));
    }

    private static ViewerScope SeatViewer(PlayerSide seat)
        => seat == PlayerSide.Player0 ? ViewerScope.Player0 : ViewerScope.Player1;
}
