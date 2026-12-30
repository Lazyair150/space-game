namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    public ProducerModuleInstance CreateProducer(ProducerModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new ProducerModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public WorkbenchModuleInstance CreateWorkbench(WorkbenchModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new WorkbenchModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public OrderModuleInstance CreateOrder(OrderModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new OrderModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }
    /// <summary>装配变更（配置事实）：安装已创建的模块个体。</summary>
    public AssemblyChangeResult Install(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleAlreadyInstalled, _assemblyVersion);

        BackendModuleHandle? handle = null;
        string? workbenchRuntimeBlockReason = null;
        if (module is WorkbenchModuleInstance workbench)
        {
            var installed = _backend.InstallWorkbench(workbench.Definition);
            if (!installed.Accepted)
            {
                // 后端返回 InvalidArgument，表示当前运行时能力无法激活此配置，
                // 例如形状/液性集合为空
                // 或容量为零。应保留逻辑安装关系并显示运行时
                // 诊断，不应让单个不可用模块导致整场对局编译失败。
                if (string.Equals(installed.ErrorCode, "InvalidArgument", StringComparison.Ordinal))
                {
                    workbenchRuntimeBlockReason = installed.ErrorCode;
                }
                else
                {
                    return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, installed.ErrorCode);
                }
            }
            else if (installed.Handle is BackendModuleHandle installedHandle)
            {
                handle = installedHandle;
            }
            else
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, "MissingBackendHandle");
            }

            workbench.Handle = handle;
            workbench.RuntimeBlockReason = workbenchRuntimeBlockReason;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        if (module is WorkbenchModuleInstance wb)
        {
            wb.Handle = handle;
        }

        module.Installed = true;
        module.Enabled = true;
        var committed = CommitChange(AssemblyChangeKind.Install, module);
        if (module is WorkbenchModuleInstance { RuntimeBlockReason: { } reason })
        {
            AddEvent(new WorkbenchRuntimeBlockedEvent(NextEventSequence(), module.Id, reason), null);
        }

        return committed;
    }

    /// <summary>装配变更：卸载模块个体，并释放其运行时/后端附属关系。</summary>
    public AssemblyChangeResult Uninstall(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);

        if (module is WorkbenchModuleInstance workbench)
        {
            if (workbench.Handle is BackendModuleHandle handle && !_backend.RemoveWorkbench(handle))
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion);
            }

            workbench.Handle = null;
            workbench.RuntimeBlockReason = null;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        module.Installed = false;
        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Uninstall, module);
    }

    /// <summary>装配变更：启用已安装的模块个体。</summary>
    public AssemblyChangeResult Enable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = true;
        return CommitChange(AssemblyChangeKind.Enable, module);
    }

    /// <summary>装配变更：停用已安装的模块个体（保留运行时实例，但停止其行为）。</summary>
    public AssemblyChangeResult Disable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (!module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Disable, module);
    }
    private AssemblyChangeResult CommitChange(AssemblyChangeKind kind, ModuleInstance module)
    {
        _assemblyVersion++;
        var record = new AssemblyChangeRecord(++_changeSequence, _assemblyVersion, kind, module.Id, module.Kind);
        _changes.Add(record);
        AddEvent(new AssemblyChangedDomainEvent(NextEventSequence(), record), null);
        RefreshMonitors(MonitorRefreshReason.AssemblyChanged);
        return new AssemblyChangeResult(true, null, _assemblyVersion, record);
    }

    private AssemblyChangeResult FrozenReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.DomainFrozen, _assemblyVersion, _frozenReason);

    private AssemblyChangeResult ConfigurationLockedReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.ConfigurationLocked, _assemblyVersion);

    private void RejectConfigurationCreationIfLocked()
    {
        if (_configurationLocked)
        {
            throw new InvalidOperationException("Configuration is locked after battle start.");
        }
    }
}
