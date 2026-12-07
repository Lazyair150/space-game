using System.Security.Cryptography;
using System.Text;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace FpsWorld;

/// <summary>
/// FPS 宿主连接外层战斗与角色内层 V3 World；
/// 宿主只通过公开 Runtime 发命令、读快照与观察流，不再直连 Core。
/// </summary>
public sealed class GameSession
{
    // 10 Hz Host Tick；角色只有一个液体槽，当前战前默认激活阳液。
    private const int LiquidSlotPeriodTicks = 20;
    private const int ElementJarPeriodTicks = 20;
    private const int ResourceTypeStockLimit = 6;
    private ElementKind _innateElementKind = ElementKind.Fire;
    private V3Liquid _activeLiquidSlotType = V3Liquid.Yang;
    private string _characterId = "ranger-01";
    private IReadOnlyList<string> _skillSlotAssignments = Array.AsReadOnly(new[] { "pulse" });
    private LoadoutSnapshot? _loadoutSnapshot;
    private bool _launched;
    private readonly object _sync = new();
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _ownerWork = new();
    private readonly Thread _ownerThread;
    private readonly Dictionary<string, SkillRuntime> _skills = new(StringComparer.Ordinal);
    private readonly Dictionary<V3WorkbenchId, WorkbenchPresetDefinition> _ownedWorkbenches = [];
    private readonly List<GameEventDto> _events = new();
    private readonly List<FlowFrameDto> _flowFrames = new();
    private string? _startingSkillId;
    private long _flowFrameId;
    private readonly List<string> _log = new();
    private readonly List<ActiveSkillEffectDto> _activeEffects = new();
    private long _activeEffectId = 0;
    private V3WorldSession _session = null!;
    private long _lastCommitId;
    private int _tick;
    private long _eventId;
    private const int KillsPerWave = 4;
    private const int MissionWaveCount = 3;
    private const int MissionKillGoal = KillsPerWave * MissionWaveCount;
    private int _missionKills;
    private int _pulseDeliveries;
    private bool _missionCompleted;
    private int _unlockedSkillSlots = 2;
    private int _permanentSkillSlots = 2;
    private bool _ownsBeamSkillStone;
    private SchedulerStateDto? _lastScheduler;

    /// <summary>
    /// V3 Runtime 的会话只能由创建线程访问（并发不自证安全）。
    /// 宿主的 HTTP 请求线程各不相同，因此全部入口都编组到同一个归属线程执行。
    /// </summary>
    public GameSession()
    {
        _ownerThread = new Thread(() =>
        {
            foreach (var work in _ownerWork.GetConsumingEnumerable()) work();
        })
        {
            IsBackground = true,
            Name = "fps-v3-owner",
        };
        _ownerThread.Start();
        Reset();
    }

