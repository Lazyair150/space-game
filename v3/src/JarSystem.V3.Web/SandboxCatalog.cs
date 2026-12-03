using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Web;

/// <summary>
/// 内置测试组件库：工作台、订单、订单模板、可更换配件、整场景。
/// 只提供配置，不直接改世界；页面把它们填入编辑器，或一键载入整场景。
/// </summary>
public static class SandboxCatalog
{
    public static CatalogDto Catalog => new(
        Workbenches,
        Orders,
        OrderTemplates,
        Accessories,
        Scenarios);

    private static readonly IReadOnlyList<WorkbenchPresetDto> WorkbenchPresets =
    [
        new("main-basic", "基础主台", "圆/方主形 + 三角附加，接阳，7/7", ["主台", "阳", "入门"],
            Wb(["圆", "方"], ["三角"], ["阳"], "阳", 0, 7, 7)),
        new("main-yin", "阴液主台", "圆/方主形 + 三角附加，接阴，7/7", ["主台", "阴"],
            Wb(["圆", "方"], ["三角"], ["阴"], "阴", 0, 7, 7)),
        new("main-dual", "双液主台", "圆/方 + 三角/长，阴阳都接，存量阳 1，7/7", ["主台", "双液", "改形"],
            Wb(["圆", "方"], ["三角", "长"], ["阴", "阳"], "阳", 1, 7, 7)),
        new("main-wide", "宽口主台", "圆/方/长 + 三角，接阳，存量阳 2，9/9", ["主台", "大容量"],
            Wb(["圆", "方", "长"], ["三角"], ["阳"], "阳", 2, 9, 9)),
        new("main-tiny", "小容量主台", "圆 + 方，接阳，存量阳 1，3/3", ["主台", "小容量", "压力测试"],
            Wb(["圆"], ["方"], ["阳"], "阳", 1, 3, 3)),
        new("main-triangle", "异形主台", "三角/圆 + 方，接阴，7/7", ["主台", "异形", "阴"],
            Wb(["三角", "圆"], ["方"], ["阴"], "阴", 0, 7, 7)),
        new("secondary-long", "长形从台", "长主形 + 三角附加，接阳，7/7", ["从台", "阳", "长"],
            Wb(["长"], ["三角"], ["阳"], "阳", 0, 7, 7)),
        new("secondary-long-yin", "阴液从台", "长主形 + 三角附加，接阴，7/7", ["从台", "阴", "长"],
            Wb(["长"], ["三角"], ["阴"], "阴", 0, 7, 7)),
        new("secondary-dual", "双液从台", "长/方 + 三角/圆，阴阳都接，存量阴 1，7/7", ["从台", "双液", "改形"],
            Wb(["长", "方"], ["三角", "圆"], ["阴", "阳"], "阴", 1, 7, 7)),
        new("secondary-wide", "宽口从台", "长/方/圆 + 三角，接阳，存量阳 1，9/9", ["从台", "大容量"],
            Wb(["长", "方", "圆"], ["三角"], ["阳"], "阳", 1, 9, 9)),
    ];

    public static IReadOnlyList<WorkbenchPresetDto> Workbenches =>
        Array.AsReadOnly(WorkbenchPresets.Select(Clone).ToArray());

    private static readonly IReadOnlyList<OrderPresetDto> OrderPresets =
    [
        new("a-circle", "A · 圆", "A 路线，只要一只圆", ["A", "单件"],
            Order("A", D("圆", "空", 1))),
        new("a-square", "A · 方", "A 路线，只要一只方", ["A", "单件"],
            Order("A", D("方", "空", 1))),
        new("a-triangle", "A · 三角", "A 路线，只要一只三角", ["A", "附加"],
            Order("A", D("三角", "空", 1))),
        new("a-circle-yang", "A · 圆阳", "A 路线，圆 + 阳（需要工作台存量或罐内阳）", ["A", "装液"],
            Order("A", D("圆", "阳", 1))),
        new("a-square-yang", "A · 方阳", "A 路线，方 + 阳", ["A", "装液"],
            Order("A", D("方", "阳", 1))),
        new("b-long", "B · 长", "B 路线，只要一只长", ["B", "单件"],
            Order("B", D("长", "空", 1))),
        new("b-long-triangle", "B · 长 + 三角", "B 路线，长 + 三角（经典跨台）", ["B", "跨台", "经典"],
            Order("B", D("长", "空", 1), D("三角", "空", 1))),
        new("b-long-yang", "B · 长阳", "B 路线，长 + 阳", ["B", "装液"],
            Order("B", D("长", "阳", 1))),
        new("b-circle-square", "B · 圆 + 方", "B 路线，圆 + 方各一", ["B", "双件"],
            Order("B", D("圆", "空", 1), D("方", "空", 1))),
        new("b-two-long", "B · 双长", "B 路线，长 × 2", ["B", "多件"],
            Order("B", D("长", "空", 1), D("长", "空", 1))),
        new("b-long-triangle-yang", "B · 长 + 三角阳", "B 路线，长 + 三角·阳", ["B", "混合"],
            Order("B", D("长", "空", 1), D("三角", "阳", 1))),
    ];

