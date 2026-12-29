using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

internal sealed record AuthorityViewState(
    AuthoritySetup Setup,
    KernelMatch Match,
    IReadOnlyDictionary<UnitId, KernelSide> Sides,
    AuthorityProjector Projector,
    IReadOnlyDictionary<UnitId, CharacterDomain> Domains,
    IReadOnlyDictionary<UnitId, RoleInstance> RoleInstances,
    IReadOnlyDictionary<SkillInstanceId, SkillInstance> SkillInstances,
    long PublicRevision,
    AuthoritySessionStatus Status,
    IReadOnlyDictionary<ViewerScope, PlayerView>? QuarantinedViews);

/// <summary>
/// 将权威对局/领域状态纯投影为按观察者范围裁剪的契约对象。
/// 本类型不持有可变状态；每个视图均由 <see cref="AuthorityViewState"/> 快照
/// 与 <see cref="AuthorityProjector"/> 的统一事件/揭示过滤规则推导。
/// </summary>
internal static class AuthorityViewBuilder
{
    public static PlayerView BuildView(AuthorityViewState state, ViewerScope viewer)
    {
        if (state.QuarantinedViews is not null)
        {
            return state.QuarantinedViews[viewer];
        }


        var side = viewer switch
        {
            ViewerScope.Player0 => KernelSide.Player0,
            ViewerScope.Player1 => KernelSide.Player1,
            _ => (KernelSide?)null,
        };

        IReadOnlyList<OwnerUnitProjection>? own = null;
        if (side is KernelSide ownSide)
        {
            // 自有单位来自 Authority 侧表，而不是资源域集合：
            // 即使角色没有资源系统，仍必须投影为自有单位，只是 Domain = null。
            own = state.Sides
                .Where(p => p.Value == ownSide)
                .OrderBy(p => p.Key)
                .Select(p => BuildOwnerUnit(
                    state,
                    p.Key,
                    state.Domains.TryGetValue(p.Key, out var domain) ? domain : null,
                    viewer))
                .ToArray();
        }

        return new PlayerView
        {
            ApiVersion = AtbDuelApi.Version,
            Viewer = viewer,
            Status = state.Status,
            Battle = BuildSnapshot(state),
            LastEventSequence = state.Projector.LastSequence(viewer),
            OwnUnits = own,
        };
    }

    /// <summary>
    /// 角色身份只从角色模板读取（存在角色资源域时嵌入角色领域对象，
    /// 否则保存在无资源域单位上）。投影层不再保存第二份角色名称副本。
    /// </summary>
    private static RoleCoreDefinition? RoleTemplateFor(AuthorityViewState state, UnitId unitId)
        => state.Setup.Units
            .FirstOrDefault(unit => unit.UnitId == unitId.Value) is { } setupUnit
            ? setupUnit.Domain?.Role ?? setupUnit.Role
            : null;