    private void Run(Action action)
    {
        if (Thread.CurrentThread == _ownerThread) { action(); return; }

        Exception? error = null;
        using var completed = new ManualResetEventSlim();
        _ownerWork.Add(() =>
        {
            try { action(); }
            catch (Exception exception) { error = exception; }
            finally { completed.Set(); }
        });
        completed.Wait();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private T Run<T>(Func<T> action)
    {
        if (Thread.CurrentThread == _ownerThread) return action();

        T result = default!;
        Exception? error = null;
        using var completed = new ManualResetEventSlim();
        _ownerWork.Add(() =>
        {
            try { result = action(); }
            catch (Exception exception) { error = exception; }
            finally { completed.Set(); }
        });
        completed.Wait();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    public void Reset() => Run(() => ResetCore());

    private void ResetCore()
    {
        lock (_sync)
        {
            // 角色拥有功法库中的 Workbench 实例；Main / Secondary 只是装配槽位。
            // 每个配置都由 Runtime 发放独立实例身份，未装配实例仍留在角色功法库中。
            _ownedWorkbenches.Clear();
            _session?.Dispose();

            var mainPreset = WorkbenchCatalog.Require("starter-main");
            var secondaryPreset = WorkbenchCatalog.Require("starter-secondary");
            _session = V3WorldSession.Create(new V3WorldOptions(
                MainWorkbench: mainPreset.ToDefinition(),
                SecondaryWorkbench: secondaryPreset.ToDefinition()));

            var initial = _session.CaptureSnapshot();
            Register(mainPreset, ZoneOf(initial, V3Zone.Main).WorkbenchId);
            Register(secondaryPreset, ZoneOf(initial, V3Zone.Secondary).WorkbenchId);
            foreach (var preset in WorkbenchCatalog.Presets)
            {
                if (preset.Id == mainPreset.Id || preset.Id == secondaryPreset.Id) continue;
                _ownedWorkbenches[_session.CreateWorkbench(preset.ToDefinition())] = preset;
            }

            _lastCommitId = 0;
            _tick = 0;
            _activeEffectId = 0;
            _activeEffects.Clear();
            _eventId = 0;
            _missionKills = 0;
            _pulseDeliveries = 0;
            _missionCompleted = false;
            _unlockedSkillSlots = _permanentSkillSlots;
            _flowFrameId = 0;
            _startingSkillId = null;
            _events.Clear();
            _flowFrames.Clear();
            _log.Clear();
            _lastScheduler = null;
            _innateElementKind = ElementKind.Fire;
            _activeLiquidSlotType = V3Liquid.Yang;
            _characterId = "ranger-01";
            _skillSlotAssignments = Array.AsReadOnly(new[] { "pulse" });
            _loadoutSnapshot = null;
            _launched = false;
            _skills.Clear();
            foreach (var definition in SkillCatalog.StartingSkills)
            {
                var skill = CreateSkill(definition);
                if (definition.Id == "beam") skill.Unlocked = _ownsBeamSkillStone;
                _skills.Add(definition.Id, skill);
            }
            DrainCommits();
            AddLog("角色 V3 World 已准备；等待玩家完成战前构筑并确认出战。");
            AddLog($"V3 订单服务正在观察 {_skills.Count} 项技能订单；当前资源为空。");
        }
    }

    private void Register(WorkbenchPresetDefinition preset, V3WorkbenchId? id)
    {
        if (id is { } value) _ownedWorkbenches[value] = preset;
    }


    public GameStateDto Launch(LoadoutRequest request) => Run(() => LaunchCore(request));

    private GameStateDto LaunchCore(LoadoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var character = CharacterDefinition.Resolve(request.CharacterId);
        if (string.IsNullOrWhiteSpace(request.MainWorkbenchPresetId) ||
            string.IsNullOrWhiteSpace(request.SecondaryWorkbenchPresetId) ||
            string.Equals(request.MainWorkbenchPresetId, request.SecondaryWorkbenchPresetId, StringComparison.Ordinal))
            throw new ArgumentException("Main 与 Secondary 必须选择两个不同的功法配置。");
        if (request.SkillSlotAssignments is null || request.SkillSlotAssignments.Count > _permanentSkillSlots ||
            request.SkillSlotAssignments.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Count() != request.SkillSlotAssignments.Count(id => !string.IsNullOrWhiteSpace(id)))
            throw new ArgumentException($"当前角色拥有 {_permanentSkillSlots} 个技能槽；技能装配数量不能超过槽位数。");
        if (!request.SkillSlotAssignments.Contains("pulse", StringComparer.Ordinal))
            throw new ArgumentException("当前任务要求至少装配脉冲技能，以完成一次真实 Pulse Delivered。");
        foreach (var skillId in request.SkillSlotAssignments.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            // 只能装配「已拥有且已实现效果」的技能：内容定义存在不等于角色拥有（docs/14 §5.2）。
            if (!_skills.TryGetValue(skillId, out var owned) || !owned.Unlocked)
                throw new ArgumentException($"技能「{skillId}」尚未拥有或尚未解锁，不能装配到快捷栏。");
        }
        var mainPreset = WorkbenchCatalog.Presets.SingleOrDefault(item => item.Id == request.MainWorkbenchPresetId)
            ?? throw new ArgumentException("Main 功法配置不存在。");
        var secondaryPreset = WorkbenchCatalog.Presets.SingleOrDefault(item => item.Id == request.SecondaryWorkbenchPresetId)
            ?? throw new ArgumentException("Secondary 功法配置不存在。");
        if (!mainPreset.AcceptedLiquids.Contains(character.LiquidSlotType))
            throw new ArgumentException($"角色液体槽激活{character.LiquidSlotType}，Main 功法不接受该液性。");
        var characterJarShape = ElementJarMapping.ShapeFor(character.Element);
        if (!mainPreset.MainShapes.Contains(characterJarShape, StringComparer.Ordinal) &&
            !mainPreset.ExtraShapes.Contains(characterJarShape, StringComparer.Ordinal))
            throw new ArgumentException($"角色生成的{characterJarShape}形 Jar 不在 Main 功法可处理形状中。");
        // 订单可能同时用到 Main / Secondary（例如 6–8 件、多形状的中高级订单），
        // 因此按「两槽合起来的可处理形状与可接受液性」做战前校验；真实路线由 V3 Monitor 决定，
        // 战前校验只拦截那些无论怎样装配都处理不了的构筑。
        var availableShapes = mainPreset.MainShapes.Concat(mainPreset.ExtraShapes)
            .Concat(secondaryPreset.MainShapes).Concat(secondaryPreset.ExtraShapes)
            .ToHashSet(StringComparer.Ordinal);
        var availableLiquids = mainPreset.AcceptedLiquids.Concat(secondaryPreset.AcceptedLiquids)
            .ToHashSet();
        foreach (var skillId in request.SkillSlotAssignments.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            var skillDefinition = SkillCatalog.StartingSkills.Single(item => item.Id == skillId);
            if (skillDefinition.DemandLines.Any(line => !availableShapes.Contains(line.Shape)))
                throw new ArgumentException($"已装配功法无法处理技能「{skillDefinition.Name}」所需的 Jar 形状。");
            if (skillDefinition.DemandLines.Any(line => line.Liquid != V3Liquid.Empty && !availableLiquids.Contains(line.Liquid)))
                throw new ArgumentException($"已装配功法不接受技能「{skillDefinition.Name}」所需的液性。");
        }

        lock (_sync)
        {
            Reset();
            _characterId = character.Id;
            _innateElementKind = character.Element;
            _activeLiquidSlotType = character.LiquidSlotType;
            _skillSlotAssignments = Array.AsReadOnly(request.SkillSlotAssignments.ToArray());

            var mainInstanceId = InstanceOf(mainPreset.Id);
            var secondaryInstanceId = InstanceOf(secondaryPreset.Id);
            var jarShape = ElementJarMapping.ShapeFor(_innateElementKind);
            var ownedSkillIds = Array.AsReadOnly(_skills.Where(pair => pair.Value.Unlocked)
                .Select(pair => pair.Key).OrderBy(id => id, StringComparer.Ordinal).ToArray());
            var canonical = string.Join("|", 1, _characterId, mainInstanceId, mainPreset.Id,
                secondaryInstanceId, secondaryPreset.Id, _activeLiquidSlotType, _innateElementKind,
                jarShape, ElementJarPeriodTicks, LiquidSlotPeriodTicks, _unlockedSkillSlots,
                string.Join(",", ownedSkillIds), string.Join(",", _skillSlotAssignments));
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
            _loadoutSnapshot = new LoadoutSnapshot(1, _characterId, mainInstanceId, mainPreset.Id,
                secondaryInstanceId, secondaryPreset.Id, _activeLiquidSlotType.ToString(),
                ElementJarMapping.DisplayName(_innateElementKind), jarShape, ElementJarPeriodTicks,
                LiquidSlotPeriodTicks, _unlockedSkillSlots, ownedSkillIds, _skillSlotAssignments, fingerprint);

            // 初始化只读取已冻结的 Snapshot；快捷栏空位不压缩，Workbench 使用 Snapshot 中的实例身份。
            var detachMain = _session.DetachWorkbench(V3Zone.Main);
            var detachSecondary = _session.DetachWorkbench(V3Zone.Secondary);
            if (!detachMain.Accepted || !detachSecondary.Accepted)
                throw new InvalidOperationException("初始化战前功法槽失败。");
            var attachMain = _session.AttachWorkbench(V3Zone.Main, new V3WorkbenchId(Guid.Parse(mainInstanceId)));
            var attachSecondary = _session.AttachWorkbench(V3Zone.Secondary, new V3WorkbenchId(Guid.Parse(secondaryInstanceId)));
            if (!attachMain.Accepted || !attachSecondary.Accepted)
                throw new InvalidOperationException("根据 Loadout Snapshot 装配功法失败。");

            _launched = true;
            DrainCommits();
            RefreshMonitors();
            AddLog($"战前构筑已冻结：{character.Name}；Main={mainPreset.Name}；Secondary={secondaryPreset.Name}；快捷栏={string.Join(",", _skillSlotAssignments)}。");
            AddEvent("LoadoutConfirmed", "loadout", $"构筑已确认并初始化 V3 World · {fingerprint[..12]}", captureFlowFrame: false);
            return StateUnsafe();
        }
    }

    private string InstanceOf(string presetId) =>
        _ownedWorkbenches.Single(pair => pair.Value.Id == presetId).Key.ToString();

    public GameStateDto Tick(int combatKills = 0) => Run(() => TickCore(combatKills));

    private GameStateDto TickCore(int combatKills)
    {
        lock (_sync)
        {
            if (!_launched) return StateUnsafe();
            if (combatKills < 0 || combatKills > 100)
                throw new ArgumentOutOfRangeException(nameof(combatKills), "单次 Tick 上报击杀数必须在 0 到 100 之间。");
            _tick++;
            AdvanceActiveEffects();
            if (combatKills > 0)
            {
                _missionKills = Math.Min(MissionKillGoal, _missionKills + combatKills);
                AddEvent("CombatKills", "combat", $"战斗确认击败 {combatKills} 个敌对单位。", captureFlowFrame: false);
                TryCompleteMission();
            }

            GenerateResources();

            var schedulerTick = _session.AdvanceTick();
            _lastScheduler = new SchedulerStateDto(
                schedulerTick.Events,
                schedulerTick.Waiting,
                schedulerTick.Pumped,
                schedulerTick.Blocked,
                schedulerTick.BlockReasons.ToArray());
            DrainCommits();

            foreach (var slot in _skills.Values)
            {
                ObserveExecution(slot);
                ObserveFeasibility(slot);
            }

            return StateUnsafe();
        }
    }

    public StartSkillResult StartSkill(string skillId, double x, double y, double originX, double originY) =>
        Run(() => StartSkillCore(skillId, x, y, originX, originY));

    private StartSkillResult StartSkillCore(string skillId, double x, double y, double originX, double originY)
    {
        lock (_sync)
        {
            if (!_launched) return new StartSkillResult(false, "尚未确认战前构筑。", StateUnsafe());
            if (!_skills.TryGetValue(skillId, out var slot))
            {
                return new StartSkillResult(false, "不存在这项技能订单。", StateUnsafe());
            }
            if (!slot.Unlocked)
            {
                return new StartSkillResult(false, "技能石尚未解锁；先完成当前任务。", StateUnsafe());
            }
            if (!_skillSlotAssignments.Contains(skillId, StringComparer.Ordinal))
                return new StartSkillResult(false, "该技能未装配到快捷栏。", StateUnsafe());

            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(originX) || !double.IsFinite(originY) || Math.Abs(x) > 10000 || Math.Abs(y) > 10000 || Math.Abs(originX) > 10000 || Math.Abs(originY) > 10000)
            {
                return new StartSkillResult(false, "技能目标坐标无效。", StateUnsafe());
            }

            if (slot.Handle is { } runningHandle && IsRunning(runningHandle))
            {
                return new StartSkillResult(false, "该技能订单正在执行。", StateUnsafe());
            }

            // 预览只读；StartOrder 会基于当前 World 再次求解并锁定资源。
            var preview = _session.PreviewOrder(slot.Definition.ToOrderRequest());
            if (!preview.Feasible)
            {
                return new StartSkillResult(false, "订单当前不可行：资源不足或工作台无法完成该订单。", StateUnsafe());
            }

            _startingSkillId = slot.Id;
            V3CommandResult started;
            try
            {
                started = _session.StartOrder(slot.Definition.ToOrderRequest(), out var handle);
                if (started.Accepted) slot.Handle = handle;
            }
            finally
            {
                DrainCommits();
                _startingSkillId = null;
            }
            if (!started.Accepted)
            {
                return new StartSkillResult(false, "订单启动时重新求解失败；世界状态可能已经变化。", StateUnsafe());
            }

            slot.ObservedEventCount = 0;
            slot.TargetX = x;
            slot.TargetY = y;
            slot.OriginX = originX;
            slot.OriginY = originY;
            AddEvent("OrderStarted", slot.Id, $"玩家启动技能订单「{slot.Name}」；V3 已创建执行。");
            slot.LastFeasible = false;
            return new StartSkillResult(true, "订单已启动；技能将在 V3 交付完成后释放。", StateUnsafe());
        }
    }

    public WorkbenchChangeResult DetachWorkbench(string slotId) => Run(() => DetachWorkbenchCore(slotId));

    private WorkbenchChangeResult DetachWorkbenchCore(string slotId)
    {
        lock (_sync)
        {
            var slot = ResolveWorkbenchSlot(slotId);
            if (slot is null)
            {
                return new WorkbenchChangeResult(false, "未知的工作台槽位。", StateUnsafe());
            }

            var result = _session.DetachWorkbench(slot.Value);
            DrainCommits();
            if (result.Accepted)
            {
                RefreshMonitors();
                AddLog($"已从「{ZoneName(slot.Value)}」卸载功法实例；实例资源仍由原 Workbench 持有。");
            }

            return new WorkbenchChangeResult(result.Accepted, result.Message ?? "工作台卸载被 V3 拒绝。", StateUnsafe());
        }
    }

    public ResourceTransferResult TransferJarToWorkbench(string jarId, string slotId, string expectedType) =>
        Run(() => TransferJarToWorkbenchCore(jarId, slotId, expectedType));

    private ResourceTransferResult TransferJarToWorkbenchCore(string jarId, string slotId, string expectedType)
    {
        lock (_sync)
        {
            var target = ResolveWorkbenchSlot(slotId);
            if (target is null || ZoneOf(_session.CaptureSnapshot(), target.Value).WorkbenchId is not { } targetWorkbench)
                return new ResourceTransferResult(false, "目標工作台槽位为空。", StateUnsafe());

            var jar = ZoneOf(_session.CaptureSnapshot(), V3Zone.Resource).Jars
                .FirstOrDefault(candidate => string.Equals(candidate.Id.ToString(), jarId, StringComparison.OrdinalIgnoreCase));
            if (jar is null)
                return new ResourceTransferResult(false, "该 Jar 已不在资源区，请刷新后重试。", StateUnsafe());

            var actualType = TypeCode(jar.Type);
            if (!string.Equals(actualType, expectedType, StringComparison.Ordinal))
                return new ResourceTransferResult(false, "资源列表已变化；该位置不再是所选 Jar。", StateUnsafe());

            var result = _session.TransferJar(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3ResourceAddress.InWorkbench(targetWorkbench),
                jar.Id);
            DrainCommits();
            if (result.Accepted)
            {
                AddEvent("ResourceTransferred", "world", $"资源转移：{actualType} 从资源区进入{ZoneName(target.Value)}。", captureFlowFrame: false);
                RefreshMonitors();
            }
            return new ResourceTransferResult(result.Accepted, result.Message ?? (result.Accepted ? "Jar 已转移。" : "V3 拒绝转移。"), StateUnsafe());
        }
    }

    public ResourceTransferResult TransferLiquidToWorkbench(string slotId, string liquidType) =>
        Run(() => TransferLiquidToWorkbenchCore(slotId, liquidType));

    private ResourceTransferResult TransferLiquidToWorkbenchCore(string slotId, string liquidType)
    {
        lock (_sync)
        {
            var target = ResolveWorkbenchSlot(slotId);
            if (target is null || ZoneOf(_session.CaptureSnapshot(), target.Value).WorkbenchId is not { } targetWorkbench)
                return new ResourceTransferResult(false, "目标工作台槽位为空。", StateUnsafe());
            if (!Enum.TryParse<V3Liquid>(liquidType, out var type) || type == V3Liquid.Empty)
                return new ResourceTransferResult(false, "液体类型无效。", StateUnsafe());

            var result = _session.TransferLiquid(
                V3ResourceAddress.InZone(V3Zone.Resource),
                V3ResourceAddress.InWorkbench(targetWorkbench),
                type);
            DrainCommits();
            if (result.Accepted)
            {
                AddEvent("ResourceTransferred", "world", $"资源转移：1 份{LiquidLabel(type)}液从资源区进入{ZoneName(target.Value)}。", captureFlowFrame: false);
                RefreshMonitors();
            }
            return new ResourceTransferResult(result.Accepted, result.Message ?? (result.Accepted ? "液体已转移。" : "V3 拒绝转移。"), StateUnsafe());
        }
    }

    public WorkbenchChangeResult AttachWorkbench(string slotId, string workbenchId) =>
        Run(() => AttachWorkbenchCore(slotId, workbenchId));

    private WorkbenchChangeResult AttachWorkbenchCore(string slotId, string workbenchId)
    {
        lock (_sync)
        {
            var slot = ResolveWorkbenchSlot(slotId);
            if (slot is null)
            {
                return new WorkbenchChangeResult(false, "未知的工作台槽位。", StateUnsafe());
            }

            var workbench = _ownedWorkbenches.Keys.FirstOrDefault(item =>
                string.Equals(item.ToString(), workbenchId, StringComparison.OrdinalIgnoreCase));
            if (workbench == default)
            {
                return new WorkbenchChangeResult(false, "找不到这个工作台实例。", StateUnsafe());
            }

            var result = _session.AttachWorkbench(slot.Value, workbench);
            DrainCommits();
            if (result.Accepted)
            {
                RefreshMonitors();
                AddLog($"工作台 {workbench} 已装配到「{ZoneName(slot.Value)}」。");
            }

            return new WorkbenchChangeResult(result.Accepted, result.Message ?? "工作台装配被 V3 拒绝。", StateUnsafe());
        }
    }

    private static V3Zone? ResolveWorkbenchSlot(string slotId) => slotId switch
    {
        "main" => V3Zone.Main,
        "secondary" => V3Zone.Secondary,
        _ => null,
    };

    public GameStateDto State() => Run(StateUnsafe);

    private void GenerateResources()
    {
        var parts = new List<string>();
        var resource = ZoneOf(_session.CaptureSnapshot(), V3Zone.Resource);
        var stocks = resource.LiquidStocks ?? [];
        var activeStock = stocks.Where(stock => stock.Type == _activeLiquidSlotType).Sum(stock => stock.Count);

        if (_tick % LiquidSlotPeriodTicks == 0 &&
            stocks.Where(stock => stock.Count > 0).All(stock => stock.Type == _activeLiquidSlotType) &&
            activeStock < ResourceTypeStockLimit &&
            _session.AddLiquid(V3ResourceAddress.InZone(V3Zone.Resource), _activeLiquidSlotType, 1).Accepted)
            parts.Add(_activeLiquidSlotType == V3Liquid.Yin ? "1 份阴液" : "1 份阳液");

        if (_tick % ElementJarPeriodTicks == 0 && resource.Jars.Count < ResourceTypeStockLimit)
        {
            var shape = ElementJarMapping.ShapeFor(_innateElementKind);
            if (_session.AddJar(
                    V3ResourceAddress.InZone(V3Zone.Resource),
                    new V3JarType(shape, V3Liquid.Empty),
                    out _).Accepted)
            {
                parts.Add($"1 个{ElementJarMapping.DisplayName(_innateElementKind)}元素 Jar（{shape}形）");
                AddEvent("JarProduced", "resource", $"Jar 生产提交成功：{ElementJarMapping.DisplayName(_innateElementKind)}元素 · {shape}形 · 空。", captureFlowFrame: false, element: ElementJarMapping.DisplayName(_innateElementKind));
            }
        }

        DrainCommits();
        if (parts.Count > 0)
            AddEvent("ResourceGenerated", "world", $"角色内生生产：{string.Join(" + ", parts)}");
    }

    private bool TryGetExecution(V3ExecutionHandle handle, out V3ExecutionSnapshot execution)
    {
        if (_session.TryGetExecution(handle, out var snapshot) && snapshot is not null)
        {
            execution = snapshot;
            return true;
        }

        execution = null!;
        return false;
    }

    private bool IsRunning(V3ExecutionHandle handle) =>
        TryGetExecution(handle, out var execution) &&
        execution.State is not (V3ExecutionState.Delivered or V3ExecutionState.Aborted or V3ExecutionState.Failed);

    private void ObserveExecution(SkillRuntime slot)
    {
        if (slot.Handle is not { } handle || !TryGetExecution(handle, out var execution))
        {
            return;
        }

        string? deliveredShape = null;
        var events = _session.GetExecutionEvents(handle);
        while (slot.ObservedEventCount < events.Count)
        {
            var item = events[slot.ObservedEventCount++];
            if (item.Kind == "Delivered")
            {
                AttachDeliveredArtifacts(item.ExecutionId, item.DeliveredJars);
                if (item.DeliveredJars is { Count: > 0 }) deliveredShape = item.DeliveredJars[0].Shape;
            }
            AddEvent("V3:" + item.Kind, slot.Id, item.Description, captureFlowFrame: false);
        }

        if (execution.State == V3ExecutionState.Delivered)
        {
            // 只有 V3 的 Delivered 终态才会产生外部技能释放事件。
            var durationTicks = slot.Definition.DurationTicks;
            var deliveredElement = ElementJarMapping.DisplayNameFor(deliveredShape ?? slot.OutputShape);
            var releaseEventId = AddEvent(
                "SkillReleased",
                slot.Id,
                $"V3 订单交付完成，释放「{slot.Name}」（{deliveredElement}元素）；持续 {durationTicks / 10.0:0.0} 秒。",
                slot.TargetX,
                slot.TargetY,
                slot.Radius,
                slot.Width,
                slot.Length,
                slot.Damage,
                slot.OriginX,
                slot.OriginY,
                durationTicks: durationTicks,
                element: deliveredElement);
            _activeEffects.Add(new ActiveSkillEffectDto(
                ++_activeEffectId, releaseEventId, slot.Id, durationTicks, durationTicks,
                slot.TargetX, slot.TargetY, slot.Radius, slot.Width, slot.Length,
                slot.Damage, slot.OriginX, slot.OriginY, deliveredElement));
            AddLog($"技能「{slot.Name}」已由订单交付事件触发。");
            if (slot.Id == "pulse")
            {
                _pulseDeliveries = Math.Min(1, _pulseDeliveries + 1);
                TryCompleteMission();
            }
            ReplaceOrder(slot);
        }
        else if (execution.State == V3ExecutionState.Aborted)
        {
            AddEvent("OrderAborted", slot.Id, $"「{slot.Name}」订单中止；不会释放技能。");
            ReplaceOrder(slot);
        }
        else if (execution.State == V3ExecutionState.Failed)
        {
            AddEvent("OrderFailed", slot.Id, $"「{slot.Name}」订单执行失败；资源停在半成品态。");
            ReplaceOrder(slot);
        }
    }

    private void ReplaceOrder(SkillRuntime slot)
    {
        slot.Handle = null;
        slot.ObservedEventCount = 0;
        slot.LastFeasible = false;
    }

    private void RefreshMonitors()
    {
        foreach (var slot in _skills.Values)
        {
            ObserveFeasibility(slot);
        }
    }

    private void ObserveFeasibility(SkillRuntime slot)
    {
        if (slot.Handle is { } handle && IsRunning(handle))
            return;

        var feasible = _session.PreviewOrder(slot.Definition.ToOrderRequest()).Feasible;
        if (feasible == slot.LastFeasible) return;
        slot.LastFeasible = feasible;
        AddEvent(
            feasible ? "OrderBecameFeasible" : "OrderBecameInfeasible",
            slot.Id,
            feasible
                ? $"V3 观察：「{slot.Name}」订单现在可行。"
                : $"V3 观察：「{slot.Name}」订单现在不可行。");
    }

    private void TryCompleteMission()
    {
        if (_missionCompleted || _missionKills < MissionKillGoal || _pulseDeliveries < 1)
            return;

        _missionCompleted = true;
        _permanentSkillSlots = 3;
        _ownsBeamSkillStone = true;
        _unlockedSkillSlots = _permanentSkillSlots;
        if (_skills.TryGetValue("beam", out var beam))
            beam.Unlocked = true;

        AddEvent("MissionCompleted", "mission", "任务完成：三阶段边境遭遇已清除，补给线恢复。");
        AddEvent("SkillStoneUnlocked", "beam", "获得技能石：定向光束；第三技能槽已解锁。");
        AddLog("成长奖励已发放：定向光束技能石与第三技能槽。现在可以同时装配三种订单策略。");
    }

    private SkillRuntime CreateSkill(SkillDefinition definition) => new(definition);

    private GameStateDto StateUnsafe()
    {
        var snapshot = _session.CaptureSnapshot();
        var resource = ZoneOf(snapshot, V3Zone.Resource);
        var main = ZoneOf(snapshot, V3Zone.Main);

        var skills = _skills.Values.Select(slot =>
        {
            var preview = _session.PreviewOrder(slot.Definition.ToOrderRequest());
            V3ExecutionSnapshot? execution = slot.Handle is { } handle && TryGetExecution(handle, out var current)
                ? current
                : null;
            var running = execution is not null &&
                execution.State is not (V3ExecutionState.Delivered or V3ExecutionState.Aborted or V3ExecutionState.Failed);
            return new SkillStateDto(
                slot.Id,
                slot.Name,
                slot.Description,
                preview.Feasible && slot.Unlocked && !running,
                running,
                execution?.State.ToString(),
                execution?.StepCount ?? 0,
                execution?.EventCount ?? 0,
                preview.Feasible ? [] : [preview.Message ?? "订单当前不可行。"],
                slot.Radius,
                slot.Width,
                slot.Length,
                slot.Damage,
                slot.Unlocked,
                slot.Definition.Profile.Tier.ToString(),
                slot.Definition.Profile.Polarity.ToString(),
                slot.Definition.Profile.Shape,
                slot.Definition.Profile.Total,
                preview.PlannerCost,
                execution?.ActualCost ?? 0,
                slot.Definition.DemandLines
                    .Select(line => new SkillDemandDto(line.Shape, LiquidLabel(line.Liquid), line.Count))
                    .ToArray(),
                slot.Definition.EffectKind.ToString(),
                slot.Definition.FanCount,
                slot.Definition.SlowPercent,
                slot.Definition.DurationTicks);
        }).ToArray();

        var workbenchSlots = new[]
        {
            new WorkbenchSlotStateDto("main", ZoneName(V3Zone.Main), SlotStateOf(main),
                main.SlotGeneration, main.WorkbenchId?.ToString()),
            new WorkbenchSlotStateDto("secondary", ZoneName(V3Zone.Secondary), SlotStateOf(ZoneOf(snapshot, V3Zone.Secondary)),
                ZoneOf(snapshot, V3Zone.Secondary).SlotGeneration, ZoneOf(snapshot, V3Zone.Secondary).WorkbenchId?.ToString())
        };

        var workbenches = _ownedWorkbenches.Select(pair =>
        {
            var definition = pair.Value;
            var state = snapshot.Workbenches.FirstOrDefault(item => item.Id == pair.Key);
            var slotId = state?.InstalledAt switch
            {
                V3Zone.Main => "main",
                V3Zone.Secondary => "secondary",
                _ => null,
            };
            return new WorkbenchStateDto(
                pair.Key.ToString(),
                definition.Id,
                definition.Name,
                definition.Description,
                slotId,
                definition.MainShapes.ToArray(),
                definition.ExtraShapes.ToArray(),
                definition.AcceptedLiquids.Select(liquid => liquid.ToString()).ToArray(),
                definition.JarCapacity,
                definition.LiquidCapacity,
                (state?.StoredLiquidType ?? definition.StoredLiquidType).ToString(),
                state?.StoredLiquidCount ?? definition.StoredLiquidCount,
                state?.ReservedLiquidCount ?? 0,
                state?.JarCount ?? 0,
                state?.QueueCount ?? 0);
        }).ToArray();

        var missionWave = Math.Min(MissionWaveCount, _missionKills / KillsPerWave + 1);
        var missionWaveKills = _missionKills >= MissionKillGoal ? KillsPerWave : _missionKills % KillsPerWave;

        return new GameStateDto(
            _tick,
            new[] { _activeLiquidSlotType.ToString(), ElementJarMapping.DisplayName(_innateElementKind) },
            snapshot.Version,
            resource.Jars.Count(jar => !jar.IsLocked),
            resource.Jars.Count(jar => jar.IsLocked),
            main.StoredLiquidCount,
            main.AvailableLiquidCount,
            ResourceLiquidTypeSummary(resource),
            resource.StoredLiquidCount,
            resource.AvailableLiquidCount,
            resource.Jars.Select((jar, index) => new ResourceJarStateDto(
                index, jar.Id.ToString(), TypeCode(jar.Type), jar.IsLocked,
                ElementJarMapping.DisplayNameFor(jar.Type.Shape),
                jar.Type.Shape, jar.Type.Liquid.ToString())).ToArray(),
            skills,
            _events.ToArray(),
            _flowFrames.ToArray(),
            _log.TakeLast(18).ToArray(),
            _lastScheduler,
            workbenchSlots,
            workbenches,
            _activeEffects.ToArray(),
            new MissionStateDto(
                "supply-line-trial",
                "补给线试炼",
                "清除三个阶段的敌人（共 12 个），并完成一次脉冲订单交付。",
                _missionKills,
                MissionKillGoal,
                _pulseDeliveries,
                1,
                _missionCompleted,
                _unlockedSkillSlots,
                "定向光束技能石",
                _missionCompleted,
                missionWave,
                MissionWaveCount,
                missionWaveKills,
                KillsPerWave),
            ResourceLiquidStates(resource),
            _launched,
            _characterId,
            _activeLiquidSlotType.ToString(),
            _skillSlotAssignments,
            _loadoutSnapshot?.Fingerprint);
    }

    private void AdvanceActiveEffects()
    {
        for (var index = _activeEffects.Count - 1; index >= 0; index--)
        {
            var effect = _activeEffects[index];
            var remaining = effect.RemainingTicks - 1;
            if (remaining <= 0)
            {
                _activeEffects.RemoveAt(index);
                AddEvent("SkillEffectExpired", effect.SkillId, $"「{effect.SkillId}」持续效果结束。", captureFlowFrame: false);
            }
            else
            {
                _activeEffects[index] = effect with { RemainingTicks = remaining };
            }
        }
    }

    private void AddLog(string message)
    {
        _log.Add($"T{_tick:0000} · {message}");
        if (_log.Count > 60) _log.RemoveAt(0);
    }

    private long AddEvent(
        string kind,
        string skillId,
        string label,
        double x = 0,
        double y = 0,
        int radius = 0,
        int width = 0,
        int length = 0,
        int damage = 0,
        double originX = 0,
        double originY = 0,
        bool captureFlowFrame = true,
        int durationTicks = 0,
        string? element = null)
    {
        var eventId = ++_eventId;
        _events.Add(new GameEventDto(
            eventId, _tick, kind, skillId, label, x, y, radius, width, length, damage, originX, originY, durationTicks, element));
        if (_events.Count > 80) _events.RemoveAt(0);
        if (captureFlowFrame)
        {
            var snapshot = _session.CaptureSnapshot();
            var resource = ZoneOf(snapshot, V3Zone.Resource);
            var main = ZoneOf(snapshot, V3Zone.Main);
            var secondary = ZoneOf(snapshot, V3Zone.Secondary);
            _flowFrames.Add(new FlowFrameDto(
                ++_flowFrameId,
                _tick,
                kind,
                skillId,
                label,
                snapshot.Version,
                resource.Jars.Count,
                ResourceLiquidTypeSummary(resource),
                resource.StoredLiquidCount,
                resource.AvailableLiquidCount,
                main.Jars.Count,
                main.Jars.Count(jar => jar.IsLocked),
                main.StoredLiquidCount,
                main.AvailableLiquidCount,
                main.ReservedLiquidCount,
                WorkbenchOf(snapshot, main)?.QueueCount ?? 0,
                secondary.Jars.Count,
                secondary.StoredLiquidCount,
                _skills.TryGetValue(skillId, out var skill) ? SkillStateOf(skill) : null,
                _skills.TryGetValue(skillId, out var monitorSkill) &&
                    _session.PreviewOrder(monitorSkill.Definition.ToOrderRequest()).Feasible,
                ResourceLiquids: ResourceLiquidStates(resource)));
            TrimFlowFrames();
        }
        AddLog(label);
        return eventId;
    }

    private string? SkillStateOf(SkillRuntime slot) =>
        slot.Handle is { } handle && TryGetExecution(handle, out var execution)
            ? execution.State.ToString()
            : null;

    private void DrainCommits()
    {
        foreach (var commit in _session.GetCommits(_lastCommitId, 256))
        {
            _lastCommitId = commit.CommitId;
            OnCommit(commit);
        }
    }

    private void OnCommit(V3CommitRecord commit)
    {
        var zones = commit.Zones?.Select(zone => ToFlowZoneSnapshot(zone, commit.Workbenches)).ToArray();
        var resource = commit.Zones?.ElementAtOrDefault(0);
        var main = commit.Zones?.ElementAtOrDefault(1);
        var secondary = commit.Zones?.ElementAtOrDefault(2);
        var skillId = _startingSkillId
            ?? SkillIdForExecution(commit.ExecutionId)
            ?? (commit.ExecutionId is null ? "world" : $"execution-{commit.ExecutionId}");
        var kind = commit.Transition switch
        {
            "JarTransfer" or "LiquidTransfer" => "ResourceTransferred",
            "ExecutionLock" => "V3:Locked",
            "GateOpened" => "V3:GateOpened",
            "QueueExecute" => "V3:OperationApplied",
            "ExecutionDeliver" => "V3:Delivered",
            "ExecutionAbort" => "V3:Aborted",
            "QueueEnqueue" => "V3:QueueEnqueued",
            "QueueResultConsume" => "V3:QueueResultConsumed",
            "AttachWorkbench" => "V3:WorkbenchAttached",
            "DetachWorkbench" => "V3:WorkbenchDetached",
            _ => "V3Commit:" + commit.Transition
        };
        var factText = commit.Facts.Count == 0 ? "无额外事实" : string.Join("、", commit.Facts);
        var mainWorkbenchQueue = commit.Workbenches?.FirstOrDefault(item => item.InstalledAt == V3Zone.Main)?.QueueCount ?? 0;
        _flowFrames.Add(new FlowFrameDto(
            ++_flowFrameId,
            _tick,
            kind,
            skillId,
            $"V3 提交 C{commit.CommitId}：{commit.Transition} · {factText}",
            commit.WorldVersion,
            resource?.Jars.Count ?? 0,
            resource is null ? "Empty" : ResourceLiquidTypeSummary(resource),
            resource?.StoredLiquidCount ?? 0,
            resource?.AvailableLiquidCount ?? 0,
            main?.Jars.Count ?? 0,
            main?.Jars.Count(jar => jar.IsLocked) ?? 0,
            main?.StoredLiquidCount ?? 0,
            main?.AvailableLiquidCount ?? 0,
            main?.ReservedLiquidCount ?? 0,
            mainWorkbenchQueue,
            secondary?.Jars.Count ?? 0,
            secondary?.StoredLiquidCount ?? 0,
            commit.ExecutionId is null ? null : commit.Transition,
            null,
            commit.CommitId,
            commit.Transition,
            commit.ExecutionId,
            commit.Facts,
            zones,
            commit.SnapshotCaptureFailed,
            ResourceLiquids: resource is null ? null : ResourceLiquidStates(resource)));
        TrimFlowFrames();
    }

    private string? SkillIdForExecution(int? executionId)
    {
        if (executionId is not { } id) return null;
        foreach (var slot in _skills.Values)
        {
            if (slot.Handle is { } handle && TryGetExecution(handle, out var execution) &&
                execution.ExecutionId == id)
                return slot.Id;
        }

        return null;
    }

    private FlowZoneSnapshotDto ToFlowZoneSnapshot(
        V3ZoneSnapshot zone,
        IReadOnlyList<V3WorkbenchSnapshot>? workbenches)
    {
        var workbenchState = zone.WorkbenchId is { } workbenchId
            ? workbenches?.FirstOrDefault(item => item.Id == workbenchId)
            : null;
        var workbench = workbenchState is null
            ? null
            : new FlowWorkbenchSnapshotDto(
                workbenchState.MainShapes,
                workbenchState.ExtraShapes,
                workbenchState.AcceptedLiquids.Select(LiquidLabel).ToArray(),
                (workbenchState.Queue ?? []).Select(entry => new FlowQueueEntrySnapshotDto(
                    entry.ExecutionId,
                    entry.Operation,
                    entry.JarShape,
                    LiquidLabel(entry.JarLiquid),
                    entry.JarExecutionId)).ToArray(),
                workbenchState.PendingResultCount,
                0);
        return new FlowZoneSnapshotDto(
            ZoneId(zone.Zone),
            ZoneName(zone.Zone),
            zone.JarCapacity,
            zone.LiquidCapacity,
            LiquidLabel(zone.StoredLiquidType),
            zone.StoredLiquidCount,
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount,
            zone.Jars.Count,
            zone.Jars.Select((jar, position) => new FlowJarSnapshotDto(
                jar.Id.ToString(), position, jar.Type.Shape, LiquidLabel(jar.Type.Liquid),
                jar.LockedExecutionId, ElementJarMapping.DisplayNameFor(jar.Type.Shape))).ToArray(),
            (zone.Reservations ?? []).Select(item => new FlowReservationSnapshotDto(item.ExecutionId, item.Count)).ToArray(),
            workbench,
            zone.Version,
            zone.LiquidStocks?.Select(stock => new ResourceLiquidStateDto(
                stock.Type.ToString(), stock.Count, stock.ReservedCount, stock.AvailableCount)).ToArray());
    }

    private static string ResourceLiquidTypeSummary(V3ZoneSnapshot zone)
    {
        var stocks = (zone.LiquidStocks ?? []).Where(stock => stock.Count > 0).ToArray();
        return stocks.Length switch
        {
            0 => V3Liquid.Empty.ToString(),
            1 => stocks[0].Type.ToString(),
            _ => "Mixed"
        };
    }

    private static IReadOnlyList<ResourceLiquidStateDto> ResourceLiquidStates(V3ZoneSnapshot zone) =>
        (zone.LiquidStocks ?? []).OrderBy(stock => stock.Type).Select(stock => new ResourceLiquidStateDto(
            stock.Type.ToString(), stock.Count,
            stock.ReservedCount,
            stock.AvailableCount)).ToArray();

    private static string LiquidLabel(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Yang => "阳",
        V3Liquid.Yin => "阴",
        _ => "空"
    };

    private static string TypeCode(V3JarType type) => $"{type.Shape}/{type.Liquid}";

    private static string SlotStateOf(V3ZoneSnapshot zone) => zone.WorkbenchId is null ? "Empty" : "Occupied";

    private static string ZoneName(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "资源区",
        V3Zone.Main => "主工作台区",
        V3Zone.Secondary => "从工作台区",
        _ => "订单区",
    };

    private static string ZoneId(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "resource",
        V3Zone.Main => "main",
        V3Zone.Secondary => "secondary",
        _ => "order",
    };

    private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) =>
        snapshot.Zones.Single(item => item.Zone == zone);

