namespace AtbDuel.Characters;

/// <summary>由 Authority 分配的稳定角色资源域身份。</summary>
public readonly record struct CharacterDomainId(int Value);

/// <summary>角色资源域内部的稳定模块个体身份（创建后序号保持稳定）。</summary>
public readonly record struct ModuleInstanceId(int Value);

public enum ModuleKind
{
    Producer = 0,
    Workbench = 1,
    Order = 2,
}

public abstract class ModuleInstance
{
    private protected ModuleInstance(ModuleInstanceId id, string definitionId)
    {
        Id = id;
        DefinitionId = definitionId;
    }

    public ModuleInstanceId Id { get; }

    public string DefinitionId { get; }

    public abstract ModuleKind Kind { get; }

    /// <summary>装配关系状态：该个体是否已安装到资源域中。</summary>
    public bool Installed { get; internal set; }

    /// <summary>装配关系状态：已安装模块是否参与资源域行为。</summary>
    public bool Enabled { get; internal set; }
}

public sealed class ProducerModuleInstance : ModuleInstance
{
    internal ProducerModuleInstance(ModuleInstanceId id, ProducerModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public ProducerModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Producer;

    /// <summary>Host 侧生产累计值（距离上一次完整生产周期经过的 Tick 数）。</summary>
    public int ElapsedTicks { get; internal set; }

    /// <summary>等待交付的已生产单位数量（受定义中的缓冲容量限制）。</summary>
    public int Buffered { get; internal set; }

    /// <summary>
    /// 生产器最近一次无法继续运行的原因。相同阻塞条件持续期间会抑制重复
    /// 诊断；成功交付后会清除此原因。
    /// </summary>
    public string? RuntimeBlockReason { get; internal set; }
}

public sealed class WorkbenchModuleInstance : ModuleInstance
{
    internal WorkbenchModuleInstance(ModuleInstanceId id, WorkbenchModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public WorkbenchModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Workbench;

    /// <summary>工作台在资源运行时处于激活状态时持有的不透明后端句柄。</summary>
    public BackendModuleHandle? Handle { get; internal set; }

    /// <summary>
    /// 逻辑上已安装的配置在运行时激活失败时记录的原因。即使资源后端
    /// 无法激活其能力，该配置仍然归属明确且对用户可见。
    /// </summary>
    public string? RuntimeBlockReason { get; internal set; }
}

public sealed class OrderModuleInstance : ModuleInstance
{
    internal OrderModuleInstance(ModuleInstanceId id, OrderModuleDefinition definition)
        : base(id, definition.DefinitionId)
    {
        Definition = definition;
    }

    public OrderModuleDefinition Definition { get; }

    public override ModuleKind Kind => ModuleKind.Order;
}

public enum AssemblyChangeKind
{
    Install = 0,
    Uninstall = 1,
    Enable = 2,
    Disable = 3,
}

/// <summary>
/// 一条已提交的装配/配置变更事实。它不是游戏行动：不携带行动或锁
/// 成本；其触发来源在 DG3/Q4 明确之前保持未定义。
/// </summary>
public sealed record AssemblyChangeRecord(
    int Sequence,
    int AssemblyVersion,
    AssemblyChangeKind Kind,
    ModuleInstanceId ModuleId,
    ModuleKind ModuleKind);

public enum DomainRejectCode
{
    DomainFrozen = 0,
    ModuleNotFound = 1,
    ModuleAlreadyInstalled = 2,
    ModuleNotInstalled = 3,
    AssemblyStateUnchanged = 4,
    BackendRejected = 5,
    NotAnOrderModule = 6,
    ModuleUnavailable = 7,
    OrderInfeasible = 8,
    InvalidArgument = 9,
    OrderLifecycleRejected = 10,
    ConfigurationLocked = 11,
}

public sealed record AssemblyChangeResult(
    bool Accepted,
    DomainRejectCode? Reject,
    int AssemblyVersion,
    AssemblyChangeRecord? Record,
    string? Detail = null)
{
    public static AssemblyChangeResult Rejected(DomainRejectCode code, int version, string? detail = null)
        => new(false, code, version, null, detail);
}

/// <summary>派生监视读数的版本戳（Q6 保守默认：它不是权威事实）。</summary>
public readonly record struct ReadoutStamp(int WorldTick, int AssemblyVersion, int BackendVersion)
{
    /// <summary>由行动计划传输的不透明确定性令牌；Authority 会在执行时重新校验。</summary>
    public string Token => FormattableString.Invariant($"{WorldTick}.{AssemblyVersion}.{BackendVersion}");

    public static bool TryParse(string? token, out ReadoutStamp stamp)
    {
        stamp = default;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var worldTick) ||
            !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var assemblyVersion) ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var backendVersion) ||
            worldTick < 0 || assemblyVersion < 1 || backendVersion < 0)
        {
            return false;
        }

        stamp = new ReadoutStamp(worldTick, assemblyVersion, backendVersion);
        return true;
    }
}