    private static MatchSnapshot BuildSnapshot(AuthorityViewState state)
    {
        var battle = state.Match.State.Battle;
        return new MatchSnapshot
        {
            ApiVersion = AtbDuelApi.Version,
            Revision = state.PublicRevision,
            Phase = battle.PhaseId,
            Outcome = (MatchOutcome)(int)battle.Outcome,
            Round = battle.Round,
            WorldTick = battle.WorldTick,
            StopTick = battle.StopTick,
            Horizon = state.Match.ComputeHorizon(),
            PendingUnitId = battle.PendingUnitId?.Value,
            Units = battle.Units
                .OrderBy(u => u.Id)
                .Select(u =>
                {
                    var role = RoleTemplateFor(state, u.Id);
                    return new UnitSnapshot
                    {
                        UnitId = u.Id.Value,
                        Side = (PlayerSide)(int)u.Side,
                        Cell = battle.PositionFor(u.Id)?.Cell ?? u.Cell,
                        Hp = u.Hp,
                        MaxHp = u.MaxHp,
                        PhysicalArmor = u.PhysicalArmor,
                        MaxPhysicalArmor = u.MaxPhysicalArmor,
                        MagicArmor = u.MagicArmor,
                        MaxMagicArmor = u.MaxMagicArmor,
                        PhysicalAttack = u.PhysicalAttack,
                        MagicAttack = u.MagicAttack,
                        ChannelResistances = Enumerable.Range(0, u.ChannelResistanceBasisPoints.Length)
                            .Select(index => new ProjectedChannelResistance((ProjectedDamageChannel)index, u.ChannelResistanceBasisPoints[index]))
                            .ToArray(),
                        Dead = state.Match.IsDead(u.Id),
                        Acted = u.Acted,
                        Progress = u.Progress,
                        TickTarget = u.TickTarget,
                        RoleId = role?.Id,
                        RoleName = role?.Name,
                        // 公开武器身份遵循战斗揭示状态：尚未公开的当前武器
                        // 不会出现在公共快照中，但拥有者自己的单位投影
                        // 仍保留该身份。
                        CurrentWeaponId = u.Current is { Revealed: true } currentWeapon
                            ? currentWeapon.Profile.Id
                            : null,
                        HasHiddenReserve = u.Reserve is { Revealed: false },
                        RevealedWeaponIds = state.Projector.RevealedWeaponIds(u.Id),
                    };
                })
                .ToArray(),
            Positions = battle.Positions
                .OrderBy(position => position.Cell)
                .Select(position => new BattlePositionSnapshot
                {
                    Id = position.Id,
                    Side = (PlayerSide)(int)position.Side,
                    Slot = position.Slot,
                    Cell = position.Cell,
                    OccupantUnitId = position.OccupantUnitId?.Value,
                    AdjacentPositionIds = position.AdjacentPositionIds.ToArray(),
                })
                .ToArray(),
        };
    }