    private static V3WorkbenchSnapshot? WorkbenchOf(V3WorldSnapshot snapshot, V3ZoneSnapshot zone) =>
        zone.WorkbenchId is { } id ? snapshot.Workbenches.FirstOrDefault(item => item.Id == id) : null;

    private void AttachDeliveredArtifacts(int? executionId, IReadOnlyList<V3DeliveredJar>? jars)
    {
        if (executionId is not { } id || jars is null) return;
        var index = _flowFrames.FindLastIndex(frame =>
            frame.Kind == "V3:Delivered" && frame.ExecutionId == id);
        if (index < 0) return;

        var delivered = jars.Select((jar, position) => new FlowJarSnapshotDto(
            jar.Id.ToString(), position,
            jar.Shape,
            LiquidLabel(jar.Liquid),
            null,
            ElementJarMapping.DisplayNameFor(jar.Shape))).ToArray();
        var current = _flowFrames[index];
        _flowFrames[index] = current with
        {
            DeliveredJars = delivered,
            Label = current.Label + " · 交付产物：" +
                string.Join("、", delivered.Select(jar => jar.Shape + (jar.Liquid == "空" ? "" : "·" + jar.Liquid)))
        };
    }

    private void TrimFlowFrames()
    {
        if (_flowFrames.Count > 160) _flowFrames.RemoveAt(0);
    }

