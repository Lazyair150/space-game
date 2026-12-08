using Microsoft.Extensions.Hosting;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

public sealed record SimulationRunnerSnapshot(
    bool Running,
    int IntervalMilliseconds,
    long CompletedCycles,
    long? LastSchedulerTick,
    int? LastWorldVersion,
    DateTimeOffset? LastCycleAt,
    string? LastError);

public sealed record SimulationRunnerStartRequest(int IntervalMilliseconds = 1000);

/// <summary>
/// Optional host-side continuous simulation loop. Each cycle advances resource
/// supply first and then exactly one Runtime scheduler tick. Runtime access
/// remains serialized by V3SessionDispatcher on its owner thread.
/// </summary>
public sealed class WorldSimulationRunner : BackgroundService
{
    private readonly object _gate = new();
    private readonly V3SessionDispatcher _dispatcher;
    private bool _running;
    private int _intervalMilliseconds = 1000;
    private long _completedCycles;
    private long? _lastSchedulerTick;
    private int? _lastWorldVersion;
    private DateTimeOffset? _lastCycleAt;
    private string? _lastError;

    public WorldSimulationRunner(V3SessionDispatcher dispatcher) => _dispatcher = dispatcher;

    public SimulationRunnerSnapshot Snapshot()
    {
        lock (_gate) return SnapshotLocked();
    }

    public SimulationRunnerSnapshot Start(int intervalMilliseconds)
    {
        if (intervalMilliseconds is < 100 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(intervalMilliseconds), "自动运行间隔必须在 100 到 10000 毫秒之间。");
        lock (_gate)
        {
            _intervalMilliseconds = intervalMilliseconds;
            _lastError = null;
            _running = true;
            return SnapshotLocked();
        }
    }

    public SimulationRunnerSnapshot Stop()
    {
        lock (_gate)
        {
            _running = false;
            return SnapshotLocked();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int delay;
            bool running;
            lock (_gate)
            {
                running = _running;
                delay = running ? _intervalMilliseconds : 250;
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            lock (_gate)
            {
                if (!_running) continue;
            }

            try
            {
                var result = _dispatcher.InvokeSupply((session, supply) =>
                {
                    supply.AdvanceSupplyCycle(session);
                    session.AdvanceTick();
                    var snapshot = session.CaptureSnapshot();
                    return (snapshot.SchedulerTick, snapshot.Version);
                });

                lock (_gate)
                {
                    _completedCycles++;
                    _lastSchedulerTick = result.SchedulerTick;
                    _lastWorldVersion = result.Version;
                    _lastCycleAt = DateTimeOffset.UtcNow;
                    _lastError = null;
                }
            }
            catch (Exception exception)
            {
                lock (_gate)
                {
                    _running = false;
                    _lastError = exception.Message;
                }
            }
        }
    }

    private SimulationRunnerSnapshot SnapshotLocked() => new(
        _running,
        _intervalMilliseconds,
        _completedCycles,
        _lastSchedulerTick,
        _lastWorldVersion,
        _lastCycleAt,
        _lastError);
}
