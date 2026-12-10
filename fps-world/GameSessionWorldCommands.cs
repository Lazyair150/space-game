using JarSystem.V3.Contracts;

namespace FpsWorld;

internal sealed record WorkbenchCommandOutcome(bool Accepted, string Message);

/// <summary>
/// Coordinates FPS use cases that manipulate Workbench instances and move
/// resource identities through the V3 Runtime boundary. No inventory is cached here.
/// </summary>
internal sealed class GameSessionWorldCommands
{
    private readonly FpsV3WorldAdapter _world;
    private readonly Action _drainCommits;
    private readonly Action _refreshSkillMonitors;
    private readonly Action<string, string, string, bool> _addEvent;
    private readonly Action<string> _addLog;

    public GameSessionWorldCommands(
        FpsV3WorldAdapter world,
        Action drainCommits,
        Action refreshSkillMonitors,
        Action<string, string, string, bool> addEvent,
        Action<string> addLog)
    {
        _world = world;
        _drainCommits = drainCommits;
        _refreshSkillMonitors = refreshSkillMonitors;
        _addEvent = addEvent;
        _addLog = addLog;
    }

    public WorkbenchCommandOutcome DetachWorkbench(string slotId)
    {
        var slot = ResolveWorkbenchSlot(slotId);
        if (slot is null)
            return new(false, "未知的工作台槽位。");

        var result = _world.Session.DetachWorkbench(slot.Value);
        _drainCommits();
        if (result.Accepted)
        {
            _refreshSkillMonitors();
            _addLog($"已从「{ZoneName(slot.Value)}」卸载功法实例；实例资源仍由原 Workbench 持有。");
        }
        return new(result.Accepted, result.Message ?? "工作台卸载被 V3 拒绝。");
    }

    public WorkbenchCommandOutcome TransferJarToWorkbench(string jarId, string slotId, string expectedType)
    {
        var target = ResolveWorkbenchSlot(slotId);
        if (target is null || ZoneOf(_world.Session.CaptureSnapshot(), target.Value).WorkbenchId is not { } targetWorkbench)
            return new(false, "目标工作台槽位为空。");

        var jar = ZoneOf(_world.Session.CaptureSnapshot(), V3Zone.Resource).Jars
            .FirstOrDefault(candidate => string.Equals(candidate.Id.ToString(), jarId, StringComparison.OrdinalIgnoreCase));
        if (jar is null)
            return new(false, "该 Jar 已不在资源区，请刷新后重试。");

        var actualType = TypeCode(jar.Type);
        if (!string.Equals(actualType, expectedType, StringComparison.Ordinal))
            return new(false, "资源列表已变化；该位置不再是所选 Jar。");

        var result = _world.Session.TransferJar(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(targetWorkbench),
            jar.Id);
        _drainCommits();
        if (result.Accepted)
        {
            _addEvent("ResourceTransferred", "world",
                $"资源转移：{actualType} 从资源区进入{ZoneName(target.Value)}。", false);
            _refreshSkillMonitors();
        }
        return new(result.Accepted, result.Message ?? (result.Accepted ? "Jar 已转移。" : "V3 拒绝转移。"));
    }

    public WorkbenchCommandOutcome TransferLiquidToWorkbench(string slotId, string liquidType)
    {
        var target = ResolveWorkbenchSlot(slotId);
        if (target is null || ZoneOf(_world.Session.CaptureSnapshot(), target.Value).WorkbenchId is not { } targetWorkbench)
            return new(false, "目标工作台槽位为空。");
        if (!Enum.TryParse<V3Liquid>(liquidType, out var type) || type == V3Liquid.Empty)
            return new(false, "液体类型无效。");

        var result = _world.Session.TransferLiquid(
            V3ResourceAddress.InZone(V3Zone.Resource),
            V3ResourceAddress.InWorkbench(targetWorkbench),
            type);
        _drainCommits();
        if (result.Accepted)
        {
            _addEvent("ResourceTransferred", "world",
                $"资源转移：1 份{LiquidLabel(type)}液从资源区进入{ZoneName(target.Value)}。", false);
            _refreshSkillMonitors();
        }
        return new(result.Accepted, result.Message ?? (result.Accepted ? "液体已转移。" : "V3 拒绝转移。"));
    }

    public WorkbenchCommandOutcome AttachWorkbench(string slotId, string workbenchId)
    {
        var slot = ResolveWorkbenchSlot(slotId);
        if (slot is null)
            return new(false, "未知的工作台槽位。");
        if (!_world.TryFindWorkbenchInstance(workbenchId, out var workbench))
            return new(false, "找不到这个工作台实例。");

        var result = _world.Session.AttachWorkbench(slot.Value, workbench);
        _drainCommits();
        if (result.Accepted)
        {
            _refreshSkillMonitors();
            _addLog($"工作台 {workbench} 已装配到「{ZoneName(slot.Value)}」。");
        }
        return new(result.Accepted, result.Message ?? "工作台装配被 V3 拒绝。");
    }

    private static V3Zone? ResolveWorkbenchSlot(string slotId) => slotId switch
    {
        "main" => V3Zone.Main,
        "secondary" => V3Zone.Secondary,
        _ => null
    };

    private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) =>
        snapshot.Zones.Single(item => item.Zone == zone);

    private static string TypeCode(V3JarType type) => $"{type.Shape}/{type.Liquid}";

    private static string ZoneName(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "资源区",
        V3Zone.Main => "主工作台区",
        V3Zone.Secondary => "从工作台区",
        _ => "订单区"
    };

    private static string LiquidLabel(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Yang => "阳",
        V3Liquid.Yin => "阴",
        _ => "空"
    };
}
