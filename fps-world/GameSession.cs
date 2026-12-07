using JarSystem.V3.Core.Domain;
using System.Security.Cryptography;
using System.Text;
using JarSystem.V3.Core.Solving;
using V3Monitor = JarSystem.V3.Core.Solving.Monitor;

namespace FpsWorld;

/// <summary>
/// FPS 宿主连接外层战斗与角色内层 V3 World；
/// V3 Core 负责内层资源、功法工作区、订单可行性、执行和交付。
/// </summary>
public sealed class GameSession
{
    // 10 Hz Host Tick；角色只有一个液体槽，当前战前默认激活阳液。
    private const int LiquidSlotPeriodTicks = 20;
    private const int ElementJarPeriodTicks = 20;
    private const int ResourceTypeStockLimit = 6;
    private ElementKind _innateElementKind = ElementKind.Fire;
    private LiquidMark _activeLiquidSlotType = LiquidMark.Yang;
    private string _characterId = "ranger-01";
    private IReadOnlyList<string> _skillSlotAssignments = Array.AsReadOnly(new[] { "pulse" });
    private LoadoutSnapshot? _loadoutSnapshot;
    private bool _launched;
    private readonly object _sync = new();
    private readonly Dictionary<string, SkillRuntime> _skills = new(StringComparer.Ordinal);
    private readonly Dictionary<WorkbenchId, Workbench> _ownedWorkbenchInstances = [];
    private readonly Dictionary<WorkbenchId, WorkbenchPresetDefinition> _workbenchPresetByInstance = [];
    private readonly List<GameEventDto> _events = new();
    private readonly List<FlowFrameDto> _flowFrames = new();
    private IDisposable? _commitSubscription;
    private string? _startingSkillId;
    private long _flowFrameId;
    private readonly List<string> _log = new();
    private readonly List<ActiveSkillEffectDto> _activeEffects = new();
    private long _activeEffectId = 0;
    private World _world = null!;
    private WorldScheduler _scheduler = null!;
    private int _tick;
    private long _eventId;
    private const int KillsPerWave = 4;
    private const int MissionWaveCount = 3;
    private const int MissionKillGoal = KillsPerWave * MissionWaveCount;
    private int _missionKills;
    private int _pulseDeliveries;
    private bool _missionCompleted;
    private int _unlockedSkillSlots = 1;
    private int _permanentSkillSlots = 1;
    private bool _ownsBeamSkillStone;
    private SchedulerStateDto? _lastScheduler;

    public GameSession() => Reset();

    public void Reset()
    {
        lock (_sync)
        {
            // 角色拥有功法库中的 Workbench 实例；Main / Secondary 只是装配槽位。
            // 每个配置都创建独立实例身份，未装配实例仍留在角色功法库中。
            _ownedWorkbenchInstances.Clear();
            _workbenchPresetByInstance.Clear();
            foreach (var preset in WorkbenchCatalog.Presets)
            {
                var instance = preset.CreateInstance();
                _ownedWorkbenchInstances.Add(instance.Id, instance);
                _workbenchPresetByInstance.Add(instance.Id, preset);
            }
            var main = _ownedWorkbenchInstances.Single(pair =>
                _workbenchPresetByInstance[pair.Key].Id == "starter-main").Value;
            var secondary = _ownedWorkbenchInstances.Single(pair =>
                _workbenchPresetByInstance[pair.Key].Id == "starter-secondary").Value;

            _commitSubscription?.Dispose();
            _world = new World(main, secondary);
            var sealedWorld = _world.Seal();
            if (!sealedWorld.Accepted)
            {
                throw new InvalidOperationException($"FPS 世界初始化失败：{sealedWorld.Message}");
            }

            _scheduler = new WorldScheduler(_world);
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
            _activeLiquidSlotType = LiquidMark.Yang;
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
            _commitSubscription = _world.ObserveCommits(OnWorldCommitted);
            AddLog("角色 V3 World 已准备；等待玩家完成战前构筑并确认出战。");
            AddLog("V3 订单求解器正在观察两项技能订单；当前资源为空。");
        }
    }