    private static OwnerUnitProjection BuildOwnerUnit(
        AuthorityViewState state,
        UnitId unitId,
        CharacterDomain? domain,
        ViewerScope viewer)
    {
        OwnerDomainProjection? domainProjection = null;
        if (domain is not null)
        {
            var resource = domain.CaptureResource();
            var modules = domain.Modules
                .OrderBy(m => m.Id.Value)
                .Select(BuildModuleProjection)
                .ToArray();
            var readouts = domain.Readouts
                .OrderBy(r => r.ModuleId.Value)
                .Select(r => new ReadoutProjection
                {
                    ModuleId = r.ModuleId.Value,
                    Token = r.Stamp.Token,
                    Feasible = r.Feasible,
                    ErrorCode = r.ErrorCode,
                    PlannerCost = r.PlannerCost,
                    TotalJars = r.TotalJars,
                    ExpectedResource = r.ExpectedResource is { } expected
                        ? new ProjectedExpectedResource(
                            expected.CurrentBackendVersion,
                            expected.JarCount,
                            expected.JarCapacity,
                            expected.LiquidStocks
                                .Select(s => new ProjectedLiquidStock((int)s.Liquid, s.Count, s.AvailableCount))
                                .ToArray(),
                            expected.LiquidConsumed,
                            expected.LiquidRecovered,
                            expected.LiquidTransferred,
                            expected.SessionRevision)
                        : null,
                    Skill = AuthoritySkillCatalog.FindProjectedOrderSkill(state.Setup.Skills, state.SkillInstances, domain, r.ModuleId),
                })
                .ToArray();
            domainProjection = new OwnerDomainProjection
            {
                DomainId = domain.Id.Value,
                AssemblyVersion = domain.AssemblyVersion,
                LastWorldTick = domain.LastWorldTick,
                Frozen = domain.IsFrozen,
                FrozenReason = domain.FrozenReason,
                BackendVersion = resource.BackendVersion,
                JarCount = resource.JarCount,
                JarCapacity = resource.JarCapacity,
                LiquidCapacity = resource.LiquidCapacity,
                Modules = modules,
                Readouts = readouts,
                World = BuildWorldDetails(domain.CaptureResourceDetails()),
                StateFacts = BuildOwnerStateFacts(state, unitId.Value, viewer),
                RegisteredSlots = BuildOwnerRegisteredSlots(state, unitId.Value),
                DomainEvents = BuildOwnerDomainEvents(state, domain, viewer),
            };
        }

        var unit = state.Match.State.Battle.Find(unitId);
        // 武器只读模型来自 Authority 战斗状态中已编译的 Profile，
        // 不从准备配置中的另一份武器模板副本重新推导。
        var currentWeapon = unit?.Current?.Profile is { } currentProfile
            ? WeaponCompiler.ToProjectedWeapon(currentProfile)
            : null;
        var reserveWeapon = unit?.Reserve?.Profile is { } reserveProfile
            ? WeaponCompiler.ToProjectedWeapon(reserveProfile)
            : null;
        var inventory = new SkillLibrary(state.SkillInstances.Values);
        ProjectedSkillInstance ProjectSkill(SkillInstance instance)
        {
            var definition = state.Setup.Skills[instance.DefinitionId];
            var orders = instance.Orders.Select(order =>
            {
                var total = order.TotalJars;
                var tier = SkillPowerTierResolver.ResolveForResourceDemand(definition, total);
                return new ProjectedSkillOrderInstance
                {
                    Id = order.Id,
                    Requirements = order.Requirements
                        .Select(requirement => new ProjectedOrderRequirement(requirement.Shape.Value, (int)requirement.Liquid, requirement.Count))
                        .ToArray(),
                    Enabled = order.Enabled,
                    TotalJars = checked((int)total),
                    ResolvedLevel = tier?.Level ?? 0,
                    ResolvedEffect = tier is null ? null : AuthoritySkillCatalog.ToProjectedOrderSkill(definition, tier),
                };
            }).ToArray();
            return new ProjectedSkillInstance
            {
                Id = instance.Id.Value,
                DefinitionId = definition.Id,
                Name = definition.Name,
                Kind = instance.Kind.ToString(),
                Orders = orders,
            };
        }

        static ProjectedSkillSlot ProjectSlot(SkillSlotView slot) => new()
        {
            Id = slot.Id,
            Kind = slot.Kind.ToString(),
            InstalledSkillId = slot.InstalledSkillId?.Value,
        };

        var hasRoleInstance = state.RoleInstances.TryGetValue(unitId, out var roleInstance);
        var roleCurrentWeapon = hasRoleInstance ? roleInstance!.CurrentWeapon : null;
        var roleReserveWeapon = hasRoleInstance ? roleInstance!.ReserveWeapon : null;
        var characterSkills = hasRoleInstance
            ? roleInstance!.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : Array.Empty<ProjectedSkillInstance>();
        var currentWeaponSkills = roleCurrentWeapon is not null
            ? roleCurrentWeapon.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : Array.Empty<ProjectedSkillInstance>();
        var reserveWeaponSkills = roleReserveWeapon is not null
            ? roleReserveWeapon.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : Array.Empty<ProjectedSkillInstance>();
        var characterSkillSlots = hasRoleInstance
            ? roleInstance!.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();
        var currentWeaponSkillSlots = roleCurrentWeapon is not null
            ? roleCurrentWeapon.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();
        var reserveWeaponSkillSlots = roleReserveWeapon is not null
            ? roleReserveWeapon.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();

        return new OwnerUnitProjection
        {
            UnitId = unitId.Value,
            RoleInstanceId = hasRoleInstance ? roleInstance!.Id.Value : null,
            CurrentWeaponInstanceId = roleCurrentWeapon?.Id.Value,
            ReserveWeaponInstanceId = roleReserveWeapon?.Id.Value,
            Domain = domainProjection,
            CurrentWeaponId = unit?.Current?.Profile.Id,
            ReserveWeaponId = unit?.Reserve?.Profile.Id,
            CurrentWeapon = currentWeapon,
            ReserveWeapon = reserveWeapon,
            CharacterSkillSlots = characterSkillSlots,
            CurrentWeaponSkillSlots = currentWeaponSkillSlots,
            ReserveWeaponSkillSlots = reserveWeaponSkillSlots,
            CharacterSkills = characterSkills,
            CurrentWeaponSkills = currentWeaponSkills,
            ReserveWeaponSkills = reserveWeaponSkills,
        };
    }

