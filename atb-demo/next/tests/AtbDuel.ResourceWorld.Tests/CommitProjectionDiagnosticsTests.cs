using System.Reflection;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// ADR-0020 / B4：提交快照投影失败不得让已提交记录从观察流静默消失；
/// 记录以 SnapshotCaptureFailed 降级保留，错误文本进入 ObserverErrors。
/// </summary>
public sealed class CommitProjectionDiagnosticsTests
{
    private static World GetWorld(V3WorldSession session)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var field = typeof(V3WorldSession).GetField("_world", flags);
        Assert.NotNull(field);
        return Assert.IsType<World>(field!.GetValue(session));
    }

    [Fact]
    public void CommitProjectionFailureKeepsCommitRecordAndReportsObserverError()
    {
        using var session = V3WorldSession.Create();
        var world = GetWorld(session);
        var unprojectableJar = new Jar(new JarType(new ShapeId(999), LiquidMark.Empty));

        var added = world.TryAddJar(world.Resource, unprojectableJar);
        Assert.True(added.Accepted, added.Message);

        var record = Assert.Single(session.GetCommits());
        Assert.True(record.CommitId > 0);
        Assert.True(record.SnapshotCaptureFailed);
        Assert.Null(record.Zones);
        Assert.Null(record.Workbenches);
        Assert.Equal(record.CommitId, session.LastCommitId);
        Assert.Contains(
            session.ObserverErrors,
            error => error.Contains("投影失败", StringComparison.Ordinal) &&
                     error.Contains("999", StringComparison.Ordinal));

        var secondAdd = world.TryAddJar(
            world.Resource,
            new Jar(new JarType(new ShapeId(999), LiquidMark.Empty)));
        Assert.True(secondAdd.Accepted, secondAdd.Message);
        var allCommits = session.GetCommits();
        Assert.Equal(2, allCommits.Count);
        Assert.All(allCommits, commit => Assert.True(commit.SnapshotCaptureFailed));
    }
}
