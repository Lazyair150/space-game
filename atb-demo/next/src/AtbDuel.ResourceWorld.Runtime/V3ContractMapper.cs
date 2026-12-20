using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;
using V3Model = global::AtbDuel.ResourceWorld.Core.Solving.Model;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Anti-corruption mapper between stable V3 Contracts and Core domain types.
/// Owns shape-catalog validation and all bidirectional type/identity translation;
/// it does not own World or Session lifecycle state.
/// </summary>
internal sealed class V3ContractMapper
{
    private readonly Dictionary<string, V3ShapeDefinition> _shapeByName;
    private readonly Dictionary<int, V3ShapeDefinition> _shapeById;

    public V3ContractMapper(IReadOnlyList<V3ShapeDefinition>? definitions)
    {
        ShapeCatalog = ValidateShapeCatalog(definitions);
        _shapeByName = ShapeCatalog.ToDictionary(shape => shape.Name, StringComparer.Ordinal);
        _shapeById = ShapeCatalog.ToDictionary(shape => shape.Id);
    }

    public IReadOnlyList<V3ShapeDefinition> ShapeCatalog { get; }

    public bool TryGetShape(int id, out V3ShapeDefinition shape) =>
        _shapeById.TryGetValue(id, out shape!);

    public V3Domain.Workbench CreateCoreWorkbench(V3WorkbenchDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.MainShapes);
        ArgumentNullException.ThrowIfNull(definition.ExtraShapes);
        ArgumentNullException.ThrowIfNull(definition.AcceptedLiquids);
        if (definition.Identity == Guid.Empty)
            throw new ArgumentException("Workbench Identity 不能是空 GUID。", nameof(definition));

        var identity = definition.Identity is { } value
            ? new V3Domain.WorkbenchId(value)
            : V3Domain.WorkbenchId.New();
        return new V3Domain.Workbench(
            definition.JarCapacity,
            definition.LiquidCapacity,
            definition.MainShapes.Select(shape => new V3Domain.ShapeId(ResolveShapeId(shape))),
            definition.ExtraShapes.Select(shape => new V3Domain.ShapeId(ResolveShapeId(shape))),
            definition.AcceptedLiquids.Select(ToCore),
            ToCore(definition.StoredLiquidType),
            definition.StoredLiquidCount,
            identity);
    }

    public V3Domain.JarType ToCore(V3JarType type)
    {
        if (!_shapeByName.TryGetValue(type.Shape, out var shape))
            throw new ArgumentException($"未在当前 World ShapeCatalog 中注册形状：{type.Shape}。", nameof(type));
        return new V3Domain.JarType(new V3Domain.JarTypeId(shape.Id), ToCore(type.Liquid));
    }

    public static V3Domain.LiquidMark ToCore(V3Liquid liquid) => liquid switch
    {
        V3Liquid.Empty => V3Domain.LiquidMark.Empty,
        V3Liquid.Yin => V3Domain.LiquidMark.Yin,
        V3Liquid.Yang => V3Domain.LiquidMark.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    public V3JarType ToApi(V3Domain.ShapeId shapeId, V3Domain.LiquidMark liquid)
    {
        if (!_shapeById.TryGetValue(shapeId.Id, out var shape))
            throw new InvalidOperationException($"Core 返回了未注册的形状 ID：{shapeId.Id}。");
        return new V3JarType(shape.Name, ToApi(liquid));
    }

    public V3JarType ToApi(V3Domain.JarType type)
    {
        if (!_shapeById.TryGetValue(type.TypeId.Value, out var shape))
            throw new InvalidOperationException($"Core 返回了未注册的形状 ID：{type.TypeId.Value}。");
        return new V3JarType(shape.Name, ToApi(type.Liquid));
    }

    public static V3Liquid ToApi(V3Domain.LiquidMark liquid) => liquid switch
    {
        V3Domain.LiquidMark.Empty => V3Liquid.Empty,
        V3Domain.LiquidMark.Yin => V3Liquid.Yin,
        V3Domain.LiquidMark.Yang => V3Liquid.Yang,
        _ => throw new ArgumentOutOfRangeException(nameof(liquid)),
    };

    public static V3WorkbenchId ToApi(V3Domain.WorkbenchId id) => new(id.Value);

    public static V3Zone ToApiZone(int zone) => zone switch
    {
        V3Model.ModelState.Resource => V3Zone.Resource,
        V3Model.ModelState.Main => V3Zone.Main,
        V3Model.ModelState.Secondary => V3Zone.Secondary,
        V3Model.ModelState.Order => V3Zone.Order,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    public V3Zone ToApi(V3Domain.Zone zone, V3Domain.World world)
    {
        if (ReferenceEquals(zone, world.Resource)) return V3Zone.Resource;
        if (ReferenceEquals(zone, world.Main)) return V3Zone.Main;
        if (ReferenceEquals(zone, world.Secondary)) return V3Zone.Secondary;
        if (ReferenceEquals(zone, world.Order)) return V3Zone.Order;
        throw new ArgumentException("Zone 不属于该 World。", nameof(zone));
    }

    private int ResolveShapeId(string name) =>
        _shapeByName.TryGetValue(name, out var shape)
            ? shape.Id
            : throw new ArgumentException($"Workbench 引用了未注册形状：{name}。", nameof(name));

    private static IReadOnlyList<V3ShapeDefinition> ValidateShapeCatalog(
        IReadOnlyList<V3ShapeDefinition>? definitions)
    {
        IReadOnlyList<V3ShapeDefinition> catalog = definitions ??
        [
            new V3ShapeDefinition(1, "圆", "○", "#60a5fa"),
            new V3ShapeDefinition(2, "方", "□", "#a78bfa"),
            new V3ShapeDefinition(3, "长", "▱", "#34d399"),
            new V3ShapeDefinition(4, "三角", "△", "#fbbf24"),
        ];

        if (catalog.Count == 0)
            throw new ArgumentException("ShapeCatalog 至少需要一个形状。", nameof(definitions));
        if (catalog.Any(shape => shape is null || shape.Id <= 0 || string.IsNullOrWhiteSpace(shape.Name) ||
                                 string.IsNullOrWhiteSpace(shape.Symbol) || shape.Color is null ||
                                 !System.Text.RegularExpressions.Regex.IsMatch(shape.Color, "^#[0-9a-fA-F]{6}$")))
            throw new ArgumentException("形状 ID 必须为正整数，名称、符号和颜色不能为空。", nameof(definitions));
        if (catalog.Select(shape => shape.Id).Distinct().Count() != catalog.Count)
            throw new ArgumentException("ShapeCatalog 中的形状 ID 不能重复。", nameof(definitions));
        if (catalog.Select(shape => shape.Name).Distinct(StringComparer.Ordinal).Count() != catalog.Count)
            throw new ArgumentException("ShapeCatalog 中的形状名称不能重复。", nameof(definitions));
        return Array.AsReadOnly(catalog.OrderBy(shape => shape.Id).ToArray());
    }
}