    private sealed class SkillRuntime(SkillDefinition definition)
    {
        public SkillDefinition Definition { get; } = definition;
        public string Id { get; } = definition.Id;
        public string Name { get; } = definition.Name;
        public string Description { get; } = definition.Description;
        public string OutputShape { get; } = definition.OutputShape;
        public int Radius { get; } = definition.Radius;
        public int Width { get; } = definition.Width;
        public int Length { get; } = definition.Length;
        public int Damage { get; } = definition.Damage;
        public V3OrderType OrderType { get; } = definition.OrderType;
        public bool Unlocked { get; set; } = definition.InitiallyUnlocked;
        public V3ExecutionHandle? Handle { get; set; }
        public int ObservedEventCount { get; set; }
        public bool LastFeasible { get; set; }
        public double TargetX { get; set; }
        public double TargetY { get; set; }
        public double OriginX { get; set; }
        public double OriginY { get; set; }
    }
}

public sealed record SkillTargetDto(double X, double Y, double OriginX, double OriginY);

public sealed record StartSkillResult(bool Started, string Message, GameStateDto State);

/// <summary>一条订单需求：形状 × 液性 × 件数。液性用「空/阴/阳」，不是元素标签。</summary>
public sealed record SkillDemandDto(string Shape, string Liquid, int Count);

