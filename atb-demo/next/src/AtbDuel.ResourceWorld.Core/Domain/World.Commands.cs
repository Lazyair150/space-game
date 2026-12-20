namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed partial class World
{

    /// <summary>
    /// 运行时状态命令入口。外部调用方不得直接修改 Zone/Workbench 的内部集合。
    /// 每条成功资源命令都是独立 World Commit，并在提交后向观察者发布资源快照。
    /// 初始化场景与运行时操作共用此边界，以确保初始状态同样满足世界不变量。
    /// </summary>
    public WorldCommandResult TryAddJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarAdd, null, scope => AddJar(zone, jar, bootstrap: false, scope: scope));
    }

    public WorldCommandResult TryRemoveJar(Zone zone, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarRemove, null, scope => RemoveJar(zone, jar, scope));
    }

    private WorldCommandResult RemoveJar(Zone zone, Jar jar, WorldTransitionScope? scope = null)
    {
        scope?.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.JarRemove).ToIntent());
        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedRemoveJar)
        {
            return closedRemoveJar;
        }

        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能直接移除。");
        }

        if (!zone.RemoveJar(jar, scope: scope))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "jar 不在目标区。");
        }

        scope?.AddFact(new JarRemovedFact(zone.Name, jar.Id));
        return WorldCommandResult.Success();
    }

    public WorldCommandResult TryAddLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidAdd, null, scope => AddLiquid(zone, type, count, bootstrap: false, scope: scope));
    }

    public WorldCommandResult TryRemoveLiquid(Zone zone, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidRemove, null, scope => RemoveLiquid(zone, count, scope));
    }

    public WorldCommandResult TryRemoveLiquid(Zone zone, LiquidMark type, int count)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return RunTransition(TransitionKind.LiquidRemove, null, scope => RemoveLiquid(zone, type, count, scope));
    }

    private WorldCommandResult RemoveLiquid(Zone zone, int count, WorldTransitionScope? scope = null)
    {
        scope?.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.LiquidRemove).ToIntent());
        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedRemoveLiquid)
        {
            return closedRemoveLiquid;
        }

        if (count <= 0)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除数量必须为正。");
        }

        if (zone.StoredLiquidType == LiquidMark.Empty && count > 0)
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "库存含多种液体时必须指定 LiquidMark 移除。");
        if (count > zone.AvailableLiquidCount)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "只能移除未被预留的液体。");
        }

        if (zone.RemoveLiquid(count, scope) != count)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "液体移除失败。");
        }

        scope?.AddFact(new LiquidRemovedFact(zone.Name, zone.StoredLiquidType, count));
        return WorldCommandResult.Success();
    }

    private WorldCommandResult RemoveLiquid(Zone zone, LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        scope?.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.LiquidRemove).ToIntent());
        if (!Owns(zone)) return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        if (SlotClosed(zone) is { } closed) return closed;
        if (count <= 0) return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除数量必须为正。");
        if (type == LiquidMark.Empty) return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "移除液种不能为空。");

        // Check→Apply：先只读复核该液种的可用量。缺了这一步，库存不足会在 Apply 阶段
        // 抛 InvalidOperationException 并穿透 Try* 入口——调用方拿不到结构化拒绝。
        var check = zone.CheckRemoveLiquidOfType(type, count);
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.Capacity,
                check.Reason ?? "指定液种不足或已被预留。");
        }

        if (zone.RemoveLiquidOfType(type, count, scope) != count)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "指定液种不足或已被预留。");
        }

        scope?.AddFact(new LiquidRemovedFact(zone.Name, type, count));
        return WorldCommandResult.Success();
    }

    /// <summary>
    /// 宿主跨区转移 Jar：登记进两区之间的移动通道，立即返回登记号与位次；
    /// 实际移动由后续 tick 按登记顺序执行（ADR-0016 D4 / Q2）。
    /// 结构性的命令错误（区归属、空槽、占用、源区不含该 jar）在登记前拒绝；
    /// 会随并发变化的容量/槽位条件留给处理阶段逐个体判定，并如实记录到提交事实。
    /// </summary>
    public WorldCommandResult TryTransferJar(Zone source, Zone target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);

        if (!Owns(source) || !Owns(target))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "转移涉及不属于该世界的区。");
        }

        if (ReferenceEquals(source, target) ||
            !TryResolveMovementBoundary(source, target, out var boundary))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "跨区转移必须指定一条有向区边界。");
        }

        if (SlotClosed(source) is { } closedJarSource) return closedJarSource;
        if (SlotClosed(target) is { } closedJarTarget) return closedJarTarget;
        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能通过外部命令转移。");
        }

        if (!source.Jars.Contains(jar))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "源区不含该 jar。");
        }

        var registration = RegisterMovement(
            boundary,
            MovementOrigin.HostCommand,
            executionId: null,
            gateIndex: null,
            logicalActionId: $"host:jar:{jar.Id.Value:N}:{source.Name}->{target.Name}",
            jars: [jar],
            liquidType: LiquidMark.Empty,
            liquidCount: 0,
            boundaryJarCapacity: target.JarCapacity,
            boundaryLiquidCapacity: target.LiquidCapacity,
            boundaryAcceptedLiquids: target.AcceptedLiquids);

        return registration.Accepted
            ? WorldCommandResult.Registered(registration.Registration!.RegistrationId, registration.Position)
            : registration.Result;
    }

    /// <summary>
    /// 宿主跨区转移一份散装液：与 Jar 转移共用同一条边界 FIFO。
    /// 液种为空、源区没有可用存量在登记前拒绝；目标区容量与可接受液性
    /// 在处理阶段按登记时的声明复核，实际结果由提交事实表达。
    /// </summary>
    public WorldCommandResult TryTransferLiquid(Zone source, Zone target, LiquidMark type)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        if (!Owns(source) || !Owns(target))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "转移涉及不属于该世界的区。");
        }

        if (ReferenceEquals(source, target) ||
            !TryResolveMovementBoundary(source, target, out var boundary))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "跨区转移必须指定一条有向区边界。");
        }

        if (SlotClosed(source) is { } closedLiquidSource) return closedLiquidSource;
        if (SlotClosed(target) is { } closedLiquidTarget) return closedLiquidTarget;
        if (type == LiquidMark.Empty)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "转移液种不能为空。");
        }

        if (source.LiquidCount(type) == 0 ||
            source.AvailableLiquidCountFor(type) < 1)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, $"源区 {source.Name} 没有可用的 {type} 散装液。");
        }

        var registration = RegisterMovement(
            boundary,
            MovementOrigin.HostCommand,
            executionId: null,
            gateIndex: null,
            logicalActionId: $"host:liquid:{type}:{source.Name}->{target.Name}",
            jars: [],
            liquidType: type,
            liquidCount: 1,
            boundaryJarCapacity: target.JarCapacity,
            boundaryLiquidCapacity: target.LiquidCapacity,
            boundaryAcceptedLiquids: target.AcceptedLiquids);

        return registration.Accepted
            ? WorldCommandResult.Registered(registration.Registration!.RegistrationId, registration.Position)
            : registration.Result;
    }

    /// <summary>按身份在区域与 Workbench、两个 Workbench 之间登记 Jar 跨区转移。</summary>
    public WorldCommandResult TryTransferJar(ResourceRef source, ResourceRef target, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!TryResolveResourceRef(source, out var sourceZone, out var sourceError)) return sourceError;
        if (!TryResolveResourceRef(target, out var targetZone, out var targetError)) return targetError;
        return TryTransferJar(sourceZone, targetZone, jar);
    }

    /// <summary>按身份在区域与 Workbench、两个 Workbench 之间登记散装液跨区转移。</summary>
    public WorldCommandResult TryTransferLiquid(ResourceRef source, ResourceRef target, LiquidMark type)
    {
        if (!TryResolveResourceRef(source, out var sourceZone, out var sourceError)) return sourceError;
        if (!TryResolveResourceRef(target, out var targetZone, out var targetError)) return targetError;
        return TryTransferLiquid(sourceZone, targetZone, type);
    }

    /// <summary>按 Workbench 身份加入 jar。</summary>
    public WorldCommandResult TryAddJarToWorkbench(WorkbenchId id, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarAdd, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? AddJar(zone, jar, bootstrap: false, scope: scope)
            : error);
    }

    /// <summary>按 Workbench 身份移除 jar。</summary>
    public WorldCommandResult TryRemoveJarFromWorkbench(WorkbenchId id, Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        return RunTransition(TransitionKind.JarRemove, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? RemoveJar(zone, jar, scope)
            : error);
    }

    /// <summary>按 Workbench 身份加入散装液。</summary>
    public WorldCommandResult TryAddLiquidToWorkbench(WorkbenchId id, LiquidMark type, int count) =>
        RunTransition(TransitionKind.LiquidAdd, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? AddLiquid(zone, type, count, bootstrap: false, scope: scope)
            : error);

    /// <summary>按 Workbench 身份移除散装液。</summary>
    public WorldCommandResult TryRemoveLiquidFromWorkbench(WorkbenchId id, int count) =>
        RunTransition(TransitionKind.LiquidRemove, null, scope => TryResolveResourceRef(ResourceRef.FromWorkbench(id), out var zone, out var error)
            ? RemoveLiquid(zone, count, scope)
            : error);

    private bool TryResolveResourceRef(ResourceRef reference, out Zone zone, out WorldCommandResult error)
    {
        if (reference.Workbench is { } workbenchId)
        {
            if (TryGetWorkbenchZone(workbenchId, out var slot) && slot is not null)
            {
                zone = slot;
                error = default;
                return true;
            }

            zone = null!;
            error = WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"工作台 {workbenchId} 尚未装配，不能作为资源地址。");
            return false;
        }

        if (reference.ZoneRef is { } direct && Owns(direct))
        {
            zone = direct;
            error = default;
            return true;
        }

        zone = null!;
        error = WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "资源地址不属于该世界。");
        return false;
    }

    /// <summary>
    /// 运行期把已构造的 Workbench 装配进 Main 或 Secondary 槽位。
    /// 装配是一次独立提交：前置只读校验、提交内绑定、登记 WorkbenchAttached 事实。
    /// </summary>
    public WorldCommandResult TryAttachWorkbench(Zone slot, Workbench workbench)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(workbench);
        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.CommitFaulted,
                "世界已进入提交故障状态，拒绝新的普通提交。",
                SlotRejectionCode.WorldFaulted));
        }

        return RunTransition(TransitionKind.AttachWorkbench, null, scope => AttachWorkbench(slot, workbench, scope));
    }

    /// <summary>
    /// 运行期卸载 Main 或 Secondary 槽位的 Workbench（策略 B：仅空闲时允许）。
    /// 卸载保留实例自己的 Jar/存量液体，只解除归属、接线与槽位引用。
    /// </summary>
    public WorldCommandResult TryDetachWorkbench(Zone slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.CommitFaulted,
                "世界已进入提交故障状态，拒绝新的普通提交。",
                SlotRejectionCode.WorldFaulted));
        }

        return RunTransition(TransitionKind.DetachWorkbench, null, scope => DetachWorkbench(slot, scope));
    }

    private static WorldCommandResult? SlotClosed(Zone zone) =>
        zone.IsWorkbenchSlot && zone.Workbench is null
            ? WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {zone.Name} 没有工作台，不能进入或离开。",
                SlotRejectionCode.SlotEmpty)
            : null;

    private WorldCommandResult AddJar(Zone zone, Jar jar, bool bootstrap, WorldTransitionScope? scope = null)
    {
        scope?.Ledger.Register(WorldCapabilityCatalog.For(
            bootstrap ? TransitionKind.BootstrapJarAdd : TransitionKind.JarAdd).ToIntent());
        if (bootstrap && _sealed)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.WorldSealed, "世界已封存，装配入口不再可用。");
        }

        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedJar)
        {
            return closedJar;
        }

        if (jar.ExecutionId is not null)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "运行中的 jar 不能重新放入世界。");
        }

        if (AnyZoneContains(jar) || AnyDetachedWorkbenchContains(jar))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "jar 已经属于某个区或已卸载的工作台。");
        }

        if (AnyZoneHoldsJarId(jar) || AnyDetachedWorkbenchHoldsJarId(jar))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"jar 身份 {jar.Id} 已被世界中另一只 jar 使用。",
                SlotRejectionCode.DuplicateIdentity);
        }

        if (!zone.CanAcceptJar(jar))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "目标区不接受该 jar（容量或形状约束）。");
        }

        zone.AddJar(jar, scope);
        scope?.AddFact(new JarAddedFact(zone.Name, jar.Id, bootstrap));
        return WorldCommandResult.Success();
    }

    private WorldCommandResult AddLiquid(Zone zone, LiquidMark type, int count, bool bootstrap, WorldTransitionScope? scope = null)
    {
        scope?.Ledger.Register(WorldCapabilityCatalog.For(
            bootstrap ? TransitionKind.BootstrapLiquidAdd : TransitionKind.LiquidAdd).ToIntent());
        if (bootstrap && _sealed)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.WorldSealed, "世界已封存，装配入口不再可用。");
        }

        if (!Owns(zone))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.NotOwner, "目标区不属于该世界。");
        }

        if (SlotClosed(zone) is { } closedLiquid)
        {
            return closedLiquid;
        }

        if (count <= 0)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "添加数量必须为正。");
        }

        if (type == LiquidMark.Empty)
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "不能添加空液性。");
        }

        if (!zone.AcceptedLiquids.Contains(type))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidArgument, "目标区不接受该液性。");
        }

        if (count > zone.LiquidCapacity - zone.StoredLiquidCount || !zone.CanAcceptLiquid(type))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.Capacity, "目标区液体容量不足。");
        }

        if (!zone.TryAddLiquid(type, count, scope))
        {
            return WorldCommandResult.Reject(WorldCommandRejection.InvalidState, "液体添加失败。");
        }

        scope?.AddFact(new LiquidAddedFact(zone.Name, type, count, bootstrap));
        return WorldCommandResult.Success();
    }

    private WorldCommandResult AttachWorkbench(Zone slot, Workbench workbench, WorldTransitionScope scope)
    {
        if (!_topology.IsWorkbenchSlot(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "只有主工作台区或从工作台区可以装配工作台。",
                SlotRejectionCode.SlotNotSlot);
        }

        if (!_sealed)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.WorldSealed,
                "世界尚未封存，运行期不能装配工作台。",
                SlotRejectionCode.WorldNotSealed);
        }

        var check = slot.CheckAttach(workbench);
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(check.Code),
                check.Reason ?? "工作台不能装配。",
                check.Code);
        }

        if (_topology.HasConflictingWorkbenchIdentity(workbench))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "工作台身份重复：同一个 WorkbenchId 不能对应两个实例。",
                SlotRejectionCode.DuplicateIdentity);
        }

        var attached = slot.AttachWorkbench(workbench, scope);
        if (!attached.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(attached.Code),
                attached.Reason ?? "工作台不能装配。",
                attached.Code);
        }

        _topology.RegisterKnownWorkbench(workbench);
        WireQueue(workbench.OperationQueue);
        scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.AttachWorkbench).ToIntent());
        scope.AddFact(new WorkbenchAttachedFact(
            workbench.Id,
            slot.Name,
            slot.Generation,
            workbench.JarCapacity,
            workbench.LiquidCapacity));
        return WorldCommandResult.Success();
    }

    private WorldCommandResult DetachWorkbench(Zone slot, WorldTransitionScope scope)
    {
        if (!_topology.IsWorkbenchSlot(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidArgument,
                "只有主工作台区或从工作台区可以卸载工作台。",
                SlotRejectionCode.SlotNotSlot);
        }

        if (!_sealed)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.WorldSealed,
                "世界尚未封存，运行期不能卸载工作台。",
                SlotRejectionCode.WorldNotSealed);
        }

        if (slot.Workbench is null)
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {slot.Name} 没有工作台。",
                SlotRejectionCode.SlotEmpty);
        }

        if (_executionDependencyIndex.HasActiveExecutionDependingOn(slot))
        {
            return WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                $"槽位 {slot.Name} 仍被活动执行依赖。",
                SlotRejectionCode.ActiveExecution);
        }

        var workbench = slot.Workbench;
        var check = slot.CheckDetach();
        if (!check.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(check.Code),
                check.Reason ?? "工作台不能卸载。",
                check.Code);
        }

        WorldTopology.UnwireQueue(workbench.OperationQueue);
        var detached = slot.DetachWorkbench(scope);
        if (!detached.Accepted)
        {
            return WorldCommandResult.Reject(
                ToCommandRejection(detached.Code),
                detached.Reason ?? "工作台不能卸载。",
                detached.Code);
        }

        scope.Ledger.Register(WorldCapabilityCatalog.For(TransitionKind.DetachWorkbench).ToIntent());
        scope.AddFact(new WorkbenchDetachedFact(workbench.Id, slot.Name, slot.Generation));
        return WorldCommandResult.Success();
    }

    private static WorldCommandRejection ToCommandRejection(SlotRejectionCode code) => code switch
    {
        SlotRejectionCode.SlotNotSlot => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.InvalidArgument => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.WorkbenchAlreadyOwned => WorldCommandRejection.NotOwner,
        SlotRejectionCode.DuplicateIdentity => WorldCommandRejection.InvalidArgument,
        SlotRejectionCode.WorldNotSealed => WorldCommandRejection.WorldSealed,
        SlotRejectionCode.WorldFaulted => WorldCommandRejection.CommitFaulted,
        _ => WorldCommandRejection.InvalidState,
    };

    internal void RegisterExecutionDependency(int executionId, IEnumerable<Zone> zones) =>
        _executionDependencyIndex.Register(executionId, zones);

    internal void UnregisterExecutionDependency(int executionId) =>
        _executionDependencyIndex.Unregister(executionId);

    internal bool HasExecutionDependency(int executionId) =>
        _executionDependencyIndex.Contains(executionId);

    /// <summary>
    /// 在调用方建立的转移中执行一次工作台原子操作。Execution 不直接触达 Zone，
    /// 由 World 统一保持“提交协调者”的位置。
    /// </summary>
    internal WorkbenchHeadResult ApplyWorkbenchOperation(
        Zone zone,
        WorkbenchQueueEntry entry,
        WorldTransitionScope scope)
    {
        if (!Owns(zone)) throw new ArgumentException("执行工作台操作的目标区不属于该世界。", nameof(zone));
        if (zone.Workbench is null) throw new InvalidOperationException("该区域没有工作台。");
        return zone.TryApplyWorkbenchOperation(entry, scope);
    }

    /// <summary>在调用方建立的转移中执行一次工作台队首；执行归属仍由队列复核。</summary>
    internal WorkbenchHeadResult ExecuteWorkbenchQueueHead(Zone zone, WorldTransitionScope scope)
    {
        if (!Owns(zone)) throw new ArgumentException("执行工作台队首的目标区不属于该世界。", nameof(zone));
        if (zone.Workbench is null) throw new InvalidOperationException("该区域没有工作台。");
        return zone.Workbench.OperationQueue.TryExecuteHead(scope);
    }

}
