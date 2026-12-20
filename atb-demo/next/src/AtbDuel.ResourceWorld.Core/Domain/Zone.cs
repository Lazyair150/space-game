using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 只读复核被拒绝的结构化原因。
/// 调用方按 <see cref="ZoneCheck.Kind"/> 决定控制流，不得匹配 <see cref="ZoneCheck.Reason"/> 的文字——
/// Reason 是给人看的，Kind 才是机器判据。
/// </summary>
internal enum ZoneRejectKind
{
    /// <summary>未被拒绝。</summary>
    None,

    /// <summary>该 jar 已被另一执行锁定，只有属主事务可以移动它。</summary>
    JarOccupiedByOtherExecution,

    /// <summary>其它拒绝原因（不在本区、容量不足、空槽位等）。</summary>
    Other,
}

/// <summary>只读复核结果；不携带世界变更。</summary>
internal readonly record struct ZoneCheck(bool Accepted, string? Reason, ZoneRejectKind Kind = ZoneRejectKind.None)
{
    public static ZoneCheck Accept() => new(true, null, ZoneRejectKind.None);

    public static ZoneCheck Reject(string reason) => new(false, reason, ZoneRejectKind.Other);

    public static ZoneCheck Reject(string reason, ZoneRejectKind kind) => new(false, reason, kind);
}

/// <summary>预留液体转移的只读复核结果；ConsumesReservation 是 Apply 应消费的冻结决定。</summary>
internal readonly record struct ReservedLiquidCheck(
    bool Accepted,
    string? Reason,
    bool ConsumesReservation)
{
    public static ReservedLiquidCheck Accept(bool consumesReservation) =>
        new(true, null, consumesReservation);

    public static ReservedLiquidCheck Reject(string reason) => new(false, reason, false);
}

/// <summary>
/// 世界中的一个区。工作台区把 jar 槽与液体存量委托给工作台；普通区自己持有。
/// 区自己回答“还能不能接受一只 jar / 一份散装液”，并负责把一只 jar 或一份液体
/// 单件转移到另一个区；一次调用是一个原子操作。
/// </summary>
internal sealed class Zone
{
    internal Action? Changed;

    private readonly List<Jar> _jars = [];
    private readonly Dictionary<JarId, Jar> _jarsById = [];
    private readonly ReadOnlyCollection<Jar> _jarsView;
    private readonly Dictionary<LiquidMark, int> _storedLiquids = [];
    private readonly Dictionary<(int ExecutionId, LiquidMark Type), int> _liquidReservations = [];
    private readonly int _jarCapacity;
    private readonly int _liquidCapacity;
    private readonly HashSet<LiquidMark> _acceptedLiquids;
    private readonly ReadOnlySet<LiquidMark> _acceptedLiquidsView;

    /// <summary>直接发布一次变化；只供没有提交上下文的入口使用。</summary>
    internal void NotifyChanged() => Changed?.Invoke();

    /// <summary>在提交上下文内登记变更；没有上下文时立即发布。</summary>
    private void Publish(WorldTransitionScope? scope)
    {
        if (scope is null)
        {
            NotifyChanged();
            return;
        }

        scope.MarkChanged(this);
    }

    public Zone(
        string name,
        Workbench? workbench = null,
        int jarCapacity = int.MaxValue,
        int liquidCapacity = int.MaxValue,
        IEnumerable<LiquidMark>? acceptedLiquids = null,
        bool isWorkbenchSlot = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("区名不能为空。", nameof(name));
        }

        if (jarCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(jarCapacity));
        if (liquidCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(liquidCapacity));

        Name = name;
        IsWorkbenchSlot = isWorkbenchSlot || workbench is not null;
        _jarsView = _jars.AsReadOnly();
        if (workbench is not null)
        {
            // 工作台是区的内部槽；预留账本与工作台操作由所属 Zone 统一提交。
            if (workbench.OwnerZone is not null)
                throw new InvalidOperationException("一个工作台不能同时属于多个 Zone。");
            if (workbench.OperationQueue.Count > 0)
                throw new InvalidOperationException("工作台队列还有待执行操作，不能装配。");
            if (workbench.OperationQueue.PendingResultCount > 0)
                throw new InvalidOperationException("工作台还有未消费的执行结果，不能装配。");
            Bind(workbench);
        }

        _jarCapacity = jarCapacity;
        _liquidCapacity = liquidCapacity;
        _acceptedLiquids = new HashSet<LiquidMark>(
            acceptedLiquids ?? new[] { LiquidMark.Yin, LiquidMark.Yang });
        if (_acceptedLiquids.Contains(LiquidMark.Empty))
        {
            throw new ArgumentException("接受液性不能包含空。", nameof(acceptedLiquids));
        }