    public static IReadOnlyList<OrderPresetDto> Orders =>
        Array.AsReadOnly(OrderPresets.Select(Clone).ToArray());

    /// <summary>订单模板库：需求 + 派生的等级/形状/液性/极性，只读快照。</summary>
    public static IReadOnlyList<OrderTemplateDto> OrderTemplates =>
        Array.AsReadOnly(OrderLibrary.Templates.Select(Clone).ToArray());

    private static readonly IReadOnlyList<AccessoryDto> AccessoryPresets =
    [
        new("shape-main-basic", "主形：圆/方", "mainShapes", "把圆、方加进当前工作台主形", ["圆", "方"]),
        new("shape-main-long", "主形：长", "mainShapes", "把长加进当前工作台主形", ["长"]),
        new("shape-main-triangle", "主形：三角", "mainShapes", "把三角加进当前工作台主形", ["三角"]),
        new("shape-extra-triangle", "附加：三角", "extraShapes", "把三角加进当前工作台附加形", ["三角"]),
        new("shape-extra-long", "附加：长", "extraShapes", "把长加进当前工作台附加形", ["长"]),
        new("shape-extra-circle", "附加：圆", "extraShapes", "把圆加进当前工作台附加形", ["圆"]),
        new("liquid-yang", "液性：阳", "liquids", "当前工作台接阳", ["阳"]),
        new("liquid-yin", "液性：阴", "liquids", "当前工作台接阴", ["阴"]),
        new("liquid-dual", "液性：阴阳", "liquids", "当前工作台阴阳都接", ["阴", "阳"]),
        new("stored-yang1", "存量：阳 × 1", "stored", "设置当前工作台存量为阳 1", ["阳", "1"]),
        new("stored-yin2", "存量：阴 × 2", "stored", "设置当前工作台存量为阴 2", ["阴", "2"]),
        new("capacity-wide", "容量：9 / 9", "capacity", "jar 容量 9、液容量 9", ["9", "9"]),
        new("capacity-tiny", "容量：3 / 3", "capacity", "jar 容量 3、液容量 3", ["3", "3"]),
        new("jars-basic", "资源组：基础四件", "jarBundle", "往资源区放 方、方、圆、三角", ["方", "方", "圆", "三角"]),
        new("jars-long", "资源组：长线", "jarBundle", "往资源区放 长、方、三角", ["长", "方", "三角"]),
        new("jars-dual", "资源组：双液", "jarBundle", "往资源区放 圆阳、方阳、长阴", ["圆:阳", "方:阳", "长:阴"]),
    ];

    public static IReadOnlyList<AccessoryDto> Accessories =>
        Array.AsReadOnly(AccessoryPresets.Select(Clone).ToArray());

    private static readonly IReadOnlyList<ScenarioPresetDto> ScenarioPresets =
    [
        new("classic-b", "经典 B：长 + 三角",
            "基础主台 + 长形从台；资源区 方，从区 三角；两张 B 订单。",
            World(
                Wb(["圆", "方"], ["三角"], ["阳"], "阳", 0, 7, 7),
                Wb(["长"], ["三角"], ["阳"], "阳", 0, 7, 7),
                [Jar("resource", "方"), Jar("secondary", "三角")]),
            [Order("B", D("长", "空", 1), D("三角", "空", 1)), Order("B", D("长", "空", 1))]),
        new("classic-a", "经典 A：直达",
            "基础主台 + 长形从台；资源区 方；A 方 + A 圆。",
            World(
                Wb(["圆", "方"], ["三角"], ["阳"], "阳", 0, 7, 7),
                Wb(["长"], ["三角"], ["阳"], "阳", 0, 7, 7),
                [Jar("resource", "方"), Jar("resource", "圆")]),
            [Order("A", D("方", "空", 1)), Order("A", D("圆", "空", 1))]),
        new("dual-liquid", "双液世界",
            "双液主台 + 双液从台；资源区 圆阳、方阳、长阴；A 圆阳、B 长阴、B 长 + 三角。",
            World(
                Wb(["圆", "方"], ["三角", "长"], ["阴", "阳"], "阳", 1, 7, 7),
                Wb(["长", "方"], ["三角", "圆"], ["阴", "阳"], "阴", 1, 7, 7),
                [Jar("resource", "圆", "阳"), Jar("resource", "方", "阳"), Jar("resource", "长", "阴")]),
            [Order("A", D("圆", "阳", 1)), Order("B", D("长", "阴", 1)), Order("B", D("长", "空", 1), D("三角", "空", 1))]),
        new("wide", "宽口压力",
            "宽口主台 + 宽口从台；资源区 圆、方、长；A 方、B 长、B 圆 + 方。",
            World(
                Wb(["圆", "方", "长"], ["三角"], ["阳"], "阳", 2, 9, 9),
                Wb(["长", "方", "圆"], ["三角"], ["阳"], "阳", 1, 9, 9),
                [Jar("resource", "圆"), Jar("resource", "方"), Jar("resource", "长")]),
            [Order("A", D("方", "空", 1)), Order("B", D("长", "空", 1)), Order("B", D("圆", "空", 1), D("方", "空", 1))]),
        new("empty-lab", "空实验室",
            "基础主台（存量阳 1）+ 长形从台；没有资源；A 圆阳、B 长；自己放资源做实验。",
            World(
                Wb(["圆", "方"], ["三角"], ["阳"], "阳", 1, 7, 7),
                Wb(["长"], ["三角"], ["阳"], "阳", 0, 7, 7),
                []),
            [Order("A", D("圆", "阳", 1)), Order("B", D("长", "空", 1))]),
    ];

