using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Sole owner of the confirmed character domains, their transactional forks and the cumulative
/// world tick. KernelMatch clones its own state per command; this store extends the same
/// commit/abort boundary over every embedded character domain so no other component holds a
/// mutable domain reference across a command.
/// </summary>
internal sealed class AuthorityDomainStore : IDisposable
{
    private readonly Dictionary<UnitId, CharacterDomain> _domains = [];
    private Dictionary<UnitId, CharacterDomain>? _stagedDomains;
    private int _globalTick;
    private int _stagedGlobalTick;

    /// <summary>Domains against which the currently executing command runs (transaction branch or root).</summary>
    public IReadOnlyDictionary<UnitId, CharacterDomain> ActiveDomains => _stagedDomains ?? _domains;

    public IReadOnlyDictionary<UnitId, CharacterDomain> ConfirmedDomains => _domains;

    public IEnumerable<KeyValuePair<UnitId, CharacterDomain>> ConfirmedDomainsInOrder
        => _domains.OrderBy(p => p.Key);

    public int GlobalTick => _globalTick;

    public bool HasStagedTransaction => _stagedDomains is not null;

    public bool IsWorldFaulted => _domains.Values.Any(domain => domain.IsWorldFaulted);

    public void Add(UnitId id, CharacterDomain domain) => _domains.Add(id, domain);

    /// <summary>
    /// Resolves the active domain for a unit. Units whose role has no resource system simply
    /// have no domain entry; callers must treat absence as a legal state, not an error.
    /// </summary>
    public bool TryGetDomain(int unitId, out CharacterDomain domain)
    {
        if (ActiveDomains.TryGetValue(new UnitId(unitId), out var found))
        {
            domain = found;
            return true;
        }

        domain = null!;
        return false;
    }

    public CharacterDomain DomainOf(int unitId)
    {
        if (!ActiveDomains.TryGetValue(new UnitId(unitId), out var domain))
        {
            throw new ArgumentOutOfRangeException(nameof(unitId), "Unknown unit id or unit has no character domain: " + unitId);
        }

        return domain;
    }

    /// <summary>
    /// Starts an isolated character-domain branch for one command. Nested commands are not
    /// allowed. If any fork fails, all already-created forks are disposed before rethrowing.
    /// </summary>
    public void BeginTransaction()
    {
        if (_stagedDomains is not null)
        {
            throw new InvalidOperationException("A character-domain transaction is already active.");
        }

        var staged = new Dictionary<UnitId, CharacterDomain>();
        try
        {
            foreach (var pair in ConfirmedDomainsInOrder)
            {
                staged[pair.Key] = pair.Value.CreateFork();
            }

            _stagedGlobalTick = _globalTick;
            _stagedDomains = staged;
        }
        catch
        {
            DisposeForks(staged);
            throw;
        }
    }

    public void CommitTransaction()
    {
        var staged = _stagedDomains
            ?? throw new InvalidOperationException("No character-domain transaction is active.");

        // Validate the complete branch before touching any root. AdoptFork swaps managed state
        // in place, so discovering a missing/mismatched fork mid-loop would leave a partial
        // commit that no rollback can undo.
        if (staged.Count != _domains.Count || staged.Values.Any(fork => fork is null))
        {
            throw new InvalidOperationException("Character-domain transaction has an incomplete fork set.");
        }

        foreach (var pair in ConfirmedDomainsInOrder)
        {
            if (!staged.TryGetValue(pair.Key, out var fork))
            {
                throw new InvalidOperationException($"Character-domain transaction is missing fork for unit {pair.Key.Value}.");
            }

            pair.Value.AdoptFork(fork);
        }

        _globalTick = _stagedGlobalTick;
        _stagedDomains = null;
    }

    public void AbortTransaction()
    {
        var staged = _stagedDomains;
        _stagedDomains = null;
        if (staged is not null)
        {
            DisposeForks(staged);
        }
    }

    /// <summary>
    /// Kernel WorldTick is round-relative and resets when a round settles. Character-domain
    /// production/refresh requires a monotonic world timeline, so the cumulative global tick
    /// advances here inside the same transaction boundary as the domain forks.
    /// </summary>
    public void OnKernelTickEnded(MatchState state, int? causeEventId, Func<UnitId, bool> isDead)
    {
        var globalTick = _stagedDomains is null ? _globalTick + 1 : _stagedGlobalTick + 1;
        if (_stagedDomains is null)
        {
            _globalTick = globalTick;
        }
        else
        {
            _stagedGlobalTick = globalTick;
        }

        foreach (var pair in ActiveDomains.OrderBy(p => p.Key))
        {
            var domain = pair.Value;
            if (domain.IsFrozen)
            {
                continue;
            }

            if (state.Battle.Find(pair.Key) is null || isDead(pair.Key))
            {
                domain.Freeze("unit-died", causeEventId);
                continue;
            }

            domain.OnWorldTickEnd(globalTick, causeEventId);
        }
    }

    /// <summary>
    /// Lifecycle freeze caused by a committed death cites the UnitDied kernel event of the
    /// batch being projected; failures/setup-rooted freezes stay root-caused without an event.
    /// </summary>
    public void SyncLifecycle(
        MatchState state,
        IReadOnlyList<LoggedKernelEvent> pendingEvents,
        Func<UnitId, bool> isDead)
    {
        foreach (var pair in ConfirmedDomainsInOrder)
        {
            if (pair.Value.IsFrozen)
            {
                continue;
            }

            var unit = state.Battle.Find(pair.Key);
            if (unit is null || isDead(pair.Key))
            {
                var diedEventId = pendingEvents
                    .Where(entry => entry.Event is UnitDied died && died.Unit == pair.Key)
                    .Select(entry => (int?)entry.Sequence)
                    .LastOrDefault();
                pair.Value.Freeze("unit-died", diedEventId);
            }
        }
    }

    public void Dispose()
    {
        AbortTransaction();
        foreach (var domain in ConfirmedDomainsInOrder)
        {
            domain.Value.Dispose();
        }
    }

    private static void DisposeForks(Dictionary<UnitId, CharacterDomain> forks)
    {
        foreach (var domain in forks.Values)
        {
            try
            {
                domain.Dispose();
            }
            catch
            {
                // The transaction is already abandoned; cleanup cannot revive or mask its cause.
            }
        }
    }
}