    private static bool IsOwnerSubject(string subject, int unitId)
    {
        var root = "unit:" + unitId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Equals(subject, root, StringComparison.Ordinal)
            || subject.StartsWith(root + "/", StringComparison.Ordinal);
    }

    private static IReadOnlyList<ProjectedStateFact> BuildOwnerStateFacts(
        AuthorityViewState state,
        int unitId,
        ViewerScope viewer)
    {
        return state.Match.State.Facts.Export()
            .Where(entry => IsOwnerSubject(entry.Subject, unitId))
            .Select(entry => new ProjectedStateFact
            {
                Subject = entry.Subject,
                Kind = entry.Kind switch
                {
                    StateFactKind.Exists => ProjectedStateFactKind.Exists,
                    StateFactKind.Frozen => ProjectedStateFactKind.Frozen,
                    StateFactKind.Dead => ProjectedStateFactKind.Dead,
                    StateFactKind.Lost => ProjectedStateFactKind.Lost,
                    StateFactKind.OrderStage => ProjectedStateFactKind.OrderStage,
                    _ => throw new InvalidOperationException("Unknown state fact kind."),
                },
                Value = entry.Value,
                Source = entry.Source,
                Reason = entry.Reason,
                Revision = checked((int)entry.Revision),
                Tick = entry.RegisteredTick,
                Visibility = entry.Visibility == StateFactVisibility.Public
                    ? ProjectedStateFactVisibility.Public
                    : ProjectedStateFactVisibility.OwnerPrivate,
                Stage = entry.OrderStage?.State.ToString(),
                SchedulerTick = entry.OrderStage?.SchedulerTick,
                StageIndex = entry.OrderStage?.StageIndex,
                StageName = entry.OrderStage?.StageName,
                StageOk = entry.OrderStage?.StageOk,
                CauseSequence = state.Projector.CauseSequenceOf(viewer, entry.CauseEventId),
            })
            .ToArray();
    }

    private static IReadOnlyList<ProjectedRegisteredSlot> BuildOwnerRegisteredSlots(
        AuthorityViewState state,
        int unitId)
    {
        return state.Match.State.Registry.Records
            .Where(record => IsOwnerSubject(record.Subject, unitId))
            .Where(record => record.Kind != RegistryRecordKind.Weapon)
            .Select(record => new ProjectedRegisteredSlot
            {
                Subject = record.Subject,
                Kind = record.Kind switch
                {
                    RegistryRecordKind.Entity => ProjectedRegistryRecordKind.Entity,
                    RegistryRecordKind.ActionSlot => ProjectedRegistryRecordKind.ActionSlot,
                    RegistryRecordKind.AbilitySource => ProjectedRegistryRecordKind.AbilitySource,
                    RegistryRecordKind.OrderExecution => ProjectedRegistryRecordKind.OrderExecution,
                    _ => throw new InvalidOperationException("Unknown registry record kind."),
                },
                OwnerSubject = record.OwnerSubject,
                SourceId = record.SourceId,
                Tick = record.RegisteredTick,
                Visibility = record.Visibility == StateFactVisibility.Public
                    ? ProjectedStateFactVisibility.Public
                    : ProjectedStateFactVisibility.OwnerPrivate,
                ActionSlot = record.LockSlot?.ToString(),
                SourceKind = record.AbilityKind switch
                {
                    null => null,
                    AbilitySourceKind.WeaponSkill => ProjectedAbilitySourceKind.WeaponSkill,
                    AbilitySourceKind.OrderSkill => ProjectedAbilitySourceKind.OrderSkill,
                    AbilitySourceKind.CharacterSkill => ProjectedAbilitySourceKind.CharacterSkill,
                    _ => throw new InvalidOperationException("Unknown ability source kind."),
                },
                WeaponOrdinal = record.WeaponInstance?.Ordinal,
                OrderId = record.OrderId,
            })
            .ToArray();
    }