/// <summary>
/// 战斗 HUD 的一张技能订单投影。<see cref="PredictedCost"/> 是预览给出的逻辑代价（预测，界面标「预计」）；
/// <see cref="ActualCost"/> 是执行已发生事件的代价合计（事实，界面标「实际」）。两者是两套口径，
/// 不得互相冒充（ADR-0008 V8）。
/// </summary>
public sealed record SkillStateDto(
    string Id,
    string Name,
    string Description,
    bool Feasible,
    bool Running,
    string? ExecutionState,
    int StepCount,
    int EventCount,
    IReadOnlyList<string> Missing,
    int Radius,
    int Width,
    int Length,
    int Damage,
    bool Unlocked = true,
    string Tier = "Low",
    string Polarity = "Neutral",
    string PrimaryShape = "",
    int TotalJars = 0,
    int PredictedCost = 0,
    int ActualCost = 0,
    IReadOnlyList<SkillDemandDto>? Demand = null,
    string EffectKind = "Circle",
    int FanCount = 0,
    int SlowPercent = 0,
    int DurationTicks = 0);

public sealed record FlowFrameDto(
    long Id,
    int Tick,
    string Kind,
    string SkillId,
    string Label,
    int WorldVersion,
    int ResourceJarCount,
    string ResourceLiquidType,
    int ResourceLiquidCount,
    int AvailableResourceLiquid,
    int MainJarCount,
    int MainOccupiedJarCount,
    int MainStoredLiquid,
    int MainAvailableLiquid,
    int MainReservedLiquid,
    int MainQueueCount,
    int SecondaryJarCount,
    int SecondaryStoredLiquid,
    string? ExecutionState,
    bool? MonitorFeasible,
    long? CommitId = null,
    string? Transition = null,
    int? ExecutionId = null,
    IReadOnlyList<string>? Facts = null,
    IReadOnlyList<FlowZoneSnapshotDto>? Zones = null,
    bool SnapshotCaptureFailed = false,
    IReadOnlyList<FlowJarSnapshotDto>? DeliveredJars = null,
    IReadOnlyList<ResourceLiquidStateDto>? ResourceLiquids = null,
    bool IsLaunched = false,
    string CharacterId = "ranger-01",
    string ActiveLiquidType = "Yang",
    IReadOnlyList<string>? SkillSlotAssignments = null,
    string? LoadoutFingerprint = null);

