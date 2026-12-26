using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Owns host-level configuration and admin commands (module creation, install/enable/disable
/// and AdminKill). Every mutation goes through the character domain and the single kernel
/// command channel, then records its deterministic replay operation; hidden configuration
/// changes never advance the public revision or emit public events.
/// </summary>
internal sealed class AuthorityConfiguration
{
    private readonly AuthorityDomainStore _domains;
    private readonly KernelMatch _match;
    private readonly AuthorityIntentLedger _intents;
    private readonly Action _invalidateDraft;
    private readonly Action _ensureNotClosed;
    private readonly Action _syncLifecycle;
    private readonly Action _onPublicCommandAccepted;
    private readonly Action _projectNewEvents;
    private readonly Func<AuthoritySessionStatus> _status;
    private readonly Func<long> _publicRevision;

    public AuthorityConfiguration(
        AuthorityDomainStore domains,
        KernelMatch match,
        AuthorityIntentLedger intents,
        Action invalidateDraft,
        Action ensureNotClosed,
        Action syncLifecycle,
        Action onPublicCommandAccepted,
        Action projectNewEvents,
        Func<AuthoritySessionStatus> status,
        Func<long> publicRevision)
    {
        _domains = domains;
        _match = match;
        _intents = intents;
        _invalidateDraft = invalidateDraft;
        _ensureNotClosed = ensureNotClosed;
        _syncLifecycle = syncLifecycle;
        _onPublicCommandAccepted = onPublicCommandAccepted;
        _projectNewEvents = projectNewEvents;
        _status = status;
        _publicRevision = publicRevision;
    }

    public ProducerModuleInstance CreateProducer(int unitId, ProducerModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateProducer(definition));
        _intents.RecordReplay(session => session.CreateProducer(unitId, definition));
        _invalidateDraft();
        return module;
    }

    public WorkbenchModuleInstance CreateWorkbench(int unitId, WorkbenchModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateWorkbench(definition));
        _intents.RecordReplay(session => session.CreateWorkbench(unitId, definition));
        _invalidateDraft();
        return module;
    }

    public OrderModuleInstance CreateOrder(int unitId, OrderModuleDefinition definition)
    {
        var module = CreateModule(unitId, domain => domain.CreateOrder(definition));
        _intents.RecordReplay(session => session.CreateOrder(unitId, definition));
        _invalidateDraft();
        return module;
    }

    public AuthorityChangeResult InstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => ApplyAssemblyChange(unitId, trigger, d => d.Install(new ModuleInstanceId(moduleId)),
            session => RequireAssemblyReplay(session.InstallModule(unitId, moduleId, trigger)));

    public AuthorityChangeResult UninstallModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => ApplyAssemblyChange(unitId, trigger, d => d.Uninstall(new ModuleInstanceId(moduleId)),
            session => RequireAssemblyReplay(session.UninstallModule(unitId, moduleId, trigger)));

    public AuthorityChangeResult EnableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => ApplyAssemblyChange(unitId, trigger, d => d.Enable(new ModuleInstanceId(moduleId)),
            session => RequireAssemblyReplay(session.EnableModule(unitId, moduleId, trigger)));

    public AuthorityChangeResult DisableModule(
        int unitId,
        int moduleId,
        AuthorityAssemblyTrigger trigger = AuthorityAssemblyTrigger.ExternalCommand)
        => ApplyAssemblyChange(unitId, trigger, d => d.Disable(new ModuleInstanceId(moduleId)),
            session => RequireAssemblyReplay(session.DisableModule(unitId, moduleId, trigger)));

    /// <summary>Admin/test-only kill path; still goes through an authoritative kernel command and projection.</summary>
    public bool AdminKill(int unitId)
    {
        var status = _status();
        if (status is AuthoritySessionStatus.Closed or AuthoritySessionStatus.Paused or AuthoritySessionStatus.Faulted)
        {
            return false;
        }

        if (!_match.Kill(new UnitId(unitId)))
        {
            return false;
        }

        _syncLifecycle();
        _onPublicCommandAccepted();
        _intents.RecordReplay(session =>
        {
            if (!session.AdminKill(unitId))
            {
                throw new InvalidOperationException($"Accepted AdminKill({unitId}) was rejected during draft replay.");
            }
        });
        return true;
    }

    private T CreateModule<T>(int unitId, Func<CharacterDomain, T> create)
    {
        _ensureNotClosed();
        var status = _status();
        if (status == AuthoritySessionStatus.Paused)
        {
            throw new InvalidOperationException("Session is paused; module creation is not allowed.");
        }

        if (status != AuthoritySessionStatus.Setup)
        {
            throw new InvalidOperationException("Configuration is locked after battle start.");
        }

        if (!_domains.TryGetDomain(unitId, out var domain))
        {
            throw new InvalidOperationException(
                $"Unit {unitId} has no character domain; resource modules cannot be created for a role without a resource system.");
        }

        if (domain.IsFrozen)
        {
            throw new InvalidOperationException("Character domain is frozen.");
        }

        if (domain.IsConfigurationLocked)
        {
            throw new InvalidOperationException("Configuration is locked after battle start.");
        }

        return create(domain);
    }

    private AuthorityChangeResult ApplyAssemblyChange(
        int unitId,
        AuthorityAssemblyTrigger trigger,
        Func<CharacterDomain, AssemblyChangeResult> change,
        Action<AuthoritySession> replay)
    {
        if (!_domains.TryGetDomain(unitId, out var domain))
        {
            // A unit without a resource system cannot hold modules: configuration of absence is a
            // rejected change, never a crash.
            return new AuthorityChangeResult(false, "NoCharacterDomain", 0, _publicRevision());
        }

        var status = _status();
        if (status == AuthoritySessionStatus.Closed)
        {
            return new AuthorityChangeResult(false, nameof(AuthoritySessionStatus.Closed), domain.AssemblyVersion, _publicRevision());
        }

        if (status == AuthoritySessionStatus.Paused)
        {
            return new AuthorityChangeResult(false, nameof(AuthoritySessionStatus.Paused), domain.AssemblyVersion, _publicRevision());
        }

        if (status != AuthoritySessionStatus.Setup || domain.IsConfigurationLocked)
        {
            return new AuthorityChangeResult(false, "ConfigurationLocked", domain.AssemblyVersion, _publicRevision());
        }

        var result = change(domain);
        if (!result.Accepted)
        {
            return new AuthorityChangeResult(false, result.Reject?.ToString(), result.AssemblyVersion, _publicRevision());
        }

        if (!_match.CommitAssemblyChange(new UnitId(unitId), MapTrigger(trigger)))
        {
            throw new InvalidOperationException($"Kernel assembly commit rejected for unit {unitId}.");
        }

        // Hidden/default-private configuration change: no public revision increment, no public events.
        _projectNewEvents();
        _intents.RecordReplay(replay);
        _invalidateDraft();
        return new AuthorityChangeResult(true, null, result.AssemblyVersion, _publicRevision());
    }

    private static void RequireAssemblyReplay(AuthorityChangeResult result)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException(
                $"Accepted assembly change was rejected during draft replay ({result.RejectCode}).");
        }
    }

    private static AssemblyChangeTrigger MapTrigger(AuthorityAssemblyTrigger trigger) => trigger switch
    {
        AuthorityAssemblyTrigger.ExternalCommand => AssemblyChangeTrigger.ExternalCommand,
        AuthorityAssemblyTrigger.ActionEffect => AssemblyChangeTrigger.ActionEffect,
        AuthorityAssemblyTrigger.PhaseEvent => AssemblyChangeTrigger.PhaseEvent,
        _ => throw new ArgumentOutOfRangeException(nameof(trigger)),
    };
}
