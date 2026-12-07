using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class OrderLibraryTests
{
    [Theory]
    [InlineData("L1-01", 1, "low", "圆", "空", "neutral", 1)]
    [InlineData("L1-02", 3, "low", "方", "阳", "positive", 3)]
    [InlineData("L1-03", 3, "low", "长", "阴", "negative", 3)]
    [InlineData("M1-01", 4, "mid", "方", "阴", "negative", 3)]
    [InlineData("M1-02", 6, "mid", "方", "阳", "positive", 4)]
    [InlineData("M1-03", 4, "mid", "圆", "空", "neutral", 2)]
    [InlineData("H1-01", 8, "high", "方", "阳", "positive", 4)]
    [InlineData("H1-02", 9, "high", "三角", "阴", "negative", 4)]
    [InlineData("H1-03", 8, "high", "圆", "空", "neutral", 4)]
    public void BuiltInTemplatesHaveExpectedProfile(
        string id,
        int total,
        string tier,
        string shape,
        string liquid,
        string polarity,
        int lineCount)
    {
        var template = Assert.Single(OrderLibrary.Templates, item => item.Id == id);

        Assert.Equal(total, template.Total);
        Assert.Equal(tier, template.Tier.ToString().ToLowerInvariant());
        Assert.Equal(shape, template.Shape.Value);
        Assert.Equal(liquid, LiquidName(template.Liquid));
        Assert.Equal(polarity, template.Polarity.ToString().ToLowerInvariant());
        Assert.Equal(lineCount, template.Demand.Count);
        Assert.Empty(OrderLibrary.Validate(template));
    }

    [Fact]
    public void TemplateIdsAreUnique()
    {
        var ids = OrderLibrary.Templates.Select(template => template.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(9, ids.Length);
    }

    [Fact]
    public void BuiltInTemplatesCoverEveryTierAndPolarityCombination()
    {
        var expected = new[]
        {
            (OrderTier.Low, OrderPolarity.Neutral),
            (OrderTier.Low, OrderPolarity.Positive),
            (OrderTier.Low, OrderPolarity.Negative),
            (OrderTier.Mid, OrderPolarity.Neutral),
            (OrderTier.Mid, OrderPolarity.Positive),
            (OrderTier.Mid, OrderPolarity.Negative),
            (OrderTier.High, OrderPolarity.Neutral),
            (OrderTier.High, OrderPolarity.Positive),
            (OrderTier.High, OrderPolarity.Negative),
        };

        Assert.Equal(
            expected.OrderBy(item => item.Item1).ThenBy(item => item.Item2),
            OrderLibrary.Templates
                .Select(item => (item.Tier, item.Polarity))
                .Distinct()
                .OrderBy(item => item.Tier)
                .ThenBy(item => item.Polarity));
    }

    [Fact]
    public void FilledJarsDecideShapeEvenWhenEmptyJarsTieTotal()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01");

        Assert.Equal("方", template.Shape.Value);
        Assert.Equal(4, template.Demand.Where(line => line.Shape.Value == "圆").Sum(line => line.Count));
        Assert.Equal(4, template.Demand.Where(line => line.Shape.Value == "方").Sum(line => line.Count));
    }

    [Fact]
    public void TieBreakUsesDemandSequenceNotShapeName()
    {
        var circleFirst = OrderLibrary.Create(
            "TIE-1",
            [Line("圆", LiquidMark.Empty, 1), Line("方", LiquidMark.Empty, 1)]);
        var squareFirst = OrderLibrary.Create(
            "TIE-2",
            [Line("方", LiquidMark.Empty, 1), Line("圆", LiquidMark.Empty, 1)]);

        Assert.Equal("圆", circleFirst.Shape.Value);
        Assert.Equal("方", squareFirst.Shape.Value);
    }

    [Fact]
    public void NeutralOrderUsesAllJarsForShape()
    {
        var template = OrderLibrary.Create(
            "NEUTRAL",
            [
                Line("方", LiquidMark.Empty, 1),
                Line("圆", LiquidMark.Empty, 2),
            ]);

        Assert.Equal(OrderPolarity.Neutral, template.Polarity);
        Assert.Equal("圆", template.Shape.Value);
    }

    [Fact]
    public void EmptyAndFilledJarsCanCoexist()
    {
        var template = OrderLibrary.Create(
            "MIX-STATE",
            [
                Line("圆", LiquidMark.Empty, 1),
                Line("方", LiquidMark.Yang, 2),
            ]);

        Assert.Equal(OrderPolarity.Positive, template.Polarity);
        Assert.Equal(LiquidMark.Yang, template.Liquid);
        Assert.Equal("方", template.Shape.Value);
    }

    [Fact]
    public void EmptyDemandIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() => OrderLibrary.Classify([]));
        Assert.Contains("至少需要一条需求", error.Message);
    }

    [Fact]
    public void NonPositiveCountIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            OrderLibrary.Classify([Line("圆", LiquidMark.Empty, 0)]));
        Assert.Contains("数量必须为正", error.Message);
    }

    [Fact]
    public void DuplicateShapeLiquidLineIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            OrderLibrary.Classify(
            [
                Line("圆", LiquidMark.Empty, 1),
                Line("圆", LiquidMark.Empty, 2),
            ]));
        Assert.Contains("重复", error.Message);
    }

    [Fact]
    public void MixedYinAndYangIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            OrderLibrary.Classify(
            [
                Line("圆", LiquidMark.Yang, 1),
                Line("圆", LiquidMark.Yin, 1),
            ]));
        Assert.Contains("阴阳混装", error.Message);
    }

    [Fact]
    public void RuntimeOrderDemandRejectsMixedYinAndYang()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            new OrderDemand(
                OrderType.A,
                new Dictionary<JarType, int>
                {
                    [new JarType(new ShapeId("圆"), LiquidMark.Yang)] = 1,
                    [new JarType(new ShapeId("方"), LiquidMark.Yin)] = 1,
                }));

        Assert.Contains("阴阳混装", error.Message);
    }

    [Fact]
    public void UnknownShapeNameCannotBecomeAShapeId()
    {
        var error = Assert.Throws<ArgumentException>(() => new ShapeId("六边"));
        Assert.Contains("未知的 Jar 类型标识", error.Message);
    }

    [Fact]
    public void TotalAboveNineIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            OrderLibrary.Classify(
            [
                Line("圆", LiquidMark.Empty, 4),
                Line("方", LiquidMark.Empty, 4),
                Line("长", LiquidMark.Empty, 2),
            ]));
        Assert.Contains("1–9", error.Message);
    }

    [Fact]
    public void DeclaredTotalMismatchIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Total = 7 };
        var error = Assert.Single(OrderLibrary.Validate(template));
        Assert.Contains("total=7", error);
    }

    [Fact]
    public void DeclaredTierMismatchIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Tier = OrderTier.Low };
        var error = Assert.Single(OrderLibrary.Validate(template));
        Assert.Contains("tier=低级", error);
    }

    [Fact]
    public void DeclaredShapeMismatchIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Shape = new ShapeId("圆") };
        var errors = OrderLibrary.Validate(template);
        Assert.Contains(errors, error => error.Contains("声明 shape=圆"));
    }

    [Fact]
    public void DeclaredShapeOutsideEnumIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Shape = default };
        var errors = OrderLibrary.Validate(template);
        Assert.Contains(errors, error => error.Contains("类型编号 0 无效"));
    }

    [Fact]
    public void DeclaredLiquidMismatchIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Liquid = LiquidMark.Empty };
        var errors = OrderLibrary.Validate(template);
        Assert.Contains(errors, error => error.Contains("声明 liquid=空"));
    }

    [Fact]
    public void DeclaredPolarityMismatchIsRejected()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01") with { Polarity = OrderPolarity.Negative };
        var errors = OrderLibrary.Validate(template);
        Assert.Contains(errors, error => error.Contains("声明 polarity=阴性"));
    }

    [Fact]
    public void IngestAcceptsValidTemplateAndRejectsInvalidOne()
    {
        var valid = OrderLibrary.Templates.Single(item => item.Id == "M1-02");
        Assert.Same(valid, OrderLibrary.Ingest(valid));

        var invalid = valid with { Tier = OrderTier.High };
        var error = Assert.Throws<ArgumentException>(() => OrderLibrary.Ingest(invalid));
        Assert.Contains("无法入库", error.Message);
    }

    [Fact]
    public void CreateComputesAllDerivedFields()
    {
        var template = OrderLibrary.Create(
            "H-SQ-Y-001",
            SinglePass(
            [
                Line("圆", LiquidMark.Empty, 3),
                Line("方", LiquidMark.Empty, 2),
                Line("方", LiquidMark.Yang, 2),
                Line("圆", LiquidMark.Yang, 1),
            ]),
            ["两形异态"],
            "空罐与充液罐同形不同态");

        Assert.Equal(8, template.Total);
        Assert.Equal(OrderTier.High, template.Tier);
        Assert.Equal("方", template.Shape.Value);
        Assert.Equal(LiquidMark.Yang, template.Liquid);
        Assert.Equal(OrderPolarity.Positive, template.Polarity);
        Assert.Equal("高级 · 方 · 阳", template.Name);
        Assert.Single(template.Tags);
        Assert.Empty(OrderLibrary.Validate(template));
    }

    [Fact]
    public void ToDemandKeepsTypeAndAggregatesCounts()
    {
        var template = OrderLibrary.Templates.Single(item => item.Id == "H1-01");
        var demand = template.ToDemand(OrderType.B);

        Assert.Equal(OrderType.B, demand.Type);
        Assert.Equal(8, demand.TotalJars);
        Assert.Equal(3, demand.Counts[new JarType(new ShapeId("圆"), LiquidMark.Empty)]);
        Assert.Equal(2, demand.Counts[new JarType(new ShapeId("方"), LiquidMark.Yang)]);
    }

    [Theory]
    [InlineData(1, OrderTier.Low)]
    [InlineData(3, OrderTier.Low)]
    [InlineData(4, OrderTier.Mid)]
    [InlineData(6, OrderTier.Mid)]
    [InlineData(7, OrderTier.High)]
    [InlineData(9, OrderTier.High)]
    public void TierBoundariesAreMapped(int total, OrderTier expected)
    {
        Assert.Equal(expected, OrderLibrary.TierFor(total));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void TierOutsideRangeThrows(int total)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OrderLibrary.TierFor(total));
    }


    [Fact]
    public void BuiltInShapeNamesNormalizeToDistinctEnumIdentities()
    {
        Assert.Equal(new ShapeId(JarShapeKind.Circle), new ShapeId("圆"));
        Assert.Equal(new ShapeId(JarShapeKind.Square), new ShapeId("方"));
        Assert.NotEqual(new ShapeId(JarShapeKind.Circle), new ShapeId(JarShapeKind.Square));
        Assert.Equal(1, (int)new ShapeId("圆").Kind);
        Assert.Equal(2, (int)new ShapeId("方").Kind);
        Assert.Equal(3, (int)new ShapeId("长").Kind);
        Assert.Equal(4, (int)new ShapeId("三角").Kind);
    }

    [Fact]
    public void ShapeNamesAreTheFourEnumeration()
    {
        Assert.Equal(["圆", "方", "长", "三角"], OrderLibrary.ShapeNames);
        Assert.True(OrderLibrary.IsKnownShape(new ShapeId("方")));
        Assert.False(OrderLibrary.IsKnownShape(default));
    }


    [Fact]
    public void NumericJarTypeIdsAreOpenEndedAndDoNotDependOnShapeNames()
    {
        var first = new ShapeId(105);
        var second = new ShapeId(205);
        var template = OrderLibrary.Create(
            "EXTENDED-IDS",
            [
                new OrderDemandLine(first, LiquidMark.Empty, 2),
                new OrderDemandLine(second, LiquidMark.Empty, 1),
            ]);

        Assert.Equal(105, first.Id);
        Assert.Equal(205, second.Id);
        Assert.NotEqual(first, second);
        Assert.Equal(3, template.Total);
        Assert.Equal("105", template.Shape.Value);
        Assert.Empty(OrderLibrary.Validate(template));
        Assert.Equal(2, template.ToDemand(OrderType.A).Counts[new JarType(first, LiquidMark.Empty)]);
    }

    [Fact]
    public void JarTypeUsesJarTypeIdAsCanonicalIdentityAndKeepsLegacyShapeProjection()
    {
        var canonicalId = new JarTypeId(12005);
        var legacyId = new ShapeId(12005);
        var canonical = new JarType(canonicalId, LiquidMark.Yin);
        var compatible = new JarType(legacyId, LiquidMark.Yin);

        Assert.Equal(canonicalId, canonical.TypeId);
        Assert.Equal(canonical, compatible);
        Assert.Equal(12005, canonical.Shape.Id);
        Assert.Equal(new JarTypeId(12005), (JarTypeId)legacyId);
        Assert.Equal(legacyId, (ShapeId)canonicalId);
        Assert.Equal(default, (JarTypeId)default(ShapeId));
        Assert.Equal(default, (ShapeId)default(JarTypeId));
        Assert.NotEqual(canonical, new JarType(canonicalId, LiquidMark.Empty));
        Assert.NotEqual(canonical, new JarType(canonicalId, LiquidMark.Yang));
    }

    [Fact]
    public void SameNumericTypeIdKeepsEmptyYinAndYangJarStatesDistinct()
    {
        var id = new ShapeId(9001);
        var empty = new JarType(id, LiquidMark.Empty);
        var yin = new JarType(id, LiquidMark.Yin);
        var yang = new JarType(id, LiquidMark.Yang);

        Assert.NotEqual(empty, yin);
        Assert.NotEqual(empty, yang);
        Assert.NotEqual(yin, yang);

        var yinDemand = new OrderDemand(OrderType.A, new Dictionary<JarType, int>
        {
            [yin] = 3,
            [new JarType(new ShapeId(9002), LiquidMark.Yin)] = 2,
        });
        var yangDemand = new OrderDemand(OrderType.B, new Dictionary<JarType, int>
        {
            [yang] = 4,
        });

        Assert.Equal(5, yinDemand.TotalJars);
        Assert.Equal(3, yinDemand.Counts[yin]);
        Assert.Equal(4, yangDemand.Counts[yang]);
    }

    private static IEnumerable<OrderDemandLine> SinglePass(IEnumerable<OrderDemandLine> lines)
    {
        foreach (var line in lines)
        {
            yield return line;
        }
    }

    private static OrderDemandLine Line(string shape, LiquidMark liquid, int count) =>
        new(new ShapeId(shape), liquid, count);

    private static string LiquidName(LiquidMark liquid) => OrderLibrary.LiquidName(liquid);
}