/// <summary>使用监视读数令牌选定的订单行动的可执行状态。</summary>
public enum OrderActionReadiness
{
    Feasible = 0,
    SelectionRequired = 1,
    NotFound = 2,
    Unavailable = 3,
    Infeasible = 4,
    ReadoutRequired = 5,
    ReadoutStale = 6,
}

public sealed record OrderActionPreviewResult(OrderActionReadiness Readiness, int TotalJars, int PlannerCost);

public sealed record OrderActionAttemptResult(OrderActionReadiness Readiness, OrderExecutionView? Execution);

/// <summary>
/// 可替换的订单生命周期策略（Q5 待定）：决定已安装订单是否可以
/// 被尝试执行，并观察其终态结果。默认策略无状态，且不应用
/// 重复执行或消耗规则；自定义策略可在不修改内核的情况下提供这些规则。
/// </summary>
public interface IOrderLifecyclePolicy
{
    bool CanExecute(OrderModuleInstance order);

    void RecordOutcome(OrderModuleInstance order, OrderMacroOutcome outcome);
}

/// <summary>
/// 事务型角色资源域分叉的可选能力。带状态的策略必须复制自身状态，
/// 以确保废弃分支上的操作绝不会泄漏回根资源域。
/// </summary>
public interface IForkableOrderLifecyclePolicy : IOrderLifecyclePolicy
{
    IOrderLifecyclePolicy CreateFork();
}

/// <summary>Q5 缺省状态：已安装且启用的订单可执行，不消耗任何资源或次数。</summary>
public sealed class StatelessOrderLifecyclePolicy : IForkableOrderLifecyclePolicy
{
    public static StatelessOrderLifecyclePolicy Instance { get; } = new();

    public bool CanExecute(OrderModuleInstance order) => true;

    public void RecordOutcome(OrderModuleInstance order, OrderMacroOutcome outcome)
    {
    }

    public IOrderLifecyclePolicy CreateFork() => Instance;
}

public enum MonitorRefreshReason
{
    Initial = 0,
    AssemblyChanged = 1,
    WorldTickEnd = 2,
    OrderExecuted = 3,
    ResourceTransferred = 4,
}

/// <summary>
/// 派生订单监视读数：它是后端求解结果的缓存，不构成第二个权威来源。
/// 行动执行时必须再次向后端校验合法性。
/// </summary>
public sealed record OrderMonitorReadout(
    ModuleInstanceId ModuleId,
    ReadoutStamp Stamp,
    bool Feasible,
    string? ErrorCode,
    int PlannerCost,
    int TotalJars,
    ExpectedResourceView? ExpectedResource = null);

public abstract record DomainEvent(int Sequence)
{
    /// <summary>
    /// 引发此领域事件的全局内核事件 ID；由 Authority 自身触发的
    /// 变更（例如配置装配）为 null。它使领域事件与内核事件、状态事实
    /// 共享同一因果锚点。
    /// </summary>
    public int? CauseEventId { get; init; }
}

public sealed record ProducerProducedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int Amount,
    int Buffered) : DomainEvent(Sequence);

public sealed record ResourceDeliveredEvent(
    int Sequence,
    ModuleInstanceId Module,
    ProducerOutputKind OutputKind,
    ShapeId? Shape,
    LiquidKind Liquid,
    int Amount) : DomainEvent(Sequence);

public sealed record ProducerDeliveryBlockedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int Buffered,
    string Reason) : DomainEvent(Sequence);

public sealed record WorkbenchRuntimeBlockedEvent(
    int Sequence,
    ModuleInstanceId Module,
    string Reason) : DomainEvent(Sequence);

public sealed record OrderMonitorRefreshedEvent(
    int Sequence,
    ModuleInstanceId Module,
    ReadoutStamp Stamp,
    bool Feasible,
    string? ErrorCode,
    MonitorRefreshReason Reason) : DomainEvent(Sequence);

public sealed record OrderMacroCompletedEvent(
    int Sequence,
    ModuleInstanceId Module,
    OrderMacroOutcome Outcome,
    int DeliveredJars,
    int TotalJars) : DomainEvent(Sequence);

