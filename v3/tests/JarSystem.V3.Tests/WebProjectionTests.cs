using JarSystem.V3.Web;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// Web 投影是 Core 的只读视图，不是第二套领域模型：
/// 状态版本、调度结果和事件载荷都必须能在 Core 对象里找到对应事实。
/// </summary>
public sealed class WebProjectionTests
{
    [Fact]
    public void StateExposesWorldAndZoneVersionsWithoutHidingReservations()
    {
        using var fixture = new SessionFixture();
        var state = fixture.Session.State();

        Assert.NotNull(state.World);
        Assert.Equal(4, state.World!.Zones.Count);
        Assert.Equal(state.WorldVersion, state.World.Version);
        Assert.All(state.World.Zones, zone =>
        {
            Assert.True(zone.Version >= 0);
            Assert.Equal(zone.LiquidCount - zone.ReservedLiquidCount, zone.AvailableLiquidCount);
        });
    }

    [Fact]
    public void TickProjectsSchedulerResultAndFramesFromTheRealScheduler()
    {
        using var fixture = new SessionFixture();
        var initial = fixture.Session.State();
        var orderIndex = initial.Feasible.First();
        Assert.True(fixture.Session.Select(orderIndex));

        fixture.Session.Tick();
        var state = fixture.Session.State();

        Assert.NotNull(state.Scheduler);
        var scheduler = state.Scheduler!;
        Assert.True(scheduler.Events >= 0);
        Assert.True(scheduler.Waiting >= 0);
        Assert.True(scheduler.Pumped >= 0);
        Assert.Contains(scheduler.Steps, step => step.ExecutionId > 0);
        Assert.Contains(
            scheduler.Steps,
            step => step.Before != step.After || step.Advanced || step.EventCount > 0);

        Assert.True(state.Frames.Count >= 2);
        Assert.Equal("TickStart", state.Frames[0].Kind);
        Assert.Equal("TickEnd", state.Frames[^1].Kind);
        Assert.True(state.WorldVersion >= initial.WorldVersion);
    }

    [Fact]
    public void CommitFramesUseTheExactSnapshotCapturedAfterEachWorldCommit()
    {
        using var fixture = new SessionFixture();
        var initialResourceJarCount = fixture.Session.State().World!.Zones[0].Jars.Count;
        fixture.Session.Place("resource", "圆", "空", 1);
        fixture.Session.Place("resource", "方", "空", 1);
        fixture.Session.Tick();

        var commitFrames = fixture.Session.State().Frames
            .Where(frame => frame.CommitId is not null)
            .ToArray();

        Assert.Equal(2, commitFrames.Length);
        Assert.True(commitFrames[0].CommitId < commitFrames[1].CommitId);
        Assert.Equal(initialResourceJarCount + 1, commitFrames[0].World.Zones[0].Jars.ToArray().Length);
        Assert.Equal(initialResourceJarCount + 2, commitFrames[1].World.Zones[0].Jars.ToArray().Length);
        Assert.All(commitFrames, frame => Assert.False(frame.SnapshotCaptureFailed));
    }

