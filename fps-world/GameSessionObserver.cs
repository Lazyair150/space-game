using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>
/// Translates V3 commits and captured snapshots into bounded FPS observation
/// records. It never mutates World or determines execution outcomes.
/// </summary>
internal sealed class GameSessionObserver
{
    private readonly FpsV3WorldAdapter _world;
    private readonly SkillOrderRuntime _skills;
    private readonly GameSessionHistory _history;
    private readonly Func<int> _currentTick;

    public GameSessionObserver(
        FpsV3WorldAdapter world,
        SkillOrderRuntime skills,
        GameSessionHistory history,
        Func<int> currentTick)
    {
        _world = world;
        _skills = skills;
        _history = history;
        _currentTick = currentTick;
    }

    public long AddEvent(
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
        var tick = _currentTick();
        var eventId = _history.NextEventId();
        _history.AppendEvent(new GameEventDto(
            eventId, tick, kind, skillId, label, x, y, radius, width, length, damage,
            originX, originY, durationTicks, element));
        if (captureFlowFrame)
        {
            var snapshot = _world.Session.CaptureSnapshot();
            var resource = ZoneOf(snapshot, V3Zone.Resource);
            var main = ZoneOf(snapshot, V3Zone.Main);
            var secondary = ZoneOf(snapshot, V3Zone.Secondary);
            _history.AppendFlowFrame(new FlowFrameDto(
                _history.NextFlowFrameId(),
                tick,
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
                _skills.StateOf(skillId),
                _skills.IsFeasible(skillId),
                ResourceLiquids: ResourceLiquidStates(resource)));
        }
        _history.AddLog(tick, label);
        return eventId;
    }

    public void DrainCommits()
    {
        foreach (var commit in _world.DrainCommits())
            OnCommit(commit);
    }

    public void AttachDeliveredArtifacts(int? executionId, IReadOnlyList<V3DeliveredJar>? jars) =>
        _history.AttachDeliveredArtifacts(executionId, jars);

    private void OnCommit(V3CommitRecord commit)
    {
        var zones = commit.Zones?.Select(zone => ToFlowZoneSnapshot(zone, commit.Workbenches)).ToArray();
        var resource = commit.Zones?.ElementAtOrDefault(0);
        var main = commit.Zones?.ElementAtOrDefault(1);
        var secondary = commit.Zones?.ElementAtOrDefault(2);
        var skillId = _skills.StartingSkillId
            ?? _skills.SkillIdForExecution(commit.ExecutionId)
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
        _history.AppendFlowFrame(new FlowFrameDto(
            _history.NextFlowFrameId(),
            _currentTick(),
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
    }

    private static FlowZoneSnapshotDto ToFlowZoneSnapshot(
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
                    entry.ExecutionId, entry.Operation, entry.JarShape,
                    LiquidLabel(entry.JarLiquid), entry.JarExecutionId)).ToArray(),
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
            stock.Type.ToString(), stock.Count, stock.ReservedCount, stock.AvailableCount)).ToArray();

    private static string LiquidLabel(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Yang => "阳",
        V3Liquid.Yin => "阴",
        _ => "空"
    };

    private static string ZoneName(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "资源区",
        V3Zone.Main => "主工作台区",
        V3Zone.Secondary => "从工作台区",
        _ => "订单区"
    };

    private static string ZoneId(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "resource",
        V3Zone.Main => "main",
        V3Zone.Secondary => "secondary",
        _ => "order"
    };

    private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) =>
        snapshot.Zones.Single(item => item.Zone == zone);

    private static V3WorkbenchSnapshot? WorkbenchOf(V3WorldSnapshot snapshot, V3ZoneSnapshot zone) =>
        zone.WorkbenchId is { } id ? snapshot.Workbenches.FirstOrDefault(item => item.Id == id) : null;
}
