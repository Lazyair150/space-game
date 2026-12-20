using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 会话层按液性移除散装液的契约。
/// 多液性的普通区只能用带液性的重载移除；无液性重载在区内含多种液体时必须拒绝，
/// 不能任意扣掉其中一种。Core 侧语义见 <c>World.TryRemoveLiquid(Zone, LiquidMark, int)</c>。
/// </summary>
public sealed class SessionLiquidRemovalTests
{
    private static V3WorkbenchDefinition Workbench() => new(
        JarCapacity: 8,
        LiquidCapacity: 8,
        MainShapes: ["圆"],
        ExtraShapes: [],
        AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
        StoredLiquidType: V3Liquid.Yin,
        StoredLiquidCount: 0);

    private static V3WorldSession CreateSession() => V3WorldSession.Create(new V3WorldOptions(
        MainWorkbench: Workbench(),
        ResourceAcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang]));

    private static readonly V3ResourceAddress Resource = V3ResourceAddress.InZone(V3Zone.Resource);

    private static int StockOf(V3WorldSnapshot snapshot, V3Liquid type) =>
        snapshot.Zones.Single(zone => zone.Zone == V3Zone.Resource).LiquidStocks?
            .FirstOrDefault(stock => stock.Type == type)?.Count ?? 0;

    [Fact]
    public void TypedRemovalTakesOnlyTheRequestedLiquidFromAMultiLiquidZone()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 3).Accepted);
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yang, 2).Accepted);

        var result = session.RemoveLiquid(Resource, V3Liquid.Yin, 1);

        Assert.True(result.Accepted);
        var snapshot = session.CaptureSnapshot();
        Assert.Equal(2, StockOf(snapshot, V3Liquid.Yin));
        Assert.Equal(2, StockOf(snapshot, V3Liquid.Yang));
    }

    [Fact]
    public void UntypedRemovalIsRejectedWhileTheZoneHoldsMoreThanOneLiquid()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 2).Accepted);
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yang, 1).Accepted);

        var result = session.RemoveLiquid(Resource, 1);

        Assert.False(result.Accepted);
        Assert.Equal(V3ErrorCode.InvalidArgument, result.ErrorCode);
        var snapshot = session.CaptureSnapshot();
        Assert.Equal(2, StockOf(snapshot, V3Liquid.Yin));
        Assert.Equal(1, StockOf(snapshot, V3Liquid.Yang));
    }

    [Fact]
    public void TypedRemovalRejectsAnEmptyLiquidType()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 2).Accepted);

        var result = session.RemoveLiquid(Resource, V3Liquid.Empty, 1);

        Assert.False(result.Accepted);
        Assert.Equal(V3ErrorCode.InvalidArgument, result.ErrorCode);
        Assert.Equal(2, StockOf(session.CaptureSnapshot(), V3Liquid.Yin));
    }

    [Fact]
    public void TypedRemovalRejectsMoreThanTheZoneHolds()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 2).Accepted);

        var result = session.RemoveLiquid(Resource, V3Liquid.Yin, 3);

        Assert.False(result.Accepted);
        Assert.Equal(2, StockOf(session.CaptureSnapshot(), V3Liquid.Yin));
    }

    [Fact]
    public void UntypedRemovalStillWorksWhenTheZoneHoldsASingleLiquid()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 2).Accepted);

        var result = session.RemoveLiquid(Resource, 1);

        Assert.True(result.Accepted);
        Assert.Equal(1, StockOf(session.CaptureSnapshot(), V3Liquid.Yin));
    }

    [Fact]
    public void TypedRemovalProducesACommitObservation()
    {
        using var session = CreateSession();
        Assert.True(session.AddLiquid(Resource, V3Liquid.Yin, 2).Accepted);
        var before = session.LastCommitId;

        Assert.True(session.RemoveLiquid(Resource, V3Liquid.Yin, 1).Accepted);

        Assert.True(session.LastCommitId > before);
        var commits = session.GetCommits(afterCommitId: before, maxCount: 8);
        Assert.Contains(commits, commit => commit.Transition == "LiquidRemove");
    }
}
