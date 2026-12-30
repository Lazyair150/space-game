namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    /// <summary>
    /// 创建隔离的事务分叉。分叉拥有独立的后端与策略状态；
    /// 所有影响运行时的字段和模块个体都会被复制，确保已提交分支与废弃分支
    /// 互不可见。
    /// </summary>
    public CharacterDomain CreateFork() => CreateForkCore(preview: false);

    /// <summary>创建临时预览分叉，不消耗后端缓存的事务备用实例。</summary>
    public CharacterDomain CreatePreviewFork() => CreateForkCore(preview: true);

    private CharacterDomain CreateForkCore(bool preview)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_backend is not IForkableCharacterDomainBackend forkableBackend)
        {
            throw new InvalidOperationException(
                $"Backend '{_backend.BackendId}' does not support transactional forks.");
        }

        if (_lifecycle is not IForkableOrderLifecyclePolicy forkableLifecycle)
        {
            throw new InvalidOperationException(
                $"Order lifecycle policy '{_lifecycle.GetType().Name}' does not support transactional forks.");
        }

        var lifecycle = forkableLifecycle.CreateFork();
        var backend = preview && forkableBackend is IPreviewForkableCharacterDomainBackend previewForkable
            ? previewForkable.CreatePreviewFork()
            : forkableBackend.CreateFork();
        try
        {
            var fork = new CharacterDomain(_setup, backend, lifecycle)
            {
                _nextModuleValue = _nextModuleValue,
                _changeSequence = _changeSequence,
                _eventSequence = _eventSequence,
                _assemblyVersion = _assemblyVersion,
                _lastWorldTick = _lastWorldTick,
                _frozen = _frozen,
                _frozenReason = _frozenReason,
                _configurationLocked = _configurationLocked,
                _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(_readouts),
            };
            foreach (var module in _modules)
            {
                fork._modules.Add(CloneModule(module));
            }

            fork._changes.AddRange(_changes);
            fork._events.AddRange(_events);
            return fork;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 将分叉状态原子地安装到当前根资源域。既有模块个体保留其
    /// 对象身份（调用方可能仍持有其引用）；其可变运行时字段和
    /// 后端会替换为分叉状态。分叉本身随后变为惰性外壳，只能通过
    /// <see cref="Dispose"/> 释放；其后端此时已由当前根资源域接管。
    /// </summary>
    public void AdoptFork(CharacterDomain fork)
    {
        ArgumentNullException.ThrowIfNull(fork);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectDisposedException.ThrowIf(fork._disposed, fork);
        if (!ReferenceEquals(_setup, fork._setup))
        {
            throw new InvalidOperationException("A fork can only be adopted by its originating domain.");
        }

        var liveById = _modules.ToDictionary(m => m.Id);
        foreach (var donor in fork._modules)
        {
            if (liveById.TryGetValue(donor.Id, out var live) && live.GetType() != donor.GetType())
            {
                throw new InvalidOperationException($"Fork module {donor.Id.Value} changed kind.");
            }
        }

        var adopted = new List<ModuleInstance>(fork._modules.Count);
        foreach (var donor in fork._modules)
        {
            if (!liveById.TryGetValue(donor.Id, out var live))
            {
                adopted.Add(donor);
                continue;
            }

            CopyModuleState(live, donor);
            adopted.Add(live);
        }

        _modules.Clear();
        _modules.AddRange(adopted);
        _changes.Clear();
        _changes.AddRange(fork._changes);
        _events.Clear();
        _events.AddRange(fork._events);
        _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(fork._readouts);
        _nextModuleValue = fork._nextModuleValue;
        _changeSequence = fork._changeSequence;
        _eventSequence = fork._eventSequence;
        _assemblyVersion = fork._assemblyVersion;
        _lastWorldTick = fork._lastWorldTick;
        _frozen = fork._frozen;
        _frozenReason = fork._frozenReason;
        _configurationLocked = fork._configurationLocked;

        var discarded = _backend;
        _backend = fork._backend;
        _lifecycle = fork._lifecycle;
        fork._disposed = true;
        var retained = discarded is IForkableCharacterDomainBackend forkable
            && forkable.RetainAfterFork(_backend);
        if (retained)
        {
            return;
        }

        try
        {
            discarded.Dispose();
        }
        catch
        {
            // 提交已经通过托管状态的原子交换完成；被丢弃后端的清理错误
            // 不得反过来将已成功提交的事务报告为失败。
        }
    }

    private static ModuleInstance CloneModule(ModuleInstance module) => module switch
    {
        ProducerModuleInstance producer => new ProducerModuleInstance(producer.Id, producer.Definition)
        {
            Installed = producer.Installed,
            Enabled = producer.Enabled,
            ElapsedTicks = producer.ElapsedTicks,
            Buffered = producer.Buffered,
            RuntimeBlockReason = producer.RuntimeBlockReason,
        },
        WorkbenchModuleInstance workbench => new WorkbenchModuleInstance(workbench.Id, workbench.Definition)
        {
            Installed = workbench.Installed,
            Enabled = workbench.Enabled,
            Handle = workbench.Handle,
            RuntimeBlockReason = workbench.RuntimeBlockReason,
        },
        OrderModuleInstance order => new OrderModuleInstance(order.Id, order.Definition)
        {
            Installed = order.Installed,
            Enabled = order.Enabled,
        },
        _ => throw new InvalidOperationException($"Unknown module instance type '{module.GetType().Name}'."),
    };

    private static void CopyModuleState(ModuleInstance target, ModuleInstance source)
    {
        target.Installed = source.Installed;
        target.Enabled = source.Enabled;
        if (target is ProducerModuleInstance targetProducer && source is ProducerModuleInstance sourceProducer)
        {
            targetProducer.ElapsedTicks = sourceProducer.ElapsedTicks;
            targetProducer.Buffered = sourceProducer.Buffered;
            targetProducer.RuntimeBlockReason = sourceProducer.RuntimeBlockReason;
        }
        else if (target is WorkbenchModuleInstance targetWorkbench && source is WorkbenchModuleInstance sourceWorkbench)
        {
            targetWorkbench.Handle = sourceWorkbench.Handle;
            targetWorkbench.RuntimeBlockReason = sourceWorkbench.RuntimeBlockReason;
        }
    }
}