    public static IReadOnlyList<ScenarioPresetDto> Scenarios =>
        Array.AsReadOnly(ScenarioPresets.Select(Clone).ToArray());

    private static WorkbenchPresetDto Clone(WorkbenchPresetDto preset) => preset with
    {
        Tags = Array.AsReadOnly(preset.Tags.ToArray()),
        Config = ScenarioBuilder.Clone(preset.Config),
    };

    private static OrderPresetDto Clone(OrderPresetDto preset) => preset with
    {
        Tags = Array.AsReadOnly(preset.Tags.ToArray()),
        Config = ScenarioBuilder.Clone(preset.Config),
    };

    private static AccessoryDto Clone(AccessoryDto preset) => preset with
    {
        Values = Array.AsReadOnly(preset.Values.ToArray()),
    };

    private static OrderTemplateDto Clone(OrderTemplate template) => new(
        template.Id,
        template.Name,
        template.Intent,
        template.Tier.ToString().ToLowerInvariant(),
        template.Total,
        template.Shape.Value,
        ScenarioBuilder.LiquidName(template.Liquid),
        template.Polarity.ToString().ToLowerInvariant(),
        Array.AsReadOnly(template.Demand
            .Select(line => new DemandConfigDto(line.Shape.Value, ScenarioBuilder.LiquidName(line.Liquid), line.Count))
            .ToArray()),
        Array.AsReadOnly(template.Tags.ToArray()));

    private static ScenarioPresetDto Clone(ScenarioPresetDto preset) => preset with
    {
        World = ScenarioBuilder.Clone(preset.World),
        Orders = ScenarioBuilder.CloneOrders(preset.Orders),
    };

    private static WorkbenchConfigDto Wb(
        string[] main,
        string[] extra,
        string[] accepted,
        string stored,
        int storedCount,
        int jarCapacity,
        int liquidCapacity) =>
        new(main, extra, accepted, stored, storedCount, jarCapacity, liquidCapacity);

    private static DemandConfigDto D(string shape, string liquid, int count) => new(shape, liquid, count);

    private static OrderConfigDto Order(string type, params DemandConfigDto[] demand) => new(type, demand);

    private static InitialJarDto Jar(string zone, string shape, string liquid = "空") => new(zone, shape, liquid);

    private static WorldConfigDto World(
        WorkbenchConfigDto main,
        WorkbenchConfigDto secondary,
        InitialJarDto[] jars) =>
        new(main, secondary, jars);
}

public sealed record WorkbenchPresetDto(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> Tags,
    WorkbenchConfigDto Config);

public sealed record OrderPresetDto(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> Tags,
    OrderConfigDto Config);

public sealed record AccessoryDto(
    string Id,
    string Name,
    string Kind,
    string Description,
    IReadOnlyList<string> Values);

public sealed record ScenarioPresetDto(
    string Id,
    string Name,
    string Description,
    WorldConfigDto World,
    IReadOnlyList<OrderConfigDto> Orders);

public sealed record OrderTemplateDto(
    string Id,
    string Name,
    string Description,
    string Tier,
    int Total,
    string Shape,
    string Liquid,
    string Polarity,
    IReadOnlyList<DemandConfigDto> Demand,
    IReadOnlyList<string> Tags);

public sealed record CatalogDto(
    IReadOnlyList<WorkbenchPresetDto> Workbenches,
    IReadOnlyList<OrderPresetDto> Orders,
    IReadOnlyList<OrderTemplateDto> OrderTemplates,
    IReadOnlyList<AccessoryDto> Accessories,
    IReadOnlyList<ScenarioPresetDto> Scenarios);
