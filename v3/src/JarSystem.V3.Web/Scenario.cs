using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Web;

public sealed record WorkbenchConfigDto(
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<string> AcceptedLiquids,
    string StoredLiquidType,
    int StoredLiquidCount,
    int JarCapacity,
    int LiquidCapacity);

public sealed record InitialJarDto(string Zone, string Shape, string Liquid);

public sealed record WorldConfigDto(
    WorkbenchConfigDto Main,
    WorkbenchConfigDto Secondary,
    IReadOnlyList<InitialJarDto> Jars);

public sealed record DemandConfigDto(string Shape, string Liquid, int Count);

public sealed record OrderConfigDto(string Type, IReadOnlyList<DemandConfigDto> Demand);

public sealed record ScenarioDto(string Name, WorldConfigDto World, IReadOnlyList<OrderConfigDto> Orders);

public sealed record PresetInfoDto(string Name);

/// <summary>场景配置和领域对象之间的翻译。所有输入校验集中在这里。</summary>
public static class ScenarioBuilder
{
    public static WorldConfigDto Clone(WorldConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new WorldConfigDto(
            Clone(config.Main),
            Clone(config.Secondary),
            Array.AsReadOnly(config.Jars.Select(jar => new InitialJarDto(jar.Zone, jar.Shape, jar.Liquid)).ToArray()));
    }

    public static WorkbenchConfigDto Clone(WorkbenchConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new WorkbenchConfigDto(
            Array.AsReadOnly(config.MainShapes.ToArray()),
            Array.AsReadOnly(config.ExtraShapes.ToArray()),
            Array.AsReadOnly(config.AcceptedLiquids.ToArray()),
            config.StoredLiquidType,
            config.StoredLiquidCount,
            config.JarCapacity,
            config.LiquidCapacity);
    }

    public static OrderConfigDto Clone(OrderConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new OrderConfigDto(
            config.Type,
            Array.AsReadOnly(config.Demand
                .Select(demand => new DemandConfigDto(demand.Shape, demand.Liquid, demand.Count))
                .ToArray()));
    }

    public static IReadOnlyList<OrderConfigDto> CloneOrders(IEnumerable<OrderConfigDto> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
        return Array.AsReadOnly(orders.Select(Clone).ToArray());
    }

    public static ScenarioDto Clone(ScenarioDto scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        return new ScenarioDto(scenario.Name, Clone(scenario.World), CloneOrders(scenario.Orders));
    }

    public static (World World, IReadOnlyList<OrderDemand> Orders) Build(
        WorldConfigDto worldConfig,
        IReadOnlyList<OrderConfigDto> orderConfigs)
    {
        ArgumentNullException.ThrowIfNull(worldConfig);
        ArgumentNullException.ThrowIfNull(orderConfigs);

        var world = new World(ToWorkbench(worldConfig.Main), ToWorkbench(worldConfig.Secondary));
        foreach (var jar in worldConfig.Jars)
        {
            var zone = ResolveZone(world, jar.Zone);
            var added = world.BootstrapAddJar(zone, new Jar(new JarType(Shape(jar.Shape), ParseLiquid(jar.Liquid))));
            if (!added.Accepted)
            {
                throw new InvalidOperationException($"初始场景无法向 {zone.Name} 放置 jar：{added.Message}");
            }
        }

        var sealedResult = world.Seal();
        if (!sealedResult.Accepted)
        {
            throw new InvalidOperationException($"初始场景无法封存世界：{sealedResult.Message}");
        }

        return (world, orderConfigs.Select(ToOrder).ToList());
    }

    public static WorldConfigDto Capture(World world)
    {
        var main = world.Main.Workbench ?? throw new InvalidOperationException("主工作台区缺少工作台。");
        var secondary = world.Secondary.Workbench ?? throw new InvalidOperationException("从工作台区缺少工作台。");
        var jars = new List<InitialJarDto>();
        AddJars("resource", world.Resource, jars);
        AddJars("main", world.Main, jars);
        AddJars("secondary", world.Secondary, jars);
        return new WorldConfigDto(CaptureWorkbench(main), CaptureWorkbench(secondary), Array.AsReadOnly(jars.ToArray()));
    }

    public static Workbench ToWorkbench(WorkbenchConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new Workbench(
            config.JarCapacity,
            config.LiquidCapacity,
            config.MainShapes.Select(Shape),
            config.ExtraShapes.Select(Shape),
            config.AcceptedLiquids.Select(ParseLiquid),
            ParseLiquid(config.StoredLiquidType),
            config.StoredLiquidCount);
    }

    public static OrderDemand ToOrder(OrderConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var type = config.Type.Trim().ToUpperInvariant() switch
        {
            "A" => OrderType.A,
            "B" => OrderType.B,
            _ => throw new ArgumentException($"订单类型只能是 A 或 B：{config.Type}"),
        };

        var counts = new Dictionary<JarType, int>();
        foreach (var demand in config.Demand)
        {
            var key = new JarType(Shape(demand.Shape), ParseLiquid(demand.Liquid));
            counts[key] = counts.GetValueOrDefault(key) + demand.Count;
        }

        return new OrderDemand(type, counts);
    }

    public static Zone ResolveZone(World world, string zoneId) => zoneId.Trim() switch
    {
        "resource" => world.Resource,
        "main" => world.Main,
        "secondary" => world.Secondary,
        _ => throw new ArgumentException($"未知区域：{zoneId}"),
    };

    public static ShapeId Shape(string value) => new(value);

    public static LiquidMark ParseLiquid(string value) => value.Trim() switch
    {
        "阴" => LiquidMark.Yin,
        "阳" => LiquidMark.Yang,
        "空" => LiquidMark.Empty,
        _ => throw new ArgumentException($"未知液性：{value}"),
    };

    public static string LiquidName(LiquidMark mark) => mark switch
    {
        LiquidMark.Yin => "阴",
        LiquidMark.Yang => "阳",
        _ => "空",
    };

    private static WorkbenchConfigDto CaptureWorkbench(Workbench workbench) => new(
        Array.AsReadOnly(workbench.MainShapes.Select(s => s.Value).ToArray()),
        Array.AsReadOnly(workbench.ExtraShapes.Select(s => s.Value).ToArray()),
        Array.AsReadOnly(workbench.AcceptedLiquids.Select(LiquidName).ToArray()),
        LiquidName(workbench.StoredLiquidType),
        workbench.StoredLiquidCount,
        workbench.JarCapacity,
        workbench.LiquidCapacity);

    private static void AddJars(string zone, Zone source, List<InitialJarDto> jars)
    {
        foreach (var jar in source.Jars)
        {
            jars.Add(new InitialJarDto(zone, jar.Type.Shape.Value, LiquidName(jar.Type.Liquid)));
        }
    }
}
