using System.Collections.Frozen;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 能力目录里的"谁在做"：这条能力由哪个概念实际执行。
/// 世界不把执行细节藏在驱动者里——目录直接回答"这件事是谁做的"。
/// </summary>
internal enum CapabilityOwner
{
    /// <summary>由 World 自己完成（封存、锁定、交付裁决、装配/卸载、通道登记）。</summary>
    World,

    /// <summary>由区完成（Jar/散装液的进入、离开与跨区转移）。</summary>
    Zone,

    /// <summary>由工作台实例完成（队列与一次原子操作）。</summary>
    Workbench,
}

/// <summary>能力的一次调用是否原子。</summary>
internal enum CapabilityAtomicity
{
    /// <summary>要么整条成立，要么零副作用拒绝。</summary>
    Atomic,

    /// <summary>允许部分成立；个体不满足前置条件时该个体不发生，事件仍然发生。</summary>
    Partial,
}

/// <summary>能力的移动粒度。</summary>
internal enum CapabilityGranularity
{
    /// <summary>一次一只 / 一份。</summary>
    Single,

    /// <summary>一次一批（载荷多重集）。</summary>
    Batch,
}

/// <summary>
/// 能力目录里的"谁在安排"：这条能力位由谁登记、由谁推进。
/// 驱动者（订单执行、宿主命令）只能申请能力，不能直接调用 Zone 的 Check/Apply 族。
/// </summary>
internal enum CapabilityArranger
{
    /// <summary>由调度器按登记顺序推进。</summary>
    Scheduler,

    /// <summary>由宿主命令直接发起。</summary>
    Host,

    /// <summary>由订单执行过程在自己的动作游标上发起。</summary>
    Execution,
}

/// <summary>这条能力是否需要占用区域间移动能力位。</summary>
internal enum MovementChannelRequirement
{
    /// <summary>不占用移动通道。</summary>
    None,

    /// <summary>占用移动通道；具体边界由源区与目标区解析。</summary>
    ZoneBoundary,
}

/// <summary>
/// 世界能力目录中的一条能力。它是"世界能做的所有事情"的声明式事实来源：
/// <see cref="TransitionKind"/> 的每一个取值都必须在这里有一条对应条目，
/// 转移体通过 <see cref="ToIntent"/> 取得它必须登记的业务意图。
/// </summary>
/// <param name="CapabilityId">稳定标识，与 <see cref="Transition"/> 一一对应。</param>
/// <param name="Transition">对应的世界级转移种类。</param>
/// <param name="Owner">谁在做。</param>
/// <param name="Precondition">对应的只读 Check 族；前置条件只读、零写入。</param>
/// <param name="Atomicity">原子或可部分。</param>
/// <param name="Granularity">一只还是一批。</param>
/// <param name="Channel">是否需要占用移动能力位。</param>
/// <param name="ArrangedBy">谁在安排。</param>
/// <param name="IntentKind">必须登记的业务意图种类。</param>
/// <param name="ExpectedFactKinds">该意图承诺的事实种类；缺失即进入提交故障。</param>
internal sealed record WorldCapability(
    string CapabilityId,
    TransitionKind Transition,
    CapabilityOwner Owner,
    string Precondition,
    CapabilityAtomicity Atomicity,
    CapabilityGranularity Granularity,
    MovementChannelRequirement Channel,
    CapabilityArranger ArrangedBy,
    BusinessIntentKind IntentKind,
    IReadOnlyList<string> ExpectedFactKinds)
{
    /// <summary>把能力声明转换成转移体必须登记的业务意图。</summary>
    public BusinessIntent ToIntent(string? description = null) =>
        new(IntentKind, description ?? CapabilityId, ExpectedFactKinds);
}

/// <summary>
/// 世界能力目录（ADR-0016 A1）。它把"世界能做的事"收敛成一张可枚举、可查询的表：
/// 谁在做、谁在安排、前置条件是什么、是否占用移动能力位、必须登记什么业务意图。
///
/// 目录是声明式契约，不是运行期状态：它不持有 World，也不参与提交管线。
/// 转移体仍然自己登记意图（合成转移体可以只验证参与者/版本语义而不声明业务意图），
/// 但 World 自己的每一条公开命令都必须按目录登记，不得绕过。
/// </summary>
internal static class WorldCapabilityCatalog
{
    private static readonly FrozenDictionary<TransitionKind, WorldCapability> Entries = Build();

    /// <summary>目录中的全部能力；顺序按 <see cref="TransitionKind"/> 的声明顺序固定。</summary>
    public static IReadOnlyList<WorldCapability> All { get; } = Entries.Values
        .OrderBy(entry => (int)entry.Transition)
        .ToArray();

    /// <summary>按转移种类取能力；目录未覆盖时抛异常——目录不完整属于程序错误。</summary>
    public static WorldCapability For(TransitionKind kind) =>
        Entries.TryGetValue(kind, out var capability)
            ? capability
            : throw new InvalidOperationException($"世界能力目录缺少转移 {kind} 的条目。");

    /// <summary>按转移种类查询能力。</summary>
    public static bool TryGet(TransitionKind kind, out WorldCapability? capability) =>
        Entries.TryGetValue(kind, out capability);