    [Fact]
    public void ExecutionProjectionPreservesJarMovesAndTransferSummary()
    {
        using var fixture = new SessionFixture();
        var initial = fixture.Session.State();
        var orderIndex = initial.Feasible.First();
        Assert.True(fixture.Session.Select(orderIndex));

        var seenMove = false;
        var seenTransfer = false;
        for (var tick = 0; tick < 20 && !(seenMove && seenTransfer); tick++)
        {
            fixture.Session.Tick();
            var execution = fixture.Session.State().Orders[orderIndex].Execution;
            if (execution is null)
            {
                continue;
            }

            foreach (var e in execution.Events)
            {
                if (e.JarMoves is { Count: > 0 })
                {
                    seenMove = true;
                    Assert.All(e.JarMoves, move =>
                    {
                        Assert.False(string.IsNullOrWhiteSpace(move.Shape));
                        Assert.False(string.IsNullOrWhiteSpace(move.Liquid));
                        Assert.True(move.SourceIndex >= 0);
                        Assert.True(move.TargetIndex >= 0);
                    });
                }

                if (e.JarTransfer is not null)
                {
                    seenTransfer = true;
                    Assert.True(e.JarTransfer.Requested >= e.JarTransfer.Moved);
                    Assert.True(e.JarTransfer.Moved + e.JarTransfer.Remaining == e.JarTransfer.Requested);
                }

                if (e.LiquidMove is not null)
                {
                    Assert.False(string.IsNullOrWhiteSpace(e.LiquidMove.Type));
                }
            }
        }

        Assert.True(seenMove, "默认可行订单应至少产生一次带 JarMoves 的闸门事件。");
        Assert.True(seenTransfer, "闸门事件应保留请求/移动/剩余载荷。");
    }

    [Fact]
    public void IdleTickStillExposesSchedulerAndFramesWithoutADelta()
    {
        using var fixture = new SessionFixture();
        _ = fixture.Session.State();
        fixture.Session.Tick();

        var delta = fixture.Session.StateDelta();
        Assert.Null(delta.Delta);
        Assert.NotNull(delta.Scheduler);
        Assert.True(delta.Frames.Count >= 2);
        Assert.Equal("TickStart", delta.Frames[0].Kind);
        Assert.Equal("TickEnd", delta.Frames[^1].Kind);
    }

    [Fact]
    public void ExecutionProjectionPreservesEventJarSnapshots()
    {
        using var fixture = new SessionFixture();
        var initial = fixture.Session.State();
        var orderIndex = initial.Feasible.First();
        Assert.True(fixture.Session.Select(orderIndex));

        fixture.Session.Tick();
        var execution = fixture.Session.State().Orders[orderIndex].Execution;
        Assert.NotNull(execution);

        var locked = execution!.Events.First(e => e.Kind == "Locked");
        Assert.NotNull(locked.Jars);
        Assert.NotEmpty(locked.Jars!);
        Assert.Equal(execution.LockedJars.Count, locked.Jars!.Count);
        Assert.All(locked.Jars, jar => Assert.Equal(execution.ExecutionId, jar.ExecutionId));
    }

    [Fact]
    public void AddingAnOrderDoesNotTerminateUnrelatedRunningExecutions()
    {
        using var fixture = new SessionFixture();
        var orderIndex = fixture.Session.State().Feasible.First();
        Assert.True(fixture.Session.Select(orderIndex));
        fixture.Session.Tick();

        var before = fixture.Session.State().Orders[orderIndex].Execution;
        Assert.NotNull(before);
        Assert.DoesNotContain(before!.State, new[] { "Delivered", "Aborted", "Failed" });

        fixture.Session.CreateOrder(new OrderConfigDto(
            "A", new[] { new DemandConfigDto("方", "空", 1) }));

        var after = fixture.Session.State().Orders[orderIndex].Execution;
        Assert.NotNull(after);
        Assert.Equal(before.ExecutionId, after!.ExecutionId);
        Assert.DoesNotContain(after.State, new[] { "Delivered", "Aborted", "Failed" });

        fixture.Session.Tick();
        var stepped = fixture.Session.State().Orders[orderIndex].Execution;
        Assert.NotNull(stepped);
        Assert.True(stepped!.StepCount > before.StepCount);
    }

    private sealed class SessionFixture : IDisposable
    {
        // Use the test output directory rather than the OS Temp directory.
        // Some Windows environments restrict the inherited Temp ACL for the test
        // process, while the build output directory is already writable.
        private readonly string _directory =
            Path.Combine(AppContext.BaseDirectory, "jar-v3-web-tests", Guid.NewGuid().ToString("N"));

        public SessionFixture()
        {
            Session = new GameSession(new PresetStore(_directory));
        }

        public GameSession Session { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}