    public GameStateDto Launch(LoadoutRequest request)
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
        if (request.SkillSlotAssignments.Any(id => !string.IsNullOrWhiteSpace(id) && id is not ("pulse" or "beam")) ||
            request.SkillSlotAssignments.Contains("beam", StringComparer.Ordinal) && !_ownsBeamSkillStone)
            throw new ArgumentException("快捷栏只能装配角色已拥有且已实现的技能石。");
        var mainPreset = WorkbenchCatalog.Presets.SingleOrDefault(item => item.Id == request.MainWorkbenchPresetId)
            ?? throw new ArgumentException("Main 功法配置不存在。");
        var secondaryPreset = WorkbenchCatalog.Presets.SingleOrDefault(item => item.Id == request.SecondaryWorkbenchPresetId)
            ?? throw new ArgumentException("Secondary 功法配置不存在。");
        if (!mainPreset.AcceptedLiquids.Contains(character.LiquidSlotType))
            throw new ArgumentException($"角色液体槽激活{character.LiquidSlotType}，Main 功法不接受该液性。");
        if (request.SkillSlotAssignments.Contains("beam", StringComparer.Ordinal) &&
            !secondaryPreset.AcceptedLiquids.Contains(character.LiquidSlotType))
            throw new ArgumentException($"角色液体槽激活{character.LiquidSlotType}，Beam 所需的 Secondary 功法不接受该液性。");
        var characterJarShape = ElementJarMapping.ShapeFor(character.Element).Value;
        if (!mainPreset.MainShapes.Contains(characterJarShape, StringComparer.Ordinal) &&
            !mainPreset.ExtraShapes.Contains(characterJarShape, StringComparer.Ordinal))
            throw new ArgumentException($"角色生成的{characterJarShape}形 Jar 不在 Main 功法可处理形状中。");
        foreach (var skillId in request.SkillSlotAssignments.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            var skillDefinition = SkillCatalog.StartingSkills.Single(item => item.Id == skillId);
            var targetPreset = skillId == "beam" ? secondaryPreset : mainPreset;
            var targetShapes = targetPreset.MainShapes.Concat(targetPreset.ExtraShapes).ToHashSet(StringComparer.Ordinal);
            if (skillDefinition.DemandLines.Any(line => !targetShapes.Contains(line.Shape.Value)))
                throw new ArgumentException($"{targetPreset.Name} 不包含技能「{skillDefinition.Name}」所需的 Jar 形状。");
        }