    private static ModuleProjection BuildModuleProjection(ModuleInstance module)
    {
        var projected = new ModuleProjection
        {
            ModuleId = module.Id.Value,
            DefinitionId = module.DefinitionId,
            Kind = module.Kind switch
            {
                ModuleKind.Producer => ProjectedModuleKind.Producer,
                ModuleKind.Workbench => ProjectedModuleKind.Workbench,
                ModuleKind.Order => ProjectedModuleKind.Order,
                _ => throw new InvalidOperationException("Unknown module kind: " + module.Kind),
            },
            Installed = module.Installed,
            Enabled = module.Enabled,
            RuntimeBlockReason = module switch
            {
                ProducerModuleInstance producer => producer.RuntimeBlockReason,
                WorkbenchModuleInstance workbench => workbench.RuntimeBlockReason,
                _ => null,
            },
        };
        switch (module)
        {
            case ProducerModuleInstance producer:
                projected = projected with
                {
                    Producer = new ProjectedProducerParameters
                    {
                        IntervalTicks = producer.Definition.IntervalTicks,
                        OutputKind = (int)producer.Definition.OutputKind,
                        AmountPerCycle = producer.Definition.AmountPerCycle,
                        BufferCapacity = producer.Definition.BufferCapacity,
                        Shape = producer.Definition.Shape?.Value,
                        Liquid = (int)producer.Definition.Liquid,
                        ElapsedTicks = producer.ElapsedTicks,
                        Buffered = producer.Buffered,
                    },
                };
                break;
            case WorkbenchModuleInstance workbench:
                projected = projected with
                {
                    Workbench = new ProjectedWorkbenchParameters
                    {
                        Slot = (int)workbench.Definition.Slot,
                        JarCapacity = workbench.Definition.JarCapacity,
                        LiquidCapacity = workbench.Definition.LiquidCapacity,
                        StoredLiquidType = (int)workbench.Definition.StoredLiquidType,
                        StoredLiquidCount = workbench.Definition.StoredLiquidCount,
                        MainShapes = workbench.Definition.MainShapes.Select(shape => shape.Value).ToArray(),
                        ExtraShapes = workbench.Definition.ExtraShapes.Select(shape => shape.Value).ToArray(),
                        AcceptedLiquids = workbench.Definition.AcceptedLiquids.Select(liquid => (int)liquid).ToArray(),
                        BackendHandle = workbench.Handle?.Value.ToString("N"),
                    },
                };
                break;
            case OrderModuleInstance order:
                projected = projected with
                {
                    Order = new ProjectedOrderParameters
                    {
                        Type = (int)order.Definition.Type,
                        Requirements = order.Definition.Requirements.Select(requirement => new ProjectedOrderRequirement(
                            requirement.Shape.Value,
                            (int)requirement.Liquid,
                            requirement.Count)).ToArray(),
                    },
                };
                break;
        }
        return projected;
    }