public sealed record FlowZoneSnapshotDto(
    string Id,
    string Name,
    int JarCapacity,
    int LiquidCapacity,
    string LiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int AvailableLiquidCount,
    int JarCount,
    IReadOnlyList<FlowJarSnapshotDto> Jars,
    IReadOnlyList<FlowReservationSnapshotDto> LiquidReservations,
    FlowWorkbenchSnapshotDto? Workbench,
    int ZoneVersion,
    IReadOnlyList<ResourceLiquidStateDto>? LiquidStocks = null);

public sealed record FlowJarSnapshotDto(string JarId, int Position, string Shape, string Liquid, int? ExecutionId, string Element);
public sealed record FlowReservationSnapshotDto(int ExecutionId, int Count);
public sealed record FlowQueueEntrySnapshotDto(int ExecutionId, string Operation, string JarShape, string JarLiquid, int? JarExecutionId);
public sealed record FlowWorkbenchSnapshotDto(
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    IReadOnlyList<FlowQueueEntrySnapshotDto> Queue,
    int PendingResultCount,
    long QueueVersion);

public sealed record GameEventDto(
    long Id,
    int Tick,
    string Kind,
    string SkillId,
    string Label,
    double X,
    double Y,
    int Radius,
    int Width,
    int Length,
    int Damage,
    double OriginX,
    double OriginY,
    int DurationTicks = 0,
    string? Element = null);

