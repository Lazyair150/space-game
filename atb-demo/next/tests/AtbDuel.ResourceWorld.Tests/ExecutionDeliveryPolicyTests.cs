using AtbDuel.ResourceWorld.Core.Domain;
using AtbDuel.ResourceWorld.Core.Solving;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class ExecutionDeliveryPolicyTests
{
    [Fact]
    public void AssessmentAcceptsExactJarTypeAndLiquidQuantityVector()
    {
        var roundEmpty = TestData.Jar("圆").Type;
        var squareYang = TestData.Jar("方", LiquidMark.Yang).Type;
        var order = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [roundEmpty] = 2,
            [squareYang] = 1,
        });
        var delivered = new[]
        {
            TestData.Jar("圆"),
            TestData.Jar("圆"),
            TestData.Jar("方", LiquidMark.Yang),
        };

        var assessment = ExecutionDeliveryPolicy.Assess(delivered, order);

        Assert.True(assessment.Accepted);
        Assert.True(assessment.JarCountMatches);
        Assert.True(assessment.DemandVectorMatches);
        Assert.Equal(3, assessment.ExpectedJarCount);
        Assert.Equal(3, assessment.ActualJarCount);
        Assert.Equal(2, assessment.ActualCounts[roundEmpty]);
        Assert.Equal(1, assessment.ActualCounts[squareYang]);
    }

    [Fact]
    public void AssessmentSeparatesCountMismatchFromTypeVectorMismatch()
    {
        var roundEmpty = TestData.Jar("圆").Type;
        var order = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [roundEmpty] = 2,
        });

        var wrongCount = ExecutionDeliveryPolicy.Assess([TestData.Jar("圆")], order);
        Assert.False(wrongCount.Accepted);
        Assert.False(wrongCount.JarCountMatches);
        Assert.False(wrongCount.DemandVectorMatches);

        var wrongType = ExecutionDeliveryPolicy.Assess(
            [TestData.Jar("方"), TestData.Jar("圆")],
            order);
        Assert.False(wrongType.Accepted);
        Assert.True(wrongType.JarCountMatches);
        Assert.False(wrongType.DemandVectorMatches);
    }

    [Fact]
    public void AssessmentTreatsLiquidAsPartOfJarTypeIdentity()
    {
        var empty = TestData.Jar("圆", LiquidMark.Empty).Type;
        var yin = TestData.Jar("圆", LiquidMark.Yin).Type;
        var order = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [yin] = 1,
        });

        var assessment = ExecutionDeliveryPolicy.Assess([TestData.Jar("圆", LiquidMark.Empty)], order);

        Assert.False(assessment.Accepted);
        Assert.True(assessment.JarCountMatches);
        Assert.False(assessment.DemandVectorMatches);
        Assert.Equal(1, assessment.ActualCounts[empty]);
    }
}
