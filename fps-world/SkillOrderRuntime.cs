using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace FpsWorld;

internal sealed record SkillStartOutcome(bool Started, string Message);

internal sealed class SkillOrderRuntime
{
    private readonly V3WorldSession _session;
    private readonly Action<string, string, string, bool> _addEvent;
    private readonly Action<string> _addLog;
    private readonly Action<int?, IReadOnlyList<V3DeliveredJar>?> _attachDeliveredArtifacts;
    private readonly Action<SkillOrderSlot, string> _releaseSkill;
    private readonly Action _drainCommits;
    private readonly Dictionary<string, SkillOrderSlot> _skills = new(StringComparer.Ordinal);

    public SkillOrderRuntime(V3WorldSession session, Action<string, string, string, bool> addEvent,
        Action<string> addLog, Action<int?, IReadOnlyList<V3DeliveredJar>?> attachDeliveredArtifacts,
        Action<SkillOrderSlot, string> releaseSkill, Action drainCommits)
    {
        _session = session;
        _addEvent = addEvent;
        _addLog = addLog;
        _attachDeliveredArtifacts = attachDeliveredArtifacts;
        _releaseSkill = releaseSkill;
        _drainCommits = drainCommits;
    }

    public int Count => _skills.Count;
    public IReadOnlyCollection<SkillOrderSlot> Skills => _skills.Values;
    public string? StartingSkillId { get; private set; }

    public void Reset(bool beamUnlocked)
    {
        _skills.Clear();
        foreach (var definition in SkillCatalog.StartingSkills)
        {
            var slot = new SkillOrderSlot(definition);
            if (definition.Id == "beam") slot.Unlocked = beamUnlocked;
            _skills.Add(definition.Id, slot);
        }
    }

    public bool TryGetSkill(string id, out SkillOrderSlot slot) => _skills.TryGetValue(id, out slot!);

    public void UnlockBeam()
    {
        if (_skills.TryGetValue("beam", out var beam)) beam.Unlocked = true;
    }

    public SkillStartOutcome Start(string skillId, double x, double y, double originX, double originY,
        IReadOnlyList<string> equippedSkillIds)
    {
        if (!_skills.TryGetValue(skillId, out var slot)) return new(false, "不存在这项技能订单。");
        if (!slot.Unlocked) return new(false, "技能石尚未解锁；先完成当前任务。");
        if (!equippedSkillIds.Contains(skillId, StringComparer.Ordinal)) return new(false, "该技能未装配到快捷栏。");
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(originX) || !double.IsFinite(originY) ||
            Math.Abs(x) > 10000 || Math.Abs(y) > 10000 || Math.Abs(originX) > 10000 || Math.Abs(originY) > 10000)
            return new(false, "技能目标坐标无效。");
        if (slot.Handle is { } runningHandle && IsRunning(runningHandle)) return new(false, "该技能订单正在执行。");

        var request = slot.Definition.ToOrderRequest();
        var preview = _session.PreviewOrder(request);
        if (!preview.Feasible) return new(false, "订单当前不可行：资源不足或工作台无法完成该订单。");

        StartingSkillId = slot.Id;
        V3CommandResult started;
        try
        {
            started = _session.StartOrder(request, out var handle);
            if (started.Accepted) slot.Handle = handle;
        }
        finally
        {
            _drainCommits();
            StartingSkillId = null;
        }
        if (!started.Accepted) return new(false, "订单启动时重新求解失败；世界状态可能已经变化。");