    private static FrozenDictionary<TransitionKind, WorldCapability> Build()
    {
        var entries = new List<WorldCapability>
        {
            new(
                "world.seal",
                TransitionKind.Seal,
                CapabilityOwner.World,
                nameof(WorldSealValidator) + ".Validate",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.Seal,
                ["WorldSealed"]),

            new(
                "zone.bootstrap-jar-add",
                TransitionKind.BootstrapJarAdd,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckAddJar",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.BootstrapJarAdd,
                ["JarAdded"]),

            new(
                "zone.bootstrap-liquid-add",
                TransitionKind.BootstrapLiquidAdd,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckAddLiquid",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.BootstrapLiquidAdd,
                ["LiquidAdded"]),

            new(
                "zone.jar-add",
                TransitionKind.JarAdd,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckAddJar",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.JarAdd,
                ["JarAdded"]),

            new(
                "zone.jar-remove",
                TransitionKind.JarRemove,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckRemoveJar",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.JarRemove,
                ["JarRemoved"]),

            new(
                "zone.liquid-add",
                TransitionKind.LiquidAdd,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckAddLiquid",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.LiquidAdd,
                ["LiquidAdded"]),

            new(
                "zone.liquid-remove",
                TransitionKind.LiquidRemove,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckRemoveLiquidOfType",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.LiquidRemove,
                ["LiquidRemoved"]),

            new(
                "zone.jar-transfer",
                TransitionKind.JarTransfer,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckTransferJarTo",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.ZoneBoundary,
                CapabilityArranger.Host,
                BusinessIntentKind.JarTransfer,
                ["JarTransferred"]),

            new(
                "zone.liquid-transfer",
                TransitionKind.LiquidTransfer,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckTransferLiquidTo",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.ZoneBoundary,
                CapabilityArranger.Host,
                BusinessIntentKind.LiquidTransfer,
                ["LiquidTransferred"]),

            new(
                "workbench.operation",
                TransitionKind.WorkbenchOperation,
                CapabilityOwner.Workbench,
                nameof(Zone) + ".CheckWorkbenchOperation",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.WorkbenchOperation,
                ["WorkbenchOperationApplied"]),

            new(
                "world.execution-lock",
                TransitionKind.ExecutionLock,
                CapabilityOwner.World,
                "ExecutionResourceBindings.BuildLockExpansion",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.ExecutionLock,
                ["ExecutionBound"]),

            new(
                "world.execution-abort",
                TransitionKind.ExecutionAbort,
                CapabilityOwner.World,
                "ExecutionTerminalCleanup.Apply",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.ExecutionAbort,
                ["QueueCancelled"]),

            new(
                "zone.execution-deliver",
                TransitionKind.ExecutionDeliver,
                CapabilityOwner.Zone,
                nameof(Zone) + ".CheckDeliverJars",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.Deliver,
                ["ExecutionDelivered", "AttemptSucceeded", "OrderFulfilled"]),

            new(
                "zone.gate-opened",
                TransitionKind.GateOpened,
                CapabilityOwner.Zone,
                nameof(MovementChannelProcessor) + ".CheckJar + TryMoveLiquidBatch",
                CapabilityAtomicity.Partial,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.ZoneBoundary,
                CapabilityArranger.Scheduler,
                BusinessIntentKind.GateTransfer,
                ["GateOpened", "MovementProcessed"]),

            new(
                "workbench.queue-execute",
                TransitionKind.QueueExecute,
                CapabilityOwner.Workbench,
                nameof(Zone) + ".CheckWorkbenchOperation",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Scheduler,
                BusinessIntentKind.QueueExecute,
                ["QueueResultProduced"]),

            new(
                "workbench.queue-enqueue",
                TransitionKind.QueueEnqueue,
                CapabilityOwner.Workbench,
                nameof(WorkbenchOperationQueue) + ".Enqueue",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.QueueEnqueue,
                ["QueueEnqueued"]),

            new(
                "workbench.queue-result-consume",
                TransitionKind.QueueResultConsume,
                CapabilityOwner.Workbench,
                nameof(WorkbenchOperationQueue) + ".TryTakeResult",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.QueueResultConsume,
                ["QueueResultConsumed"]),

            new(
                "world.attach-workbench",
                TransitionKind.AttachWorkbench,
                CapabilityOwner.World,
                nameof(Zone) + ".CheckAttach",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.AttachWorkbench,
                ["WorkbenchAttached"]),

            new(
                "world.detach-workbench",
                TransitionKind.DetachWorkbench,
                CapabilityOwner.World,
                nameof(Zone) + ".CheckDetach",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Host,
                BusinessIntentKind.DetachWorkbench,
                ["WorkbenchDetached"]),

            new(
                "world.movement-registered",
                TransitionKind.MovementRegistered,
                CapabilityOwner.World,
                nameof(MovementChannel) + ".Enqueue",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.ZoneBoundary,
                CapabilityArranger.Scheduler,
                BusinessIntentKind.MovementRegistered,
                ["MovementRegistered"]),

            new(
                "world.movement-processed",
                TransitionKind.MovementProcessed,
                CapabilityOwner.Zone,
                nameof(MovementChannelProcessor) + ".CheckJar + TryMoveLiquidBatch",
                CapabilityAtomicity.Partial,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.ZoneBoundary,
                CapabilityArranger.Scheduler,
                BusinessIntentKind.MovementProcessed,
                ["MovementProcessed"]),

            new(
                "world.movement-result-consume",
                TransitionKind.MovementResultConsume,
                CapabilityOwner.World,
                nameof(MovementChannel) + ".TryTakeResult",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Single,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.MovementResultConsume,
                ["MovementResultConsumed"]),

            new(
                "world.resource-transfer",
                TransitionKind.ResourceTransfer,
                CapabilityOwner.Workbench,
                "ResourceTransferScript",
                CapabilityAtomicity.Atomic,
                CapabilityGranularity.Batch,
                MovementChannelRequirement.None,
                CapabilityArranger.Execution,
                BusinessIntentKind.ResourceTransfer,
                ["ResourceTransferApplied"]),
        };

        return entries.ToFrozenDictionary(entry => entry.Transition);
    }
}