    private static ProjectedResourceWorldDetails? BuildWorldDetails(ResourceWorldDetailsView? details)
    {
        if (details is null)
        {
            return null;
        }
        return new ProjectedResourceWorldDetails
        {
            Zones = details.Zones.Select(zone => new ProjectedZoneDetail
            {
                Zone = zone.Zone,
                Version = zone.Version,
                JarCapacity = zone.JarCapacity,
                LiquidCapacity = zone.LiquidCapacity,
                StoredLiquidType = zone.StoredLiquidType,
                StoredLiquidCount = zone.StoredLiquidCount,
                ReservedLiquidCount = zone.ReservedLiquidCount,
                AvailableLiquidCount = zone.AvailableLiquidCount,
                WorkbenchId = zone.WorkbenchId,
                SlotGeneration = zone.SlotGeneration,
                Jars = zone.Jars.Select(jar => new ProjectedJar
                {
                    Id = jar.Id,
                    Shape = jar.Shape,
                    Liquid = (int)jar.Liquid,
                    IsLocked = jar.IsLocked,
                    LockedBy = jar.LockedBy,
                    LockedExecutionId = jar.LockedExecutionId,
                    Zone = zone.Zone,
                }).ToArray(),
                LiquidStocks = zone.LiquidStocks.Select(stock => new ProjectedLiquidLedger
                {
                    Liquid = (int)stock.Liquid,
                    Count = stock.Count,
                    ReservedCount = stock.ReservedCount,
                    AvailableCount = stock.AvailableCount,
                }).ToArray(),
                Reservations = zone.Reservations.Select(reservation => new ProjectedLiquidReservation(reservation.ExecutionId, reservation.Count)).ToArray(),
                AcceptedLiquids = zone.AcceptedLiquids.ToArray(),
            }).ToArray(),
            Workbenches = details.Workbenches.Select(workbench => new ProjectedWorkbenchState
            {
                Handle = workbench.Handle.ToString("N"),
                Id = workbench.Id,
                InstalledAt = workbench.InstalledAt,
                Generation = workbench.Generation,
                JarCapacity = workbench.JarCapacity,
                LiquidCapacity = workbench.LiquidCapacity,
                MainShapes = workbench.MainShapes.ToArray(),
                ExtraShapes = workbench.ExtraShapes.ToArray(),
                AcceptedLiquids = workbench.AcceptedLiquids.ToArray(),
                StoredLiquidType = workbench.StoredLiquidType,
                StoredLiquidCount = workbench.StoredLiquidCount,
                ReservedLiquidCount = workbench.ReservedLiquidCount,
                AvailableLiquidCount = workbench.AvailableLiquidCount,
                QueueCount = workbench.QueueCount,
                JarCount = workbench.JarCount,
                Queue = workbench.Queue.Select(item => new ProjectedWorkbenchQueueEntry
                {
                    ExecutionId = item.ExecutionId,
                    Operation = item.Operation,
                    JarShape = item.JarShape,
                    JarLiquid = item.JarLiquid,
                    JarExecutionId = item.JarExecutionId,
                }).ToArray(),
                PendingResultCount = workbench.PendingResultCount,
            }).ToArray(),
            Executions = details.Executions.Select(execution => new ProjectedExecutionState
            {
                Handle = execution.Handle,
                State = execution.State,
                StepCount = execution.StepCount,
                EventCount = execution.EventCount,
                DeliveredJars = execution.DeliveredJars,
                TotalJars = execution.TotalJars,
                StageIndex = execution.StageIndex,
                StageName = execution.StageName,
                StageOk = execution.StageOk,
                ActualCost = execution.ActualCost,
                ExecutionId = execution.ExecutionId,
            }).ToArray(),
        };
    }

    private static IReadOnlyList<ProjectedDomainEvent> BuildOwnerDomainEvents(
        AuthorityViewState state,
        CharacterDomain domain,
        ViewerScope viewer)
        => domain.Events.Select(domainEvent => MapDomainEvent(state, domain.Id.Value, domainEvent, viewer)).ToArray();