        slot.ObservedEventCount = 0;
        slot.TargetX = x;
        slot.TargetY = y;
        slot.OriginX = originX;
        slot.OriginY = originY;
        _addEvent("OrderStarted", slot.Id, $"玩家启动技能订单「{slot.Name}」；V3 已创建执行。", true);
        slot.LastFeasible = false;
        return new(true, "订单已启动；技能将在 V3 交付完成后释放。");
    }

    public void ObserveAll()
    {
        foreach (var slot in _skills.Values)
        {
            ObserveExecution(slot);
            ObserveFeasibility(slot);
        }
    }

    public void RefreshMonitors()
    {
        foreach (var slot in _skills.Values) ObserveFeasibility(slot);
    }

    public SkillStateDto[] CaptureStates() => _skills.Values.Select(CaptureState).ToArray();
    public string? StateOf(string skillId) => _skills.TryGetValue(skillId, out var slot) ? StateOf(slot) : null;
    public bool IsFeasible(string skillId) =>
        _skills.TryGetValue(skillId, out var slot) && _session.PreviewOrder(slot.Definition.ToOrderRequest()).Feasible;

    public string? SkillIdForExecution(int? executionId)
    {
        if (executionId is not { } id) return null;
        foreach (var slot in _skills.Values)
            if (slot.Handle is { } handle && TryGetExecution(handle, out var execution) && execution.ExecutionId == id)
                return slot.Id;
        return null;
    }

    private SkillStateDto CaptureState(SkillOrderSlot slot)
    {
        var preview = _session.PreviewOrder(slot.Definition.ToOrderRequest());
        V3ExecutionSnapshot? execution = slot.Handle is { } handle && TryGetExecution(handle, out var current) ? current : null;
        var running = execution is not null &&
            execution.State is not (V3ExecutionState.Delivered or V3ExecutionState.Aborted or V3ExecutionState.Failed);
        return new SkillStateDto(
            slot.Id, slot.Name, slot.Description, preview.Feasible && slot.Unlocked && !running,
            running, execution?.State.ToString(), execution?.StepCount ?? 0, execution?.EventCount ?? 0,
            preview.Feasible ? [] : [preview.Message ?? "订单当前不可行。"],
            slot.Radius, slot.Width, slot.Length, slot.Damage, slot.Unlocked,
            slot.Definition.Profile.Tier.ToString(), slot.Definition.Profile.Polarity.ToString(),
            slot.Definition.Profile.Shape, slot.Definition.Profile.Total, preview.PlannerCost,
            execution?.ActualCost ?? 0,
            slot.Definition.DemandLines.Select(line => new SkillDemandDto(line.Shape, LiquidLabel(line.Liquid), line.Count)).ToArray(),
            slot.Definition.EffectKind.ToString(), slot.Definition.FanCount, slot.Definition.SlowPercent, slot.Definition.DurationTicks);
    }

    private void ObserveExecution(SkillOrderSlot slot)
    {
        if (slot.Handle is not { } handle || !TryGetExecution(handle, out var execution)) return;
        string? deliveredShape = null;
        var events = _session.GetExecutionEvents(handle);
        while (slot.ObservedEventCount < events.Count)
        {
            var item = events[slot.ObservedEventCount++];
            if (item.Kind == "Delivered")
            {
                _attachDeliveredArtifacts(item.ExecutionId, item.DeliveredJars);
                if (item.DeliveredJars is { Count: > 0 }) deliveredShape = item.DeliveredJars[0].Shape;
            }
            _addEvent("V3:" + item.Kind, slot.Id, item.Description, false);
        }
        if (execution.State == V3ExecutionState.Delivered)
        {
            _releaseSkill(slot, ElementJarMapping.DisplayNameFor(deliveredShape ?? slot.OutputShape));
            ReplaceOrder(slot);
        }
        else if (execution.State == V3ExecutionState.Aborted)
        {
            _addEvent("OrderAborted", slot.Id, $"「{slot.Name}」订单中止；不会释放技能。", true);
            ReplaceOrder(slot);
        }
        else if (execution.State == V3ExecutionState.Failed)
        {
            _addEvent("OrderFailed", slot.Id, $"「{slot.Name}」订单执行失败；资源停在半成品态。", true);
            ReplaceOrder(slot);
        }
    }

    private void ObserveFeasibility(SkillOrderSlot slot)
    {
        if (slot.Handle is { } handle && IsRunning(handle)) return;
        var feasible = _session.PreviewOrder(slot.Definition.ToOrderRequest()).Feasible;
        if (feasible == slot.LastFeasible) return;
        slot.LastFeasible = feasible;
        _addEvent(feasible ? "OrderBecameFeasible" : "OrderBecameInfeasible", slot.Id,
            feasible ? $"V3 观察：「{slot.Name}」订单现在可行。" : $"V3 观察：「{slot.Name}」订单现在不可行。", true);
    }

    private string? StateOf(SkillOrderSlot slot) =>
        slot.Handle is { } handle && TryGetExecution(handle, out var execution) ? execution.State.ToString() : null;
    private bool IsRunning(V3ExecutionHandle handle) =>
        TryGetExecution(handle, out var execution) &&
        execution.State is not (V3ExecutionState.Delivered or V3ExecutionState.Aborted or V3ExecutionState.Failed);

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

    private static void ReplaceOrder(SkillOrderSlot slot)
    {
        slot.Handle = null;
        slot.ObservedEventCount = 0;
        slot.LastFeasible = false;
    }

    private static string LiquidLabel(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Yang => "阳",
        V3Liquid.Yin => "阴",
        _ => "空"
    };
}

internal sealed class SkillOrderSlot(SkillDefinition definition)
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
    public bool Unlocked { get; set; } = definition.InitiallyUnlocked;
    public V3ExecutionHandle? Handle { get; set; }
    public int ObservedEventCount { get; set; }
    public bool LastFeasible { get; set; }
    public double TargetX { get; set; }
    public double TargetY { get; set; }
    public double OriginX { get; set; }
    public double OriginY { get; set; }
}