public sealed record ActiveSkillEffectDto(
    long Id,
    long ReleaseEventId,
    string SkillId,
    int RemainingTicks,
    int DurationTicks,
    double X,
    double Y,
    int Radius,
    int Width,
    int Length,
    int Damage,
    double OriginX,
    double OriginY,
    string Element);

public sealed record SchedulerStateDto(
    int Events,
    int Waiting,
    int Pumped,
    bool Blocked,
    IReadOnlyList<string> BlockReasons);

public sealed record WorkbenchChangeResult(bool Accepted, string Message, GameStateDto State);

public sealed record ResourceTransferResult(bool Accepted, string Message, GameStateDto State);

public sealed record ResourceJarStateDto(int Index, string JarId, string Type, bool Occupied, string Element, string Shape = "", string Liquid = "Empty");
public sealed record ResourceLiquidStateDto(string Type, int Count, int ReservedCount, int AvailableCount);

public sealed record WorkbenchSlotStateDto(
    string Id,
    string Name,
    string State,
    int Generation,
    string? WorkbenchId);

public sealed record WorkbenchStateDto(
    string Id,
    string CatalogId,
    string Name,
    string Description,
    string? SlotId,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    int JarCapacity,
    int LiquidCapacity,
    string StoredLiquidType,
    int StoredLiquidCount,
    int ReservedLiquidCount,
    int JarCount,
    int QueueCount);