/// <summary>
/// 在订单宏边界观察到的一次阶段转换。它向资源域报告内嵌
/// 调度器的推进情况；该记录不授予权限，也不消耗资源。
/// </summary>
public sealed record OrderStageTransitionedEvent(
    int Sequence,
    ModuleInstanceId Module,
    int SchedulerTick,
    OrderExecutionStageState State,
    int StageIndex,
    string StageName,
    bool StageOk,
    int DeliveredJars,
    int TotalJars) : DomainEvent(Sequence);

public sealed record AssemblyChangedDomainEvent(
    int Sequence,
    AssemblyChangeRecord Change) : DomainEvent(Sequence);

public sealed record DomainFrozenEvent(
    int Sequence,
    string Reason) : DomainEvent(Sequence);

public enum ResourceTransferDirection
{
    /// <summary>从当前资源域转移到对方资源域的资源。</summary>
    Outgoing = 0,
    /// <summary>从对方资源域转入当前资源域的资源。</summary>
    Incoming = 1,
}

/// <summary>
/// 绑定到 prep.swap 的一次已完成跨资源域转移的拥有者私有记录。
/// 转移双方记录相同的内核起因，以便在投影中按因果关系归组。
/// 后端无法提供 JAR 快照时 MovedJars 为 null；绝不会根据
/// 液体数量或形状变化推测该值。
/// </summary>
public sealed record ResourceTransferredDomainEvent(
    int Sequence,
    CharacterDomainId Counterpart,
    ResourceTransferDirection Direction,
    int? MovedJars) : DomainEvent(Sequence);

/// <summary>
/// 允许部分提交的资源转移宏事件在故障时的结构化记录（TX-07）。
/// 不猜测后端未暴露的子步骤名称：已转移的 JAR 由前后明细快照差集给出，
/// 无法取得明细时 TransferredJarIds 为空且 UntransferredSourceJarCount 为 null。
/// 双方均记录相同因果锚点，源侧 Counterpart 为接收方，接收侧 Counterpart 为源方。
/// </summary>
public sealed record ResourceTransferFaultedDomainEvent(
    int Sequence,
    CharacterDomainId Counterpart,
    string Reason,
    int BeforeSourceVersion,
    int AfterSourceVersion,
    int BeforeTargetVersion,
    int AfterTargetVersion,
    int BeforeSourceJarCount,
    int AfterSourceJarCount,
    int BeforeTargetJarCount,
    int AfterTargetJarCount,
    IReadOnlyList<string> TransferredJarIds,
    int? UntransferredSourceJarCount,
    bool RequiresManualRecovery = true) : DomainEvent(Sequence);

public sealed record OrderMacroResult(
    bool Accepted,
    DomainRejectCode? Reject,
    string? DetailCode,
    OrderExecutionView? Execution);

/// <summary>战斗初始化时放入角色资源区的一个实体 JAR。</summary>
public sealed record CharacterInitialJar(ShapeId Shape, LiquidKind Liquid);

public sealed record CharacterDomainSetup(
    CharacterDomainId Id,
    RoleCoreDefinition Role,
    ShapeCatalog Shapes,
    IReadOnlyList<LiquidKind> ResourceAcceptedLiquids,
    int ResourceJarCapacity,
    int ResourceLiquidCapacity,
    LiquidKind InitialResourceLiquid,
    int InitialResourceLiquidCount,
    IReadOnlyList<CharacterInitialJar>? InitialJars = null)
{
    /// <summary>
    /// 默认值：容量来自公开角色属性；可接收液性默认同时包含
    /// 阴液与阳液。它们属于资源域配置，绝不是从角色的单一形状/液性
    /// 推导出的全局限制（Q2）。
    /// </summary>
    public static CharacterDomainSetup ForRole(
        CharacterDomainId id,
        RoleCoreDefinition role,
        ShapeCatalog shapes,
        IReadOnlyList<LiquidKind>? resourceAcceptedLiquids = null,
        int? resourceJarCapacity = null,
        int? resourceLiquidCapacity = null,
        LiquidKind initialResourceLiquid = LiquidKind.Empty,
        int initialResourceLiquidCount = 0,
        IReadOnlyList<CharacterInitialJar>? initialJars = null)
        => new(
            id,
            role,
            shapes,
            resourceAcceptedLiquids ?? [LiquidKind.Yin, LiquidKind.Yang],
            resourceJarCapacity ?? role.World?.ResourceZoneInitialCapacity
                ?? throw new InvalidOperationException($"Role '{role.Id}' has no resource world construct and cannot own a character domain."),
            resourceLiquidCapacity ?? role.World?.ResourceZoneInitialCapacity
                ?? throw new InvalidOperationException($"Role '{role.Id}' has no resource world construct and cannot own a character domain."),
            initialResourceLiquid,
            initialResourceLiquidCount,
            initialJars);
}
