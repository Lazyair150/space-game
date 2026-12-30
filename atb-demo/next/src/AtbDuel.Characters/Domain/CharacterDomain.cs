namespace AtbDuel.Characters;

/// <summary>
/// 角色资源域负责持有私有内嵌世界端口、模块个体、装配
/// 记录与版本、生产运行时、派生订单读数，以及单个单位的内部历史。
/// 它不处理 ATB 回合、战场格、生命值、行动锁或回合时序。
/// 所有变更均具有确定性，并在状态、版本和事件发生变化前完成校验。
/// </summary>
public sealed partial class CharacterDomain : IDisposable
{
    private readonly CharacterDomainSetup _setup;
    private ICharacterDomainBackend _backend;
    private IOrderLifecyclePolicy _lifecycle;
    private readonly List<ModuleInstance> _modules = [];
    private readonly List<AssemblyChangeRecord> _changes = [];
    private readonly List<DomainEvent> _events = [];
    private readonly IReadOnlyList<ModuleInstance> _moduleView;
    private readonly IReadOnlyList<AssemblyChangeRecord> _changeView;
    private readonly IReadOnlyList<DomainEvent> _eventView;
    private Dictionary<ModuleInstanceId, OrderMonitorReadout> _readouts = [];
    private int _nextModuleValue = 1;
    private int _changeSequence;
    private int _eventSequence;
    private int _assemblyVersion = 1;
    private int _lastWorldTick;
    private bool _frozen;
    private string? _frozenReason;
    private bool _configurationLocked;
    private bool _disposed;

    private CharacterDomain(
        CharacterDomainSetup setup,
        ICharacterDomainBackend backend,
        IOrderLifecyclePolicy lifecycle)
    {
        _setup = setup;
        _backend = backend;
        _lifecycle = lifecycle;
        _moduleView = _modules.AsReadOnly();
        _changeView = _changes.AsReadOnly();
        _eventView = _events.AsReadOnly();
    }

    public CharacterDomainId Id => _setup.Id;

    public RoleCoreDefinition Role => _setup.Role;

    public ShapeCatalog Shapes => _setup.Shapes;

    public int AssemblyVersion => _assemblyVersion;

    public int LastWorldTick => _lastWorldTick;

    public bool IsFrozen => _frozen;

    public string? FrozenReason => _frozenReason;

    /// <summary>
    /// Authority 接受开战后，配置即被冻结。这与生命周期
    /// <see cref="IsFrozen"/> 是两个独立状态：生产与订单行动仍会在配置锁定后
    /// 继续运行，直到单位死亡或故障使整个资源域冻结。
    /// </summary>
    public bool IsConfigurationLocked => _configurationLocked;

    public bool IsWorldFaulted => _backend.CaptureResource().Faulted;

    public string BackendId => _backend.BackendId;

    public IReadOnlyList<ModuleInstance> Modules => _moduleView;

    public IReadOnlyList<AssemblyChangeRecord> AssemblyChanges => _changeView;

    public IReadOnlyList<DomainEvent> Events => _eventView;

    public IReadOnlyList<OrderMonitorReadout> Readouts =>
        _readouts.Values.OrderBy(r => r.ModuleId.Value).ToArray();

    public OrderMonitorReadout? FindReadout(ModuleInstanceId moduleId) =>
        _readouts.TryGetValue(moduleId, out var readout) ? readout : null;

    /// <summary>
    /// 返回当前资源域中可执行订单模块的定义；如果资源域已冻结、
    /// 模块不存在、未安装/未启用，或
    /// 生命周期策略拒绝执行，则返回 null。此方法为纯查询：调用方可据此解析内容绑定，
    /// 无需访问其他资源域或全局技能表。
    /// </summary>
    public OrderModuleDefinition? FindExecutableOrderDefinition(ModuleInstanceId moduleId)
    {
        if (_frozen ||
            FindModule(moduleId) is not OrderModuleInstance order ||
            !order.Installed ||
            !order.Enabled ||
            !_lifecycle.CanExecute(order))
        {
            return null;
        }

        return order.Definition;
    }

    public static CharacterDomain Create(
        CharacterDomainSetup setup,
        ICharacterDomainBackendFactory factory,
        IOrderLifecyclePolicy? lifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(factory);
        // Freeze the complete configuration graph before validation and before handing
        // it to an injected backend factory. Factories/backends may retain the spec for
        // later fork reconstruction, so they must never receive caller-owned collections.
        var frozenSetup = FreezeSetup(setup);
        ValidateSetup(frozenSetup);
        var backend = factory.Create(new CharacterDomainBackendSpec(frozenSetup.Shapes, frozenSetup))
                      ?? throw new InvalidOperationException("Backend factory returned null.");
        return new CharacterDomain(frozenSetup, backend, lifecycle ?? StatelessOrderLifecyclePolicy.Instance);
    }
    public ResourceView CaptureResource() => _backend.CaptureResource();

    /// <summary>
    /// 当后端支持时，返回拥有者可见的完整中立快照。
    /// 该方法不会改变通用测试后端所使用的既有聚合 <see cref="CaptureResource"/> 契约。
    /// </summary>
    public ResourceWorldDetailsView? CaptureResourceDetails()
        => (_backend as ICharacterDomainDetailSource)?.CaptureResourceDetails();
    private ModuleInstance? FindModule(ModuleInstanceId moduleId) =>
        _modules.FirstOrDefault(m => m.Id == moduleId);

    private ModuleInstanceId NextModuleId() => new(_nextModuleValue++);

    /// <summary>记录一个领域事件；如果提供了内核事件 ID，则同时关联其起因事件。</summary>
    private void AddEvent(DomainEvent domainEvent, int? causeEventId)
        => _events.Add(causeEventId is int cause ? domainEvent with { CauseEventId = cause } : domainEvent);

    private int NextEventSequence() => ++_eventSequence;
}
