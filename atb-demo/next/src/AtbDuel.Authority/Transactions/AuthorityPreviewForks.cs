using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Sole owner of private post-transfer domain forks created during kernel preview/gate
/// simulations. Candidate reads and order previews resolve through <see cref="ActiveDomains"/>;
/// every simulation opens and closes its fork set so preview worlds never outlive one query.
/// </summary>
internal sealed class AuthorityPreviewForks
{
    private readonly AuthorityDomainStore _store;
    private readonly IReadOnlyDictionary<string, SkillDefinition> _skills;
    private readonly IReadOnlyDictionary<SkillInstanceId, SkillInstance> _skillInstances;
    private Dictionary<UnitId, CharacterDomain>? _previewDomains;

    public AuthorityPreviewForks(
        AuthorityDomainStore store,
        IReadOnlyDictionary<string, SkillDefinition> skills,
        IReadOnlyDictionary<SkillInstanceId, SkillInstance> skillInstances)
    {
        _store = store;
        _skills = skills;
        _skillInstances = skillInstances;
    }

    /// <summary>
    /// The domain set that preview/candidate reads must use: private post-transfer forks when
    /// a preview simulation is in progress, otherwise the confirmed active domains.
    /// </summary>
    public IReadOnlyDictionary<UnitId, CharacterDomain> ActiveDomains
        => _previewDomains ?? _store.ActiveDomains;

    /// <summary>Starts one kernel preview/gate simulation; no preview world survives it.</summary>
    public void BeginSimulation() => DisposePreviewDomains();

    public void EndSimulation() => DisposePreviewDomains();

    /// <summary>
    /// Gate/preview twin of <see cref="OnPrepSwapResolved"/>. It runs on private forks of
    /// the active domains so a later order step is checked against the post-transfer world
    /// without touching the confirmed domains or the real submission transaction.
    /// </summary>
    public bool OnPrepSwapPreview(UnitId actor, UnitId target)
    {
        if (!_store.ActiveDomains.ContainsKey(actor) || !_store.ActiveDomains.ContainsKey(target))
        {
            return true;
        }

        if (_previewDomains is null)
        {
            var forks = new Dictionary<UnitId, CharacterDomain>();
            try
            {
                foreach (var pair in _store.ActiveDomains.OrderBy(p => p.Key))
                {
                    forks[pair.Key] = pair.Value.CreatePreviewFork();
                }
            }
            catch
            {
                DisposeForks(forks);
                throw;
            }

            _previewDomains = forks;
        }

        var outcome = _previewDomains[actor].TransferResourcesTo(_previewDomains[target]);
        return outcome != ResourceTransferAttempt.Faulted;
    }

    /// <summary>
    /// The legal Kernel swap has already happened in the staged state. The attached event
    /// runs immediately on the same isolated domains, so a following order step in this
    /// plan sees the post-transfer resources. NotEligible leaves a pure swap. Fault keeps
    /// the completed swap/partial transfer and stops later steps; Authority then adopts
    /// those staged worlds and enters its existing non-recoverable Faulted terminal.
    /// </summary>
    public bool OnPrepSwapResolved(UnitId actor, UnitId target, int causeEventId)
    {
        DisposePreviewDomains();
        if (!_store.ActiveDomains.TryGetValue(actor, out var source)
            || !_store.ActiveDomains.TryGetValue(target, out var destination))
        {
            return true;
        }

        var outcome = source.TransferResourcesTo(destination, causeEventId);
        return outcome != ResourceTransferAttempt.Faulted;
    }

    public OrderActionPreview PreviewOrder(OrderActionRequest request)
    {
        var domains = ActiveDomains;
        var domain = domains.TryGetValue(request.Actor, out var candidate) ? candidate : null;
        if (domain is null)
        {
            return new OrderActionPreview(AtbDuel.Kernel.OrderActionReadiness.NotFound, 0, 0);
        }

        var result = domain.PreviewOrderAction(new ModuleInstanceId(request.OrderId), request.ReadoutVersion);
        var preview = new OrderActionPreview(
            AuthoritySkillCatalog.MapReadiness(result.Readiness),
            result.TotalJars,
            result.PlannerCost);
        return result.Readiness == AtbDuel.Characters.OrderActionReadiness.Feasible
            ? preview with { Skill = AuthoritySkillCatalog.ResolveOrderSkill(
                _skills, _skillInstances, domain, request.OrderId, request.SkillInstanceId, request.SkillOrderInstanceId) }
            : preview;
    }

    public void Dispose() => DisposePreviewDomains();

    private void DisposePreviewDomains()
    {
        var domains = _previewDomains;
        _previewDomains = null;
        if (domains is not null)
        {
            DisposeForks(domains);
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
                // A preview fork is abandoned; cleanup cannot change the reported outcome.
            }
        }
    }
}
