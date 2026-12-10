using JarSystem.V3.Contracts;

namespace FpsWorld;

internal sealed class GameSessionHistory
{
    private const int EventLimit = 80;
    private const int FlowFrameLimit = 160;
    private const int LogLimit = 60;
    private readonly List<GameEventDto> _events = [];
    private readonly List<FlowFrameDto> _flowFrames = [];
    private readonly List<string> _log = [];
    private long _eventId;
    private long _flowFrameId;

    public IReadOnlyList<GameEventDto> Events => _events.ToArray();
    public IReadOnlyList<FlowFrameDto> FlowFrames => _flowFrames.ToArray();
    public IReadOnlyList<string> RecentLog(int count) => _log.TakeLast(count).ToArray();

    public void Reset()
    {
        _events.Clear();
        _flowFrames.Clear();
        _log.Clear();
        _eventId = 0;
        _flowFrameId = 0;
    }

    public long NextEventId() => ++_eventId;
    public long NextFlowFrameId() => ++_flowFrameId;

    public void AppendEvent(GameEventDto item)
    {
        _events.Add(item);
        if (_events.Count > EventLimit) _events.RemoveAt(0);
    }

    public void AppendFlowFrame(FlowFrameDto frame)
    {
        _flowFrames.Add(frame);
        if (_flowFrames.Count > FlowFrameLimit) _flowFrames.RemoveAt(0);
    }

    public void AddLog(int tick, string message)
    {
        _log.Add($"T{tick:0000} · {message}");
        if (_log.Count > LogLimit) _log.RemoveAt(0);
    }

    public void AttachDeliveredArtifacts(int? executionId, IReadOnlyList<V3DeliveredJar>? jars)
    {
        if (executionId is not { } id || jars is null) return;
        var index = _flowFrames.FindLastIndex(frame => frame.Kind == "V3:Delivered" && frame.ExecutionId == id);
        if (index < 0) return;
        var delivered = jars.Select((jar, position) => new FlowJarSnapshotDto(
            jar.Id.ToString(), position, jar.Shape, LiquidLabel(jar.Liquid), null,
            ElementJarMapping.DisplayNameFor(jar.Shape))).ToArray();
        var current = _flowFrames[index];
        _flowFrames[index] = current with
        {
            DeliveredJars = delivered,
            Label = current.Label + " · 交付产物：" +
                string.Join("、", delivered.Select(jar => jar.Shape + (jar.Liquid == "空" ? "" : "·" + jar.Liquid)))
        };
    }

    private static string LiquidLabel(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Yang => "阳",
        V3Liquid.Yin => "阴",
        _ => "空"
    };
}
