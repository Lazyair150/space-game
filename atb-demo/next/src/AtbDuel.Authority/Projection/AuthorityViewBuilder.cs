using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

internal sealed record AuthorityViewState(
    AuthoritySetup Setup,
    KernelMatch Match,
    IReadOnlyDictionary<UnitId, KernelSide> Sides,
    IReadOnlyDictionary<UnitId, (string? Id, string? Name)> RoleIdentities,
    AuthorityProjector Projector,
    IReadOnlyDictionary<UnitId, CharacterDomain> Domains,
    IReadOnlyDictionary<UnitId, RoleInstance> RoleInstances,
    IReadOnlyDictionary<string, SkillInstance> SkillInstances,
    long PublicRevision,
    AuthoritySessionStatus Status,
    IReadOnlyDictionary<ViewerScope, PlayerView>? QuarantinedViews);

/// <summary>
/// Pure projection of authoritative match/domain state into viewer-scoped contracts. It holds
/// no mutable state of its own: every view is derived from an <see cref="AuthorityViewState"/>
/// snapshot plus the single event/reveal filter in <see cref="AuthorityProjector"/>.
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
            var weaponDefinitions = state.Setup.Units
                .SelectMany(item => new[] { item.CurrentWeapon, item.ReserveWeapon })
                .Where(weapon => weapon is not null)
                .GroupBy(weapon => weapon!.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First()!, StringComparer.Ordinal);

            own = state.Domains
                .Where(p => state.Sides[p.Key] == ownSide)
                .OrderBy(p => p.Key)
                .Select(p => BuildOwnerUnit(state, p.Key, p.Value, viewer, weaponDefinitions))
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

    private static MatchSnapshot BuildSnapshot(AuthorityViewState state)
    {
        var battle = state.Match.State.Battle;
        return new MatchSnapshot
        {
            ApiVersion = AtbDuelApi.Version,
            Revision = state.PublicRevision,
            Phase = (MatchPhase)(int)battle.Phase,
            Outcome = (MatchOutcome)(int)battle.Outcome,
            Round = battle.Round,
            WorldTick = battle.WorldTick,
            StopTick = battle.StopTick,
            Horizon = state.Match.ComputeHorizon(),
            PendingUnitId = battle.PendingUnitId?.Value,
            Units = battle.Units
                .OrderBy(u => u.Id)
                .Select(u => new UnitSnapshot
                {
                    UnitId = u.Id.Value,
                    Side = (PlayerSide)(int)u.Side,
                    Cell = u.Cell,
                    Hp = u.Hp,
                    MaxHp = u.MaxHp,
                    Dead = state.Match.IsDead(u.Id),
                    Acted = u.Acted,
                    Progress = u.Progress,
                    TickTarget = u.TickTarget,
                    RoleId = state.RoleIdentities.TryGetValue(u.Id, out var role) ? role.Id : null,
                    RoleName = state.RoleIdentities.TryGetValue(u.Id, out var namedRole) ? namedRole.Name : null,
                    CurrentWeaponId = u.Current?.Profile.Id,
                    HasHiddenReserve = u.Reserve is { } reserve
                        && !(state.Match.State.Registry.Find(StateSubjects.Weapon(u.Id, reserve.InstanceId))
                            is { Kind: RegistryRecordKind.Weapon, Revealed: true }),
                    RevealedWeaponIds = state.Projector.RevealedWeaponIds(u.Id),
                })
                .ToArray(),
        };
    }

    private static OwnerUnitProjection BuildOwnerUnit(
        AuthorityViewState state,
        UnitId unitId,
        CharacterDomain domain,
        ViewerScope viewer,
        IReadOnlyDictionary<string, DuelWeaponDefinition> weaponDefinitions)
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
                Skill = AuthoritySkillCatalog.FindProjectedOrderSkill(state.Setup.Skills, domain, r.ModuleId),
            })
            .ToArray();
        var unit = state.Match.State.Battle.Find(unitId);
        ProjectedWeapon? currentWeapon = null;
        ProjectedWeapon? reserveWeapon = null;
        if (unit?.Current?.Profile.Id is { } currentId)
        {
            currentWeapon = AuthoritySkillCatalog.ToProjectedWeapon(
                currentId,
                weaponDefinitions.TryGetValue(currentId, out var currentDefinition) ? currentDefinition : null);
        }
        if (unit?.Reserve?.Profile.Id is { } reserveId)
        {
            reserveWeapon = AuthoritySkillCatalog.ToProjectedWeapon(
                reserveId,
                weaponDefinitions.TryGetValue(reserveId, out var reserveDefinition) ? reserveDefinition : null);
        }
        var inventory = new SkillLibrary(state.SkillInstances.Values);
        ProjectedSkillInstance ProjectSkill(SkillInstance instance)
        {
            var definition = state.Setup.Skills[instance.DefinitionId];
            var plans = instance.OrderPlans.Select(plan =>
            {
                // A plan is not tied to a fixed effect level. Its summary uses the
                // baseline authored tier; the delivered order resolves its actual tier.
                var tier = definition.PowerTiers is { Count: > 0 }
                    ? definition.PowerTiers.OrderBy(item => item.Level > 0 ? item.Level : item.MinimumTotalJars).ThenBy(item => item.MinimumTotalJars).First()
                    : new SkillPowerTierDefinition(plan.Difficulty, definition.Value, definition.MaxTargets);
                var tierProfile = tier.EffectProfile;
                var profile = plan.EffectProfile is null
                    ? tierProfile
                    : new SkillEffectProfileDefinition(
                        plan.EffectProfile.EffectMultiplier ?? tierProfile?.EffectMultiplier,
                        plan.EffectProfile.Value ?? tierProfile?.Value,
                        plan.EffectProfile.Range ?? tierProfile?.Range,
                        plan.EffectProfile.MaxTargets ?? tierProfile?.MaxTargets,
                        plan.EffectProfile.Effect ?? tierProfile?.Effect,
                        plan.EffectProfile.TargetSide ?? tierProfile?.TargetSide,
                        plan.EffectProfile.TargetMode ?? tierProfile?.TargetMode,
                        plan.EffectProfile.AllowSelf ?? tierProfile?.AllowSelf);
                var resolvedTier = tier with { EffectProfile = profile };
                return new ProjectedSkillOrderPlan
                {
                    Id = plan.Id,
                    OrderDefinitionId = plan.OrderDefinitionId,
                    Difficulty = plan.Difficulty,
                    EffectValue = SkillPowerTierResolver.ResolveValue(definition, resolvedTier),
                    MaxTargets = profile?.MaxTargets ?? tier.MaxTargets,
                    MinimumTotalJars = tier.MinimumTotalJars,
                    Range = profile?.Range ?? definition.Range,
                    Effect = (profile?.Effect ?? definition.Effect).ToString(),
                    TargetSide = (profile?.TargetSide ?? definition.TargetSide).ToString(),
                    TargetMode = (profile?.TargetMode ?? definition.TargetMode).ToString(),
                    EffectMultiplier = profile?.EffectMultiplier,
                    AllowSelf = profile?.AllowSelf ?? definition.AllowSelf,
                };
            }).ToArray();
            return new ProjectedSkillInstance
            {
                Id = instance.Id.Value,
                DefinitionId = definition.Id,
                Name = definition.Name,
                Kind = instance.Kind.ToString(),
                Level = instance.Level,
                OrderPlans = plans,
            };
        }

        static ProjectedSkillSlot ProjectSlot(SkillSlotView slot) => new()
        {
            Id = slot.Id,
            Kind = slot.Kind.ToString(),
            InstalledSkillId = slot.InstalledSkillId?.Value,
        };

        var hasRoleInstance = state.RoleInstances.TryGetValue(unitId, out var roleInstance);
        var characterSkills = hasRoleInstance
            ? roleInstance!.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : state.SkillInstances.Values.Where(instance =>
                instance.Owner.Kind == SkillOwnerKind.Character
                && string.Equals(instance.Owner.OwnerId, unitId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
                .Select(ProjectSkill).ToArray();
        var currentWeaponSkills = hasRoleInstance
            ? roleInstance!.CurrentWeapon.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : Array.Empty<ProjectedSkillInstance>();
        var reserveWeaponSkills = hasRoleInstance
            ? roleInstance!.ReserveWeapon.Skills.ResolveInstalled(inventory).Select(ProjectSkill).ToArray()
            : Array.Empty<ProjectedSkillInstance>();
        var characterSkillSlots = hasRoleInstance
            ? roleInstance!.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();
        var currentWeaponSkillSlots = hasRoleInstance
            ? roleInstance!.CurrentWeapon.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();
        var reserveWeaponSkillSlots = hasRoleInstance
            ? roleInstance!.ReserveWeapon.Skills.Slots.Select(ProjectSlot).ToArray()
            : Array.Empty<ProjectedSkillSlot>();

        return new OwnerUnitProjection
        {
            UnitId = unitId.Value,
            RoleInstanceId = hasRoleInstance ? roleInstance!.Id.Value : null,
            CurrentWeaponInstanceId = hasRoleInstance ? roleInstance!.CurrentWeapon.Id.Value : null,
            ReserveWeaponInstanceId = hasRoleInstance ? roleInstance!.ReserveWeapon.Id.Value : null,
            Domain = new OwnerDomainProjection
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
            },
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
                        Difficulty = order.Definition.Difficulty,
                        SkillId = order.Definition.SkillId,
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
            _ => throw new InvalidOperationException("Unknown domain event type: " + domainEvent.GetType().Name),
        };
    }
}