        _acceptedLiquidsView = new ReadOnlySet<LiquidMark>(_acceptedLiquids);
    }

    public string Name { get; }

    /// <summary>本区是否是 Main/Secondary 工作台槽位；槽位身份不随装配状态改变。</summary>
    public bool IsWorkbenchSlot { get; }

    public Workbench? Workbench { get; private set; }

    /// <summary>
    /// 当前装配的工作台身份；空槽或普通区返回 null。身份由 Workbench 实例自身持有，
    /// 不随槽位 Generation 变化。
    /// </summary>
    public WorkbenchId? WorkbenchId => Workbench?.Id;

    /// <summary>槽位装配代次；每次成功装配或解绑递增。只用于区分同一槽位的装配轮次。</summary>
    public int Generation { get; private set; }

    /// <summary>
    /// 槽位当前状态：普通区为 NotWorkbenchSlot；Main/Secondary 在无 Workbench 时为 Empty，
    /// 有 Workbench 时为 Occupied。槽位身份不随装配状态改变。
    /// </summary>
    public SlotState Slot =>
        !IsWorkbenchSlot ? SlotState.NotWorkbenchSlot
        : Workbench is null ? SlotState.Empty
        : SlotState.Occupied;

    /// <summary>只读复核装配；不修改任何状态。</summary>
    internal SlotCheck CheckAttach(Workbench? workbench)
    {
        if (!IsWorkbenchSlot)
            return SlotCheck.Reject(SlotRejectionCode.SlotNotSlot, $"区 {Name} 不是工作台槽位。");
        if (workbench is null)
            return SlotCheck.Reject(SlotRejectionCode.InvalidArgument, "装配参数不能为空。");
        if (Workbench is not null)
            return SlotCheck.Reject(SlotRejectionCode.SlotOccupied, $"区 {Name} 已经装有工作台。");
        if (workbench.OwnerZone is not null)
            return SlotCheck.Reject(
                SlotRejectionCode.WorkbenchAlreadyOwned, "该工作台已经属于另一个区。");
        if (workbench.OperationQueue.Count > 0)
            return SlotCheck.Reject(SlotRejectionCode.QueueNotEmpty, "工作台队列还有待执行操作。");
        if (workbench.OperationQueue.PendingResultCount > 0)
            return SlotCheck.Reject(SlotRejectionCode.PendingResults, "工作台还有未消费的执行结果。");
        return SlotCheck.Accept();
    }

    /// <summary>装配工作台：校验通过后建立唯一归属并接线；拒绝零副作用。</summary>
    internal SlotCheck AttachWorkbench(Workbench workbench, WorldTransitionScope? scope = null)
    {
        var check = CheckAttach(workbench);
        if (!check.Accepted) return check;
        Bind(workbench);
        Publish(scope);
        return check;
    }

    /// <summary>只读复核卸载（策略 B）：允许保留未锁定 Jar 与未预留存量液。</summary>
    internal SlotCheck CheckDetach()
    {
        if (!IsWorkbenchSlot)
            return SlotCheck.Reject(SlotRejectionCode.SlotNotSlot, $"区 {Name} 不是工作台槽位。");
        var workbench = Workbench;
        if (workbench is null)
            return SlotCheck.Reject(SlotRejectionCode.SlotEmpty, $"区 {Name} 没有工作台。");
        if (workbench.OperationQueue.Count > 0)
            return SlotCheck.Reject(SlotRejectionCode.QueueNotEmpty, "工作台队列还有待执行操作。");
        if (workbench.OperationQueue.PendingResultCount > 0)
            return SlotCheck.Reject(SlotRejectionCode.PendingResults, "工作台还有未消费的执行结果。");
        if (ReservedLiquidCount > 0)
            return SlotCheck.Reject(SlotRejectionCode.Reservations, "区里还有未释放的执行液体预留。");
        if (workbench.Jars.Any(jar => jar.ExecutionId is not null))
            return SlotCheck.Reject(SlotRejectionCode.LockedJars, "工作台还有被执行锁定的 Jar。");
        return SlotCheck.Accept();
    }

    /// <summary>卸载工作台：解除归属与 Changed 接线；实例资源保留在实例内。</summary>
    internal SlotCheck DetachWorkbench(WorldTransitionScope? scope = null)
    {
        var check = CheckDetach();
        if (!check.Accepted) return check;
        Unbind();
        Publish(scope);
        return check;
    }

    private void Bind(Workbench workbench)
    {
        Workbench = workbench;
        workbench.OwnerZone = this;
        workbench.Changed = () => Changed?.Invoke();
        Generation++;
    }

    private void Unbind()
    {
        var workbench = Workbench!;
        workbench.Changed = null;
        workbench.OwnerZone = null;
        Workbench = null;
        Generation++;
    }

    public IReadOnlyList<Jar> Jars => Workbench?.Jars ?? _jarsView;

    public int JarCapacity => Workbench?.JarCapacity ?? _jarCapacity;

    public int LiquidCapacity => Workbench?.LiquidCapacity ?? _liquidCapacity;

    public IReadOnlySet<LiquidMark> AcceptedLiquids =>
        Workbench?.AcceptedLiquids ?? _acceptedLiquidsView;

    /// <summary>兼容单液种调用方；普通区含多种液体时返回 Empty，调用方应使用 LiquidStocks。</summary>
    public LiquidMark StoredLiquidType => Workbench?.StoredLiquidType ??
        (_storedLiquids.Count == 1 ? _storedLiquids.Keys.Single() : LiquidMark.Empty);

    /// <summary>液体总量；多液种区为所有类型之和。</summary>
    public int StoredLiquidCount => Workbench?.StoredLiquidCount ?? _storedLiquids.Values.Sum();

    /// <summary>按液种返回只读库存副本；Workbench 仍只持有其配置的单一液种。</summary>
    public IReadOnlyDictionary<LiquidMark, int> LiquidStocks =>
        Workbench is not null
            ? new ReadOnlyDictionary<LiquidMark, int>(new Dictionary<LiquidMark, int>
                { [Workbench.StoredLiquidType] = Workbench.StoredLiquidCount })
            : new ReadOnlyDictionary<LiquidMark, int>(new Dictionary<LiquidMark, int>(_storedLiquids));

    public int LiquidCount(LiquidMark type) => Workbench is not null
        ? Workbench.StoredLiquidType == type ? Workbench.StoredLiquidCount : 0
        : _storedLiquids.GetValueOrDefault(type);

    public int ReservedLiquidCountForType(LiquidMark type) => Workbench is not null
        ? Workbench.StoredLiquidType == type ? Workbench.ReservedLiquidCount : 0
        : _liquidReservations.Where(pair => pair.Key.Type == type).Sum(pair => pair.Value);

    public int ReservedLiquidCountFor(int executionId, LiquidMark type)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        return Workbench?.ReservedLiquidCountFor(executionId) ??
            _liquidReservations.GetValueOrDefault((executionId, type));
    }

    public int AvailableLiquidCountFor(LiquidMark type) =>
        Math.Max(0, LiquidCount(type) - (Workbench is not null
            ? Workbench.ReservedLiquidCount
            : _liquidReservations.Where(pair => pair.Key.Type == type).Sum(pair => pair.Value)));

    /// <summary>已被执行实例预留、其它执行不可用的散装液数量；有工作台时账本跟随工作台（R1）。</summary>
    public int ReservedLiquidCount => Workbench?.ReservedLiquidCount ?? _liquidReservations.Values.Sum();

    /// <summary>读取指定执行实例持有的预留数量；有工作台时由工作台账本回答。</summary>
    internal int ReservedLiquidCountFor(int executionId)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        return Workbench?.ReservedLiquidCountFor(executionId)
            ?? _liquidReservations.Where(pair => pair.Key.ExecutionId == executionId).Sum(pair => pair.Value);
    }

    /// <summary>返回预留归属的只读快照，供世界不变式检查使用。</summary>
    public IReadOnlyDictionary<int, int> LiquidReservationSnapshot() =>
        Workbench?.LiquidReservationSnapshot() ?? _liquidReservations
            .GroupBy(pair => pair.Key.ExecutionId)
            .ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value));

    internal IReadOnlyDictionary<(int ExecutionId, LiquidMark Type), int> LiquidReservationDetailsSnapshot() =>
        Workbench is not null
            ? Workbench.LiquidReservationSnapshot().ToDictionary(
                pair => (pair.Key, Workbench.StoredLiquidType), pair => pair.Value)
            : new Dictionary<(int ExecutionId, LiquidMark Type), int>(_liquidReservations);

    /// <summary>释放指定执行实例的全部预留；终态清理不依赖执行器镜像数量。</summary>
    internal int ReleaseAllLiquidReservations(int executionId, WorldTransitionScope? scope = null)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        int released;
        if (Workbench is not null)
        {
            released = Workbench.ReleaseAllLiquidReservations(executionId);
        }
        else
        {
            var keys = _liquidReservations.Keys.Where(key => key.ExecutionId == executionId).ToArray();
            released = 0;
            foreach (var key in keys)
            {
                released += _liquidReservations[key];
                _liquidReservations.Remove(key);
            }
            if (released == 0) return 0;
        }

        if (released > 0)
        {
            Publish(scope);
        }

        return released;
    }

    /// <summary>当前可供新执行预留/阀门移动的散装液数量。</summary>
    public int AvailableLiquidCount => Math.Max(0, StoredLiquidCount - ReservedLiquidCount);

    /// <summary>预留散装液；只检查剩余可用量，不移动液体。有工作台时写入工作台账本。</summary>
    internal bool TryReserveLiquid(
        LiquidMark type,
        int count,
        int executionId,
        WorldTransitionScope? scope = null)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (type == LiquidMark.Empty || count <= 0) return false;
        if (LiquidCount(type) < count || AvailableLiquidCountFor(type) < count) return false;

        if (Workbench is not null)
        {
            if (!Workbench.TryReserveLiquid(type, count, executionId))
            {
                return false;
            }
        }
        else
        {
            var key = (executionId, type);
            _liquidReservations[key] = _liquidReservations.GetValueOrDefault(key) + count;
        }

        Publish(scope);
        return true;
    }

    /// <summary>
    /// 按"本区当前液种"消费预留。只对工作台区有意义——工作台有单一 <c>StoredLiquidType</c>。
    /// 普通区没有单一液种，调用本重载会抛 <see cref="InvalidOperationException"/>：
    /// 解析成某个具体液种会让消费变成静默 no-op，添加则插入一条永不匹配真实液种的预留。
    /// </summary>
    internal void ConsumeReservedLiquid(int executionId, int count)
    {
        if (count <= 0) return;
        ConsumeReservedLiquid(executionId, RequireSingleLiquidType(), count);
    }

    internal void ConsumeReservedLiquid(int executionId, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (Workbench is not null)
        {
            Workbench.ConsumeReservedLiquid(executionId, count);
            return;
        }
        var key = (executionId, type);
        var remaining = _liquidReservations.GetValueOrDefault(key) - count;
        if (remaining <= 0) _liquidReservations.Remove(key);
        else _liquidReservations[key] = remaining;
    }

    /// <summary>
    /// 按"本区当前液种"添加预留。只对工作台区有意义，理由同 <see cref="ConsumeReservedLiquid(int,int)"/>。
    /// </summary>
    internal void AddReservedLiquid(int executionId, int count)
    {
        if (count <= 0) return;
        AddReservedLiquid(executionId, RequireSingleLiquidType(), count);
    }

    internal void AddReservedLiquid(int executionId, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (Workbench is not null)
        {
            Workbench.AddReservedLiquid(executionId, count);
            return;
        }
        var key = (executionId, type);
        _liquidReservations[key] = _liquidReservations.GetValueOrDefault(key) + count;
    }

    /// <summary>
    /// Check：只读复核队首工作台操作。不修改 Jar、总量、预留或版本；
    /// 接受时给出 Apply 阶段应当消费的执行自有预留数。
    /// </summary>
    internal WorkbenchOperationCheck CheckWorkbenchOperation(WorkbenchQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (Workbench is null)
            return WorkbenchOperationCheck.Rejected($"区 {Name} 没有工作台。");
        if (entry.Jar.ExecutionId != entry.ExecutionId)
            return WorkbenchOperationCheck.Rejected(
                $"jar {entry.Jar.Type} 不属执行 #{entry.ExecutionId}（可能已释放）。");
        if (!Workbench.Contains(entry.Jar))
            return WorkbenchOperationCheck.Rejected($"jar {entry.Jar.Type} 不在工作台。");
        if (!Workbench.EnabledOps(entry.Jar).Contains(entry.Operation))
            return WorkbenchOperationCheck.Rejected($"操作 {entry.Operation} 对 {entry.Jar.Type} 不可用。");

        var required = Workbench.RequiredLiquidFor(entry.Jar, entry.Operation);
        var ownedReservation = ReservedLiquidCountFor(entry.ExecutionId);
        var reservedConsumed = Math.Min(required, ownedReservation);
        if (AvailableLiquidCount < required - reservedConsumed)
            return WorkbenchOperationCheck.Rejected(
                $"液体可用量不足：需要 {required}，执行自有预留 {reservedConsumed}，未预留可用量 {AvailableLiquidCount}。");

        return WorkbenchOperationCheck.Ok(reservedConsumed);
    }

    /// <summary>
    /// Apply：消费 Check 的冻结结果，不再复核，也不再返回业务拒绝。
    /// 状态在预检后发生变化属于契约违反，抛异常交给提交故障门。
    /// </summary>
    internal WorkbenchHeadResult ApplyCheckedWorkbenchOperation(
        WorkbenchQueueEntry entry,
        int reservedLiquidConsumed,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegative(reservedLiquidConsumed);
        if (Workbench is null || !Workbench.Contains(entry.Jar) ||
            entry.Jar.ExecutionId != entry.ExecutionId)
        {
            throw new InvalidOperationException(
                $"工作台操作在预检后状态发生变化：{entry}。");
        }

        var before = entry.Jar.Type;
        if (!Workbench.TryApply(entry.Jar, entry.Operation, out var error, notify: false))
            throw new InvalidOperationException($"工作台操作在预检后失败：{error}");

        if (reservedLiquidConsumed > 0)
        {
            ConsumeReservedLiquid(entry.ExecutionId, reservedLiquidConsumed);
        }

        // WorkbenchOperation is a domain event in the V3 event contract.
        // Register only after the operation and its reservation consumption have
        // actually been applied; rejected checks must never publish this fact.
        scope?.AddFact(new WorkbenchOperationAppliedFact(
            entry.ExecutionId,
            Workbench.Id,
            entry.Jar.Id,
            entry.Operation,
            before,
            entry.Jar.Type,
            reservedLiquidConsumed));

        Publish(scope);
        return WorkbenchHeadResult.Applied(entry, before, entry.Jar.Type, reservedLiquidConsumed);
    }

    /// <summary>
    /// 同一转移内复核并执行工作台操作；失败不改变 Jar、总量或任何执行的预留。
    /// 保留给只关心“一次调用完成”的既有调用方，内部即 Check + Apply。
    /// </summary>
    internal WorkbenchHeadResult TryApplyWorkbenchOperation(
        WorkbenchQueueEntry entry,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var check = CheckWorkbenchOperation(entry);
        if (!check.Accepted)
            return WorkbenchHeadResult.Rejected(entry, check.Reason ?? "工作台操作不可执行。");
        return ApplyCheckedWorkbenchOperation(entry, check.ReservedLiquidConsumed, scope);
    }

    /// <summary>Check：只读复核能否把 jar 加入本区；不改动任何 Jar。</summary>
    internal ZoneCheck CheckAddJar(Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (IsWorkbenchSlot && Workbench is null)
            return ZoneCheck.Reject($"空槽位 {Name} 不能接收 jar。");
        return CanAcceptJar(jar)
            ? ZoneCheck.Accept()
            : ZoneCheck.Reject($"目标区 {Name} 不接受该 jar（容量或重复）。");
    }

    /// <summary>Apply：消费 Check 结果写入；状态在预检后变化属于程序错误。</summary>
    internal void ApplyAddJar(Jar jar, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!CanAcceptJar(jar)) throw new InvalidOperationException($"jar 在预检后无法加入区 {Name}。");
        AddJarCore(jar);
        Publish(scope);
    }

    internal void AddJar(Jar jar, WorldTransitionScope? scope = null)
    {
        var check = CheckAddJar(jar);
        if (!check.Accepted) throw new InvalidOperationException(check.Reason);
        ApplyAddJar(jar, scope);
    }

    private void AddJarCore(Jar jar)
    {
        if (IsWorkbenchSlot && Workbench is null)
            throw new InvalidOperationException($"空槽位 {Name} 不能接收 jar。");
        if (Workbench is not null)
        {
            Workbench.AddJar(jar);
        }
        else
        {
            _jars.Add(jar);
            _jarsById[jar.Id] = jar;
        }
    }

    private bool RemoveJarCore(Jar jar)
    {
        if (IsWorkbenchSlot && Workbench is null)
            return false;
        if (Workbench is not null)
            return Workbench.RemoveJar(jar);
        if (!_jars.Remove(jar))
            return false;
        if (_jarsById.TryGetValue(jar.Id, out var mapped) && ReferenceEquals(mapped, jar))
            _jarsById.Remove(jar.Id);
        return true;
    }

    private int RemoveJarsCore(IReadOnlySet<Jar> jars)
    {
        var removed = 0;
        for (var index = _jars.Count - 1; index >= 0; index--)
        {
            var jar = _jars[index];
            if (!jars.Contains(jar)) continue;
            _jars.RemoveAt(index);
            if (_jarsById.TryGetValue(jar.Id, out var mapped) && ReferenceEquals(mapped, jar))
                _jarsById.Remove(jar.Id);
            removed++;
        }

        return removed;
    }

    /// <summary>按稳定身份查询本区（或本区工作台）当前持有的 jar；索引由持有列表的同一方法维护。</summary>
    internal bool TryGetJar(JarId id, [NotNullWhen(true)] out Jar? jar)
    {
        if (Workbench is not null)
            return Workbench.TryGetJar(id, out jar);
        return _jarsById.TryGetValue(id, out jar);
    }

    /// <summary>目标区是否还能接受这一只 jar（空槽关闭、未持有、容量上界；ADR-0022）。</summary>
    public bool CanAcceptJar(Jar jar) => PhysicalRules.CanAcceptJar(this, jar);

    /// <summary>目标区是否还能接受一份该液性的散装液（ADR-0022）。</summary>
    public bool CanAcceptLiquid(LiquidMark type) =>
        PhysicalRules.CanAcceptLiquid(this, type, 1, LiquidCapacity, AcceptedLiquids);

    /// <summary>
    /// Check：只读复核单件 jar 转移；不改动任何区。归属冲突与旧行为一致抛异常。
    /// </summary>
    internal ZoneCheck CheckTransferJarTo(Zone target, Jar jar, int? executionId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        return PhysicalRules.CheckJarMove(this, target, jar, executionId) switch
        {
            JarMoveCheck.None => ZoneCheck.Accept(),
            JarMoveCheck.SourceSlotClosed => ZoneCheck.Reject($"源区 {Name} 是空槽位，不能移出 jar。"),
            JarMoveCheck.TargetSlotClosed => ZoneCheck.Reject($"目标区 {target.Name} 是空槽位，不能接收 jar。"),
            JarMoveCheck.SourceMissing => ZoneCheck.Reject("源区不含该 jar。"),
            JarMoveCheck.JarOccupiedByOtherExecution => ZoneCheck.Reject(
                $"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。",
                ZoneRejectKind.JarOccupiedByOtherExecution),
            JarMoveCheck.TargetCapacityReached => ZoneCheck.Reject($"目标区 {target.Name} 容量不足，放不下该 jar。"),
            var other => throw new InvalidOperationException($"未预期的 jar 移动规则结果：{other}。"),
        };
    }

    /// <summary>Apply：消费 Check 结果，不再复核；两侧静默提交后统一发布。</summary>
    internal bool ApplyTransferJarTo(Zone target, Jar jar, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(jar);
        target.AddJarCore(jar);
        if (!RemoveJarCore(jar))
        {
            target.RemoveJarCore(jar);
            throw new InvalidOperationException("jar 转移在预检后失败：源区已不含该 jar。");
        }

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    /// <summary>
    /// 把一只 jar 单件转移到目标区；目标不接受返回 false，源区不变。
    /// jar 被另一执行占用时抛异常——与 <see cref="RemoveJar"/> 同口径：
    /// Check 族只返回结构化结果，组合入口按 <see cref="ZoneRejectKind"/> 决定抛异常还是返回 false。
    /// </summary>
    internal bool TryTransferJarTo(
        Zone target,
        Jar jar,
        int? executionId = null,
        WorldTransitionScope? scope = null)
    {
        var check = CheckTransferJarTo(target, jar, executionId);
        if (!check.Accepted)
        {
            if (check.Kind == ZoneRejectKind.JarOccupiedByOtherExecution)
            {
                throw new InvalidOperationException(check.Reason ?? "jar 正被其它执行占用。");
            }

            return false;
        }

        return ApplyTransferJarTo(target, jar, scope);
    }

    /// <summary>Check：只读复核一份散装液的单件转移。</summary>
    internal ZoneCheck CheckTransferLiquidTo(Zone target, LiquidMark type)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (IsWorkbenchSlot && Workbench is null)
            return ZoneCheck.Reject($"源区 {Name} 是空槽位，不能移出散装液。");
        if (target.IsWorkbenchSlot && target.Workbench is null)
            return ZoneCheck.Reject($"目标区 {target.Name} 是空槽位，不能接收散装液。");
        if (ReferenceEquals(this, target) ||
            type == LiquidMark.Empty ||
            LiquidCount(type) == 0)
        {
            return ZoneCheck.Reject($"源区不提供 {type} 散装液。");
        }

        if (AvailableLiquidCountFor(type) < 1)
            return ZoneCheck.Reject($"源区 {Name} 的 {type} 散装液都已被预留。");
        if (!target.CanAcceptLiquid(type))
            return ZoneCheck.Reject($"目标区 {target.Name} 不接受 {type} 散装液或容量不足。");
        return ZoneCheck.Accept();
    }

    /// <summary>Apply：消费 Check 结果，不再复核。</summary>
    internal bool ApplyTransferLiquidTo(
        Zone target,
        LiquidMark type,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.TryAddLiquidCore(type, 1))
            throw new InvalidOperationException($"液体转移在预检后失败：目标区 {target.Name} 不接受 {type}。");
        if (RemoveLiquidCore(type, 1) != 1)
        {
            target.RemoveLiquidCore(type, 1);
            throw new InvalidOperationException("液体转移在预检后失败：源区已不足一份。");
        }

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    /// <summary>把一份散装液单件转移到目标区；目标不接受返回 false，源区不变。</summary>
    internal bool TryTransferLiquidTo(
        Zone target,
        LiquidMark type,
        WorldTransitionScope? scope = null)
    {
        var check = CheckTransferLiquidTo(target, type);
        return check.Accepted && ApplyTransferLiquidTo(target, type, scope);
    }

    /// <summary>Check：只读复核预留散装液转移，并冻结是否消费源执行预留。</summary>
    internal ReservedLiquidCheck CheckTransferReservedLiquidTo(
        Zone target,
        LiquidMark type,
        int executionId)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        if (IsWorkbenchSlot && Workbench is null)
            return ReservedLiquidCheck.Reject($"源区 {Name} 是空槽位，不能移出散装液。");
        if (target.IsWorkbenchSlot && target.Workbench is null)
            return ReservedLiquidCheck.Reject($"目标区 {target.Name} 是空槽位，不能接收散装液。");
        if (ReferenceEquals(this, target) ||
            type == LiquidMark.Empty ||
            LiquidCount(type) == 0 ||
            !target.CanAcceptLiquid(type))
        {
            return ReservedLiquidCheck.Reject($"源区不提供 {type} 散装液，或目标区不接受/容量不足。");
        }

        var ownedReservation = ReservedLiquidCountFor(executionId, type);
        var consumesReservation = ownedReservation > 0;
        if (!consumesReservation && AvailableLiquidCountFor(type) < 1)
            return ReservedLiquidCheck.Reject($"源区 {Name} 的 {type} 散装液都已被预留。");
        return ReservedLiquidCheck.Accept(consumesReservation);
    }

    /// <summary>Apply：消费 Check 的冻结结果，不再复核。</summary>
    internal bool ApplyTransferReservedLiquidTo(
        Zone target,
        LiquidMark type,
        int executionId,
        bool consumesReservation,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));

        if (RemoveLiquidCore(type, 1) != 1)
            throw new InvalidOperationException("液体转移在预检后失败：源区已不足一份。");
        if (!target.TryAddLiquidCore(type, 1))
        {
            TryAddLiquidCore(type, 1);
            throw new InvalidOperationException($"液体转移在预检后失败：目标区 {target.Name} 不接受 {type}。");
        }

        if (consumesReservation)
        {
            ConsumeReservedLiquid(executionId, type, 1);
        }

        target.AddReservedLiquid(executionId, type, 1);

        Publish(scope);
        target.Publish(scope);
        return true;
    }

    internal bool TryTransferReservedLiquidTo(
        Zone target,
        LiquidMark type,
        int executionId,
        out bool sourceReservationConsumed,
        WorldTransitionScope? scope = null)
    {
        var check = CheckTransferReservedLiquidTo(target, type, executionId);
        sourceReservationConsumed = check.ConsumesReservation;
        return check.Accepted &&
               ApplyTransferReservedLiquidTo(target, type, executionId, check.ConsumesReservation, scope);
    }

    /// <summary>
    /// 取"本区当前液种"。只有工作台区有单一液种；普通区按液种分账，
    /// 调用方必须显式传液种，否则无从判断。
    /// </summary>
    private LiquidMark RequireSingleLiquidType() =>
        Workbench?.StoredLiquidType ??
        throw new InvalidOperationException(
            $"区 {Name} 不是工作台区，没有单一液种；预留操作必须显式指定液性。");

    private bool TryAddLiquidCore(LiquidMark type, int count)    {
        if (IsWorkbenchSlot && Workbench is null) return false;
        if (Workbench is not null) return Workbench.TryAddLiquid(type, count, notify: false);
        if (type == LiquidMark.Empty || count <= 0) return false;
        _storedLiquids[type] = _storedLiquids.GetValueOrDefault(type) + count;
        return true;
    }

    private int RemoveLiquidCore(LiquidMark type, int count)
    {
        if (IsWorkbenchSlot && Workbench is null) return 0;
        if (Workbench is not null)
            return Workbench.StoredLiquidType == type ? Workbench.RemoveLiquid(count, notify: false) : 0;
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        var stored = _storedLiquids.GetValueOrDefault(type);
        if (count > stored) return 0;
        var remaining = stored - count;
        if (remaining == 0) _storedLiquids.Remove(type);
        else _storedLiquids[type] = remaining;
        return count;
    }

    /// <summary>Check：只读复核能否从本区移除 jar；不改动任何状态。</summary>
    internal ZoneCheck CheckRemoveJar(Jar jar, int? executionId = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
        {
            return ZoneCheck.Reject(
                $"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。",
                ZoneRejectKind.JarOccupiedByOtherExecution);
        }

        return Jars.Contains(jar)
            ? ZoneCheck.Accept()
            : ZoneCheck.Reject($"区 {Name} 中不含该 jar。");
    }

    /// <summary>Apply：消费 Check 结果移除；状态在预检后变化属于程序错误。</summary>
    internal void ApplyRemoveJar(Jar jar, WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (!RemoveJarCore(jar)) throw new InvalidOperationException($"jar 在预检后已不在区 {Name} 中。");
        Publish(scope);
    }

    internal bool RemoveJar(Jar jar, int? executionId = null, WorldTransitionScope? scope = null)
    {
        var check = CheckRemoveJar(jar, executionId);
        if (!check.Accepted)
        {
            // 控制流由结构化判据决定，不由 Reason 的文字决定。
            if (check.Kind == ZoneRejectKind.JarOccupiedByOtherExecution)
            {
                throw new InvalidOperationException(check.Reason ?? "jar 正被其它执行占用。");
            }

            return false;
        }

        ApplyRemoveJar(jar, scope);
        return true;
    }
    /// <summary>Check：只读复核批量交付的归属与位置；不改动任何 Jar。</summary>
    internal ZoneCheck CheckDeliverJars(IReadOnlyList<Jar> jars, int executionId)
    {
        ArgumentNullException.ThrowIfNull(jars);
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        var unique = new HashSet<Jar>(ReferenceEqualityComparer.Instance);
        foreach (var jar in jars)
        {
            if (jar is null ||
                !unique.Add(jar) ||
                jar.ExecutionId != executionId ||
                Jars.Count(existing => ReferenceEquals(existing, jar)) != 1)
            {
                return ZoneCheck.Reject("交付批次包含不属于本执行的 Jar 或位置已变化。");
            }
        }

        return ZoneCheck.Accept();
    }

    /// <summary>Apply：消费 Check 结果，一次性移除并解除占用；失败属于契约违反。</summary>
    internal bool ApplyDeliverJars(
        IReadOnlyList<Jar> jars,
        int executionId,
        WorldTransitionScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(jars);
        if (jars.Count == 0) return true;
        var unique = new HashSet<Jar>(jars, ReferenceEqualityComparer.Instance);
        var removed = Workbench is not null
            ? Workbench.RemoveJars(unique)
            : RemoveJarsCore(unique);
        if (removed != jars.Count)
            throw new InvalidOperationException("交付批次在预检后发生变化，无法完成一致提交。");

        foreach (var jar in jars)
        {
            jar.ExecutionId = null;
        }

        Publish(scope);
        return true;
    }

    /// <summary>批量交付：全部 Jar 归属验证通过后一次性移除并解除占用。</summary>
    internal bool TryDeliverJars(
        IReadOnlyList<Jar> jars,
        int executionId,
        WorldTransitionScope? scope = null)
    {
        var check = CheckDeliverJars(jars, executionId);
        return check.Accepted && ApplyDeliverJars(jars, executionId, scope);
    }

    /// <summary>Check：只读复核能否加入散装液；不改动任何状态。</summary>
    internal ZoneCheck CheckAddLiquid(LiquidMark type, int count)
    {
        if (type == LiquidMark.Empty || count <= 0)
        {
            return ZoneCheck.Reject("液体参数不合法。");
        }

        if (Workbench is not null)
        {
            return Workbench.CanAcceptLiquid(type, count)
                ? ZoneCheck.Accept()
                : ZoneCheck.Reject($"工作台不接受 {count} 份 {type} 液体，或容量不足。");
        }

        if (!AcceptedLiquids.Contains(type))
        {
            return ZoneCheck.Reject($"区 {Name} 不接受 {type} 散装液。");
        }

        if (count > LiquidCapacity - StoredLiquidCount)
        {
            return ZoneCheck.Reject($"区 {Name} 液体容量不足。");
        }

        return ZoneCheck.Accept();
    }

    /// <summary>Apply：消费 Check 结果写入；状态在预检后变化属于程序错误。</summary>
    internal void ApplyAddLiquid(LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        var check = CheckAddLiquid(type, count);
        if (!check.Accepted) throw new InvalidOperationException(check.Reason);

        if (Workbench is not null)
        {
            if (!Workbench.TryAddLiquid(type, count, notify: false))
            {
                throw new InvalidOperationException($"液体在预检后无法加入工作台 {Name}。");
            }
        }
        else
        {
            _storedLiquids[type] = _storedLiquids.GetValueOrDefault(type) + count;
        }

        Publish(scope);
    }

    internal bool TryAddLiquid(LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        var check = CheckAddLiquid(type, count);
        if (!check.Accepted) return false;
        ApplyAddLiquid(type, count, scope);
        return true;
    }

    /// <summary>Check：只读复核能否移除未被预留的散装液；不改动任何状态。</summary>
    internal ZoneCheck CheckRemoveLiquid(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (Workbench is null && _storedLiquids.Count > 1 && count > 0)
            return ZoneCheck.Reject($"区 {Name} 含多种液体，移除时必须指定 LiquidMark。");
        var type = Workbench?.StoredLiquidType ?? _storedLiquids.Keys.FirstOrDefault();
        return CheckRemoveLiquidOfType(type, count);
    }

    internal ZoneCheck CheckRemoveLiquidOfType(LiquidMark type, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (type == LiquidMark.Empty) return count == 0 ? ZoneCheck.Accept() : ZoneCheck.Reject("移除液种不能为空。");
        return count <= AvailableLiquidCountFor(type)
            ? ZoneCheck.Accept()
            : ZoneCheck.Reject($"区 {Name} 的 {type} 只能移除未被预留的液体。");
    }

    /// <summary>Apply：消费 Check 结果移除；状态在预检后变化属于程序错误。</summary>
    internal int ApplyRemoveLiquid(int count, WorldTransitionScope? scope = null)
    {
        var check = CheckRemoveLiquid(count);
        if (!check.Accepted) throw new InvalidOperationException(check.Reason);
        var type = Workbench?.StoredLiquidType ?? _storedLiquids.Keys.FirstOrDefault();
        return ApplyRemoveLiquidOfType(type, count, scope);
    }

    internal int ApplyRemoveLiquidOfType(LiquidMark type, int count, WorldTransitionScope? scope = null)
    {
        var check = CheckRemoveLiquidOfType(type, count);
        if (!check.Accepted) throw new InvalidOperationException(check.Reason);
        var removed = RemoveLiquidCore(type, count);
        if (removed > 0) Publish(scope);
        return removed;
    }

    internal int RemoveLiquid(int count, WorldTransitionScope? scope = null) => ApplyRemoveLiquid(count, scope);

    internal int RemoveLiquidOfType(LiquidMark type, int count, WorldTransitionScope? scope = null) => ApplyRemoveLiquidOfType(type, count, scope);
}