    private static ProjectedDomainEvent MapDomainEvent(
        AuthorityViewState state,
        int domainId,
        DomainEvent domainEvent,
        ViewerScope viewer)
    {
        ProjectedDomainEvent Base(ProjectedDomainEventKind kind) => new()
        {
            DomainId = domainId,
            Sequence = domainEvent.Sequence,
            CauseSequence = state.Projector.CauseSequenceOf(viewer, domainEvent.CauseEventId),
            Kind = kind,
        };

        return domainEvent switch
        {
            ProducerProducedEvent produced => Base(ProjectedDomainEventKind.ProducerProduced) with
            {
                ModuleId = produced.Module.Value,
                Amount = produced.Amount,
                Buffered = produced.Buffered,
            },
            ResourceDeliveredEvent delivered => Base(ProjectedDomainEventKind.ResourceDelivered) with
            {
                ModuleId = delivered.Module.Value,
                Amount = delivered.Amount,
                Shape = delivered.Shape?.Value,
                Liquid = (int)delivered.Liquid,
                Detail = delivered.OutputKind.ToString(),
            },
            ProducerDeliveryBlockedEvent blocked => Base(ProjectedDomainEventKind.ProducerDeliveryBlocked) with
            {
                ModuleId = blocked.Module.Value,
                Buffered = blocked.Buffered,
                Detail = blocked.Reason,
            },
            WorkbenchRuntimeBlockedEvent blocked => Base(ProjectedDomainEventKind.WorkbenchRuntimeBlocked) with
            {
                ModuleId = blocked.Module.Value,
                Detail = blocked.Reason,
            },
            OrderMonitorRefreshedEvent refreshed => Base(ProjectedDomainEventKind.OrderMonitorRefreshed) with
            {
                ModuleId = refreshed.Module.Value,
                Feasible = refreshed.Feasible,
                ErrorCode = refreshed.ErrorCode,
                Detail = refreshed.Reason.ToString(),
            },
            OrderStageTransitionedEvent stage => Base(ProjectedDomainEventKind.OrderStageTransitioned) with
            {
                ModuleId = stage.Module.Value,
                SchedulerTick = stage.SchedulerTick,
                State = stage.State.ToString(),
                StageIndex = stage.StageIndex,
                StageName = stage.StageName,
                StageOk = stage.StageOk,
                DeliveredJars = stage.DeliveredJars,
                TotalJars = stage.TotalJars,
            },
            OrderMacroCompletedEvent completed => Base(ProjectedDomainEventKind.OrderMacroCompleted) with
            {
                ModuleId = completed.Module.Value,
                DeliveredJars = completed.DeliveredJars,
                TotalJars = completed.TotalJars,
                Detail = completed.Outcome.ToString(),
            },
            AssemblyChangedDomainEvent assembly => Base(ProjectedDomainEventKind.AssemblyChanged) with
            {
                ModuleId = assembly.Change.ModuleId.Value,
                AssemblyVersion = assembly.Change.AssemblyVersion,
                Detail = $"{assembly.Change.Kind}/{assembly.Change.ModuleKind}",
            },
            DomainFrozenEvent frozen => Base(ProjectedDomainEventKind.DomainFrozen) with
            {
                Detail = frozen.Reason,
            },
            ResourceTransferredDomainEvent transferred => Base(ProjectedDomainEventKind.ResourceTransferred) with
            {
                CounterpartDomainId = transferred.Counterpart.Value,
                TransferDirection = transferred.Direction == ResourceTransferDirection.Outgoing
                    ? ProjectedResourceTransferDirection.Outgoing
                    : ProjectedResourceTransferDirection.Incoming,
                Amount = transferred.MovedJars,
            },
            ResourceTransferFaultedDomainEvent faulted => Base(ProjectedDomainEventKind.ResourceTransferFaulted) with
            {
                CounterpartDomainId = faulted.Counterpart.Value,
                Amount = faulted.TransferredJarIds.Count,
                DeliveredJars = faulted.AfterTargetJarCount,
                TotalJars = faulted.BeforeSourceJarCount,
                UntransferredJarCount = faulted.UntransferredSourceJarCount,
                TransferredJarIds = faulted.TransferredJarIds,
                RequiresManualRecovery = faulted.RequiresManualRecovery,
                ErrorCode = faulted.Reason,
                Detail = $"source:{faulted.BeforeSourceVersion}->{faulted.AfterSourceVersion};target:{faulted.BeforeTargetVersion}->{faulted.AfterTargetVersion};jars:{faulted.BeforeSourceJarCount}->{faulted.AfterSourceJarCount}/{faulted.BeforeTargetJarCount}->{faulted.AfterTargetJarCount};manual-recovery:{faulted.RequiresManualRecovery}",
            },
            _ => throw new InvalidOperationException("Unknown domain event type: " + domainEvent.GetType().Name),
        };
    }
}