public sealed record GameStateDto(
    int Tick,
    IReadOnlyList<string> InnateAttributes,
    int WorldVersion,
    int FreeJars,
    int ReservedJars,
    int StoredLiquid,
    int AvailableLiquid,
    string ResourceLiquidType,
    int ResourceLiquidCount,
    int AvailableResourceLiquid,
    IReadOnlyList<ResourceJarStateDto> ResourceJars,
    IReadOnlyList<SkillStateDto> Skills,
    IReadOnlyList<GameEventDto> Events,
    IReadOnlyList<FlowFrameDto> FlowFrames,
    IReadOnlyList<string> Log,
    SchedulerStateDto? Scheduler,
    IReadOnlyList<WorkbenchSlotStateDto> WorkbenchSlots,
    IReadOnlyList<WorkbenchStateDto> Workbenches,
    IReadOnlyList<ActiveSkillEffectDto> ActiveEffects,
    MissionStateDto Mission,
    IReadOnlyList<ResourceLiquidStateDto>? ResourceLiquids = null,
    bool IsLaunched = false,
    string CharacterId = "ranger-01",
    string ActiveLiquidType = "Yang",
    IReadOnlyList<string>? SkillSlotAssignments = null,
    string? LoadoutFingerprint = null);

public sealed record MissionStateDto(
    string Id,
    string Title,
    string Description,
    int Kills,
    int KillGoal,
    int PulseDeliveries,
    int PulseGoal,
    bool Completed,
    int UnlockedSkillSlots,
    string Reward,
    bool RewardClaimed,
    int Wave,
    int WaveCount,
    int WaveKills,
    int WaveKillGoal);