        lock (_sync)
        {
            Reset();
            _characterId = character.Id;
            _innateElementKind = character.Element;
            _activeLiquidSlotType = character.LiquidSlotType;
            _skillSlotAssignments = Array.AsReadOnly(request.SkillSlotAssignments.ToArray());

            var mainInstance = _ownedWorkbenchInstances.Values.Single(item =>
                _workbenchPresetByInstance[item.Id].Id == mainPreset.Id);
            var secondaryInstance = _ownedWorkbenchInstances.Values.Single(item =>
                _workbenchPresetByInstance[item.Id].Id == secondaryPreset.Id);
            var mainInstanceId = mainInstance.Id.ToString();
            var secondaryInstanceId = secondaryInstance.Id.ToString();
            var jarShape = ElementJarMapping.ShapeFor(_innateElementKind).Value;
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
            var snapshotMainInstance = _ownedWorkbenchInstances.Values.Single(item =>
                item.Id.ToString() == _loadoutSnapshot.MainWorkbenchInstanceId);
            var snapshotSecondaryInstance = _ownedWorkbenchInstances.Values.Single(item =>
                item.Id.ToString() == _loadoutSnapshot.SecondaryWorkbenchInstanceId);
            var mainSlot = _world.Main;
            var secondarySlot = _world.Secondary;
            var detachMain = _world.TryDetachWorkbench(mainSlot);
            var detachSecondary = _world.TryDetachWorkbench(secondarySlot);
            if (!detachMain.Accepted || !detachSecondary.Accepted)
                throw new InvalidOperationException("初始化战前功法槽失败。");
            var attachMain = _world.TryAttachWorkbench(mainSlot, snapshotMainInstance);
            var attachSecondary = _world.TryAttachWorkbench(secondarySlot, snapshotSecondaryInstance);
            if (!attachMain.Accepted || !attachSecondary.Accepted)
                throw new InvalidOperationException("根据 Loadout Snapshot 装配功法失败。");

            _launched = true;
            RefreshMonitors();
            AddLog($"战前构筑已冻结：{character.Name}；Main={mainPreset.Name}；Secondary={secondaryPreset.Name}；快捷栏={string.Join(",", _skillSlotAssignments)}。");
            AddEvent("LoadoutConfirmed", "loadout", $"构筑已确认并初始化 V3 World · {fingerprint[..12]}", captureFlowFrame: false);
            return StateUnsafe();
        }
    }

    public GameStateDto Tick(int combatKills = 0)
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

            var schedulerTick = _scheduler.Tick();
            _lastScheduler = new SchedulerStateDto(
                schedulerTick.Events,
                schedulerTick.Waiting,
                schedulerTick.Pumped,
                schedulerTick.Blocked,
                schedulerTick.BlockReasons.ToArray());

            foreach (var slot in _skills.Values)
            {
                ObserveExecution(slot);
                slot.Monitor.RunTick();
                ObserveFeasibility(slot);
            }

            return StateUnsafe();
        }
    }

    public StartSkillResult StartSkill(string skillId, double x, double y, double originX, double originY)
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

            if (slot.Execution is not null &&
                slot.Execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
            {
                return new StartSkillResult(false, "该技能订单正在执行。", StateUnsafe());
            }

            // Monitor 的可行读出用于 UI；TryStart 会基于当前 World 再次求解并锁定资源。
            slot.Monitor.RunTick();
            if (!slot.Monitor.Readout(slot.Order).Feasible)
            {
                return new StartSkillResult(false, "订单当前不可行：资源不足或工作台无法完成该订单。", StateUnsafe());
            }

            _startingSkillId = slot.Id;
            Execution? execution;
            bool started;
            try
            {
                started = _scheduler.TryStart(slot.Order, out execution);
            }
            finally
            {
                _startingSkillId = null;
            }
            if (!started || execution is null)
            {
                slot.Monitor.RunTick();
                return new StartSkillResult(false, "订单启动时重新求解失败；世界状态可能已经变化。", StateUnsafe());
            }

            slot.Execution = execution;
            slot.ObservedEventCount = 0;
            slot.TargetX = x;
            slot.TargetY = y;
            slot.OriginX = originX;
            slot.OriginY = originY;
            AddEvent("OrderStarted", slot.Id, $"玩家启动技能订单「{slot.Name}」；V3 已创建执行。");
            slot.Monitor.RunTick();
            slot.LastFeasible = false;
            return new StartSkillResult(true, "订单已启动；技能将在 V3 交付完成后释放。", StateUnsafe());
        }
    }

    public WorkbenchChangeResult DetachWorkbench(string slotId)
    {
        lock (_sync)
        {
            var slot = ResolveWorkbenchSlot(slotId);
            if (slot is null)
            {
                return new WorkbenchChangeResult(false, "未知的工作台槽位。", StateUnsafe());
            }

            var result = _world.TryDetachWorkbench(slot);
            if (result.Accepted)
            {
                RefreshMonitors();
                AddLog($"已从「{slot.Name}」卸载功法实例；实例资源仍由原 Workbench 持有。");
            }

            return new WorkbenchChangeResult(result.Accepted, result.Message ?? "工作台卸载被 V3 拒绝。", StateUnsafe());
        }
    }

    public ResourceTransferResult TransferJarToWorkbench(string jarId, string slotId, string expectedType)
    {
        lock (_sync)
        {
            var target = ResolveWorkbenchSlot(slotId);
            if (target is null || target.Workbench is null)
                return new ResourceTransferResult(false, "目標工作台槽位为空。", StateUnsafe());

            var jar = _world.Resource.Jars.FirstOrDefault(candidate => candidate.Id.Value.ToString() == jarId);
            if (jar is null)
                return new ResourceTransferResult(false, "该 Jar 已不在资源区，请刷新后重试。", StateUnsafe());

            var actualType = jar.Type.ToString();
            if (!string.Equals(actualType, expectedType, StringComparison.Ordinal))
                return new ResourceTransferResult(false, "资源列表已变化；该位置不再是所选 Jar。", StateUnsafe());

            var result = _world.TryTransferJar(_world.Resource, target, jar);
            if (result.Accepted)
            {
                AddEvent("ResourceTransferred", "world", $"资源转移：{actualType} 从资源区进入{target.Name}。", captureFlowFrame: false);
                RefreshMonitors();
            }
            return new ResourceTransferResult(result.Accepted, result.Message ?? (result.Accepted ? "Jar 已转移。" : "V3 拒绝转移。"), StateUnsafe());
        }
    }

    public ResourceTransferResult TransferLiquidToWorkbench(string slotId, string liquidType)
    {
        lock (_sync)
        {
            var target = ResolveWorkbenchSlot(slotId);
            if (target is null || target.Workbench is null)
                return new ResourceTransferResult(false, "目标工作台槽位为空。", StateUnsafe());
            if (!Enum.TryParse<LiquidMark>(liquidType, out var type) || type == LiquidMark.Empty)
                return new ResourceTransferResult(false, "液体类型无效。", StateUnsafe());

            var result = _world.TryTransferLiquid(_world.Resource, target, type);
            if (result.Accepted)
            {
                AddEvent("ResourceTransferred", "world", $"资源转移：1 份{type}液从资源区进入{target.Name}。", captureFlowFrame: false);
                RefreshMonitors();
            }
            return new ResourceTransferResult(result.Accepted, result.Message ?? (result.Accepted ? "液体已转移。" : "V3 拒绝转移。"), StateUnsafe());
        }
    }

    public WorkbenchChangeResult AttachWorkbench(string slotId, string workbenchId)
    {
        lock (_sync)
        {
            var slot = ResolveWorkbenchSlot(slotId);
            if (slot is null)
            {
                return new WorkbenchChangeResult(false, "未知的工作台槽位。", StateUnsafe());
            }

            var workbench = _ownedWorkbenchInstances.Values.FirstOrDefault(item =>
                string.Equals(item.Id.ToString(), workbenchId, StringComparison.OrdinalIgnoreCase));
            if (workbench is null)
            {
                return new WorkbenchChangeResult(false, "找不到这个工作台实例。", StateUnsafe());
            }

            var result = _world.TryAttachWorkbench(slot, workbench);
            if (result.Accepted)
            {
                RefreshMonitors();
                AddLog($"工作台 {workbench.Id} 已装配到「{slot.Name}」。");
            }

            return new WorkbenchChangeResult(result.Accepted, result.Message ?? "工作台装配被 V3 拒绝。", StateUnsafe());
        }
    }

    private Zone? ResolveWorkbenchSlot(string slotId) => slotId switch
    {
        "main" => _world.Main,
        "secondary" => _world.Secondary,
        _ => null,
    };

    public GameStateDto State()
    {
        lock (_sync)
        {
            return StateUnsafe();
        }
    }

    private void GenerateResources()
    {
        var parts = new List<string>();

        if (_tick % LiquidSlotPeriodTicks == 0 &&
            _world.Resource.LiquidStocks.Where(pair => pair.Value > 0).All(pair => pair.Key == _activeLiquidSlotType) &&
            _world.Resource.LiquidCount(_activeLiquidSlotType) < ResourceTypeStockLimit &&
            _world.TryAddLiquid(_world.Resource, _activeLiquidSlotType, 1).Accepted)
            parts.Add(_activeLiquidSlotType == LiquidMark.Yin ? "1 份阴液" : "1 份阳液");

        if (_tick % ElementJarPeriodTicks == 0 && _world.Resource.Jars.Count < ResourceTypeStockLimit)
        {
            var jar = new Jar(new JarType(ElementJarMapping.ShapeFor(_innateElementKind), LiquidMark.Empty));
            if (_world.TryAddJar(_world.Resource, jar).Accepted)
            {
                parts.Add($"1 个{ElementJarMapping.DisplayName(_innateElementKind)}元素 Jar（{ElementJarMapping.ShapeFor(_innateElementKind)}形）");
                AddEvent("JarProduced", "resource", $"Jar 生产提交成功：{ElementJarMapping.DisplayName(_innateElementKind)}元素 · {jar.Type.Shape.Value}形 · {jar.Type.Liquid}。", captureFlowFrame: false, element: ElementJarMapping.DisplayName(_innateElementKind));
            }
        }

        if (parts.Count > 0)
            AddEvent("ResourceGenerated", "world", $"角色内生生产：{string.Join(" + ", parts)}");
    }

    private void ObserveExecution(SkillRuntime slot)
    {
        var execution = slot.Execution;
        if (execution is null)
        {
            return;
        }

        ShapeId? deliveredShape = null;
        while (slot.ObservedEventCount < execution.Events.Count)
        {
            var item = execution.Events[slot.ObservedEventCount++];
            if (item.Kind == ExecutionEventKind.Delivered && slot.Execution is { } deliveredExecution)
            {
                AttachDeliveredArtifacts(deliveredExecution.ExecutionId, item.Jars);
                if (item.Jars is { Count: > 0 }) deliveredShape = item.Jars[0].Type.Shape;
            }
            AddEvent("V3:" + item.Kind, slot.Id, item.Description, captureFlowFrame: false);
        }

        if (execution.State == ExecutionState.Delivered)
        {
            // 只有 V3 的 Delivered 终态才会产生外部技能释放事件。
            slot.Monitor.Fulfill(slot.Order);
            var durationTicks = slot.Definition.DurationTicks;
            var deliveredElement = deliveredShape is { } shape
                ? ElementJarMapping.DisplayNameFor(shape)
                : ElementJarMapping.DisplayNameFor(new ShapeId(slot.OutputShape));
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
            slot.Execution = null;
            ReplaceOrder(slot);
        }
        else if (execution.State == ExecutionState.Aborted)
        {
            slot.Monitor.Abort(slot.Order);
            AddEvent("OrderAborted", slot.Id, $"「{slot.Name}」订单中止；不会释放技能。");
            slot.Execution = null;
            ReplaceOrder(slot);
        }
        else if (execution.State == ExecutionState.Failed)
        {
            AddEvent("OrderFailed", slot.Id, $"「{slot.Name}」订单执行失败；资源停在半成品态。");
            slot.Execution = null;
            ReplaceOrder(slot);
        }
    }

    private void ReplaceOrder(SkillRuntime slot)
    {
        slot.Order = slot.Definition.ToOrderDemand();
        slot.Monitor = new V3Monitor(_world, new[] { slot.Order });
        slot.Monitor.RunTick();
        slot.ObservedEventCount = 0;
        slot.LastFeasible = false;
    }

    private void RefreshMonitors()
    {
        foreach (var slot in _skills.Values)
        {
            slot.Monitor.RunTick();
            ObserveFeasibility(slot);
        }
    }

    private void ObserveFeasibility(SkillRuntime slot)
    {
        if (slot.Execution is not null &&
            slot.Execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed))
            return;

        var feasible = slot.Monitor.Readout(slot.Order).Feasible;
        if (feasible == slot.LastFeasible) return;
        slot.LastFeasible = feasible;
        AddEvent(
            feasible ? "OrderBecameFeasible" : "OrderBecameInfeasible",
            slot.Id,
            feasible
                ? $"Monitor 观察：「{slot.Name}」订单现在可行。"
                : $"Monitor 观察：「{slot.Name}」订单现在不可行。");
    }

    private void TryCompleteMission()
    {
        if (_missionCompleted || _missionKills < MissionKillGoal || _pulseDeliveries < 1)
            return;

        _missionCompleted = true;
        _permanentSkillSlots = 2;
        _ownsBeamSkillStone = true;
        _unlockedSkillSlots = _permanentSkillSlots;
        if (_skills.TryGetValue("beam", out var beam))
            beam.Unlocked = true;

        AddEvent("MissionCompleted", "mission", "任务完成：三阶段边境遭遇已清除，补给线恢复。");
        AddEvent("SkillStoneUnlocked", "beam", "获得技能石：定向光束；第二技能槽已解锁。");
        AddLog("成长奖励已发放：定向光束技能石与第二技能槽。三阶段遭遇完成；现在可以选择脉冲或光束两种订单策略。");
    }

    private SkillRuntime CreateSkill(SkillDefinition definition)
    {
        var order = definition.ToOrderDemand();
        var monitor = new V3Monitor(_world, new[] { order });
        monitor.RunTick();
        return new SkillRuntime(definition, order, monitor);
    }

    private GameStateDto StateUnsafe()
    {
        var skills = _skills.Values.Select(slot =>
        {
            var readout = slot.Monitor.Readout(slot.Order);
            var execution = slot.Execution;
            var running = execution is not null &&
                execution.State is not (ExecutionState.Delivered or ExecutionState.Aborted or ExecutionState.Failed);
            return new SkillStateDto(
                slot.Id,
                slot.Name,
                slot.Description,
                readout.Feasible && slot.Unlocked && !running,
                running,
                execution?.State.ToString(),
                execution?.StepCount ?? 0,
                execution?.EventCount ?? 0,
                readout.Missing,
                slot.Radius,
                slot.Width,
                slot.Length,
                slot.Damage,
                slot.Unlocked,
                slot.Definition.Profile.Tier.ToString(),
                slot.Definition.Profile.Polarity.ToString(),
                slot.Definition.Profile.Shape.Value,
                slot.Definition.Profile.Total,
                readout.PredictedCost,
                execution?.ActualCost ?? 0);
        }).ToArray();

        var workbenchSlots = new[]
        {
            new WorkbenchSlotStateDto("main", _world.Main.Name, _world.Main.Slot.ToString(),
                _world.Main.Generation, _world.Main.WorkbenchId?.ToString()),
            new WorkbenchSlotStateDto("secondary", _world.Secondary.Name, _world.Secondary.Slot.ToString(),
                _world.Secondary.Generation, _world.Secondary.WorkbenchId?.ToString())
        };

        var workbenches = _ownedWorkbenchInstances.Values.Select(workbench =>
        {
            _world.TryGetWorkbenchZone(workbench.Id, out var zone);
            var slotId = ReferenceEquals(zone, _world.Main) ? "main"
                : ReferenceEquals(zone, _world.Secondary) ? "secondary"
                : null;
            var preset = _workbenchPresetByInstance[workbench.Id];
            return new WorkbenchStateDto(
                workbench.Id.ToString(),
                preset.Id,
                preset.Name,
                preset.Description,
                slotId,
                workbench.MainShapes.Select(shape => shape.Value).ToArray(),
                workbench.ExtraShapes.Select(shape => shape.Value).ToArray(),
                workbench.AcceptedLiquids.Select(liquid => liquid.ToString()).ToArray(),
                workbench.JarCapacity,
                workbench.LiquidCapacity,
                workbench.StoredLiquidType.ToString(),
                workbench.StoredLiquidCount,
                workbench.ReservedLiquidCount,
                workbench.Jars.Count,
                workbench.OperationQueue.Count);
        }).ToArray();

        var missionWave = Math.Min(MissionWaveCount, _missionKills / KillsPerWave + 1);
        var missionWaveKills = _missionKills >= MissionKillGoal ? KillsPerWave : _missionKills % KillsPerWave;

        return new GameStateDto(
            _tick,
            new[] { _activeLiquidSlotType.ToString(), ElementJarMapping.DisplayName(_innateElementKind) },
            _world.Version,
            _world.Resource.Jars.Count(jar => !jar.IsOccupied),
            _world.Resource.Jars.Count(jar => jar.IsOccupied),
            _world.Main.StoredLiquidCount,
            _world.Main.AvailableLiquidCount,
            ResourceLiquidTypeSummary(),
            _world.Resource.StoredLiquidCount,
            _world.Resource.AvailableLiquidCount,
            _world.Resource.Jars.Select((jar, index) => new ResourceJarStateDto(
                index, jar.Id.Value.ToString(), jar.Type.ToString(), jar.IsOccupied,
                ElementJarMapping.DisplayNameFor(jar.Type.Shape))).ToArray(),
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
            ResourceLiquidStates(_world.Resource),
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
            _flowFrames.Add(new FlowFrameDto(
                ++_flowFrameId,
                _tick,
                kind,
                skillId,
                label,
                _world.Version,
                _world.Resource.Jars.Count,
                ResourceLiquidTypeSummary(),
                _world.Resource.StoredLiquidCount,
                _world.Resource.AvailableLiquidCount,
                _world.Main.Jars.Count,
                _world.Main.Jars.Count(jar => jar.IsOccupied),
                _world.Main.StoredLiquidCount,
                _world.Main.AvailableLiquidCount,
                _world.Main.ReservedLiquidCount,
                _world.Main.Workbench?.OperationQueue.Count ?? 0,
                _world.Secondary.Jars.Count,
                _world.Secondary.StoredLiquidCount,
                _skills.TryGetValue(skillId, out var skill) ? skill.Execution?.State.ToString() : null,
                _skills.TryGetValue(skillId, out var monitorSkill) && monitorSkill.Monitor.Readout(monitorSkill.Order).Feasible,
                ResourceLiquids: ResourceLiquidStates(_world.Resource)));
            TrimFlowFrames();
        }
        AddLog(label);
        return eventId;
    }

    private void OnWorldCommitted(WorldCommitRecord commit)
    {
        var snapshot = commit.Snapshot;
        var zones = snapshot?.Zones.Select(ToFlowZoneSnapshot).ToArray();
        var resource = snapshot?.Zones.ElementAtOrDefault(0);
        var main = snapshot?.Zones.ElementAtOrDefault(1);
        var secondary = snapshot?.Zones.ElementAtOrDefault(2);
        var skillId = _startingSkillId
            ?? _skills.Values.FirstOrDefault(slot => slot.Execution?.ExecutionId == commit.ExecutionId)?.Id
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
        _flowFrames.Add(new FlowFrameDto(
            ++_flowFrameId,
            _tick,
            kind,
            skillId,
            $"V3 提交 C{commit.CommitId}：{commit.Transition} · {factText}",
            snapshot?.WorldVersion ?? commit.WorldVersion,
            resource?.Jars.Count ?? 0,
            resource is null ? "Empty" : ResourceLiquidTypeSummary(resource),
            resource?.StoredLiquidCount ?? 0,
            resource?.AvailableLiquidCount ?? 0,
            main?.Jars.Count ?? 0,
            main?.Jars.Count(jar => jar.ExecutionId is not null) ?? 0,
            main?.StoredLiquidCount ?? 0,
            main?.AvailableLiquidCount ?? 0,
            main?.ReservedLiquidCount ?? 0,
            main?.Workbench?.Queue.Count ?? 0,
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

    private static FlowZoneSnapshotDto ToFlowZoneSnapshot(ZoneResourceSnapshot zone)
    {
        var workbench = zone.Workbench is null
            ? null
            : new FlowWorkbenchSnapshotDto(
                zone.Workbench.MainShapes.Select(shape => shape.Value).ToArray(),
                zone.Workbench.ExtraShapes.Select(shape => shape.Value).ToArray(),
                zone.Workbench.AcceptedLiquids.Select(LiquidLabel).ToArray(),
                zone.Workbench.Queue.Select(entry => new FlowQueueEntrySnapshotDto(
                    entry.ExecutionId,
                    entry.Operation,
                    entry.JarShape.Value,
                    LiquidLabel(entry.JarLiquid),
                    entry.JarExecutionId)).ToArray(),
                zone.Workbench.PendingResultCount,
                zone.Workbench.QueueVersion);
        return new FlowZoneSnapshotDto(
            zone.ZoneIndex switch { 0 => "resource", 1 => "main", 2 => "secondary", _ => "order" },
            zone.Name,
            zone.JarCapacity,
            zone.LiquidCapacity,
            LiquidLabel(zone.StoredLiquidType),
            zone.StoredLiquidCount,
            zone.ReservedLiquidCount,
            zone.AvailableLiquidCount,
            zone.Jars.Count,
            zone.Jars.Select(jar => new FlowJarSnapshotDto(
                jar.JarId.ToString(), jar.Position, jar.Shape.Value, LiquidLabel(jar.Liquid), jar.ExecutionId,
                ElementJarMapping.DisplayNameFor(jar.Shape))).ToArray(),
            zone.LiquidReservations.Select(item => new FlowReservationSnapshotDto(item.ExecutionId, item.Count)).ToArray(),
            workbench,
            zone.ZoneVersion,
            zone.LiquidStocks?.Select(stock => new ResourceLiquidStateDto(
                stock.Type.ToString(), stock.Count, stock.ReservedCount, stock.AvailableCount)).ToArray());
    }

    private static string ResourceLiquidTypeSummary(ZoneResourceSnapshot zone)
    {
        var stocks = zone.LiquidStocks ?? Array.Empty<LiquidStockSnapshot>();
        return stocks.Count switch
        {
            0 => LiquidMark.Empty.ToString(),
            1 => stocks[0].Type.ToString(),
            _ => "Mixed"
        };
    }

    private string ResourceLiquidTypeSummary()
    {
        var stocks = _world.Resource.LiquidStocks.Where(pair => pair.Value > 0).ToArray();
        return stocks.Length switch
        {
            0 => LiquidMark.Empty.ToString(),
            1 => stocks[0].Key.ToString(),
            _ => "Mixed"
        };
    }

    private static IReadOnlyList<ResourceLiquidStateDto> ResourceLiquidStates(Zone zone) =>
        zone.LiquidStocks.OrderBy(pair => pair.Key).Select(pair => new ResourceLiquidStateDto(
            pair.Key.ToString(), pair.Value,
            zone.ReservedLiquidCountForType(pair.Key),
            zone.AvailableLiquidCountFor(pair.Key))).ToArray();

    private static IReadOnlyList<ResourceLiquidStateDto> ResourceLiquidStates(ZoneResourceSnapshot zone) =>
        (zone.LiquidStocks ?? Array.Empty<LiquidStockSnapshot>()).Select(stock => new ResourceLiquidStateDto(
            stock.Type.ToString(), stock.Count, stock.ReservedCount, stock.AvailableCount)).ToArray();

    private static string LiquidLabel(LiquidMark liquid) => liquid switch
    {
        LiquidMark.Yang => "阳",
        LiquidMark.Yin => "阴",
        _ => "空"
    };

    private void AttachDeliveredArtifacts(int? executionId, IReadOnlyList<Jar>? jars)
    {
        if (executionId is not { } id || jars is null) return;
        var index = _flowFrames.FindLastIndex(frame =>
            frame.Kind == "V3:Delivered" && frame.ExecutionId == id);
        if (index < 0) return;

        var delivered = jars.Select((jar, position) => new FlowJarSnapshotDto(
            jar.Id.Value.ToString(), position,
            jar.Type.Shape.Value,
            LiquidLabel(jar.Type.Liquid),
            null,
            ElementJarMapping.DisplayNameFor(jar.Type.Shape))).ToArray();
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

    private sealed class SkillRuntime(
        SkillDefinition definition,
        OrderDemand order,
        V3Monitor monitor)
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
        public OrderType OrderType { get; } = definition.OrderType;
        public bool Unlocked { get; set; } = definition.InitiallyUnlocked;
        public OrderDemand Order { get; set; } = order;
        public V3Monitor Monitor { get; set; } = monitor;
        public Execution? Execution { get; set; }
        public int ObservedEventCount { get; set; }
        public bool LastFeasible { get; set; }
        public double TargetX { get; set;}
        public double TargetY { get; set; }
        public double OriginX { get; set; }
        public double OriginY { get; set; }
    }
}

public sealed record SkillTargetDto(double X, double Y, double OriginX, double OriginY);

public sealed record StartSkillResult(bool Started, string Message, GameStateDto State);

/// <summary>
/// 战斗 HUD 的一张技能订单投影。<see cref="PredictedCost"/> 是监视器计划的逻辑代价（预测，界面标「预计」）；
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
    int ActualCost = 0);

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

public sealed record ResourceJarStateDto(int Index, string JarId, string Type, bool Occupied, string Element);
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
