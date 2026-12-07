using JarSystem.V3.Core.Domain;

namespace FpsWorld;

/// <summary>
/// FPS 语义适配：游戏元素通过 V3 ShapeId 表达。
/// Core 只看 ShapeId 身份，不认识火/电/冰。
/// </summary>
internal enum ElementKind
{
    Fire,
    Lightning,
    Ice,
}

internal static class ElementJarMapping
{
    private static readonly IReadOnlyDictionary<ElementKind, ShapeId> ElementShapes =
        new Dictionary<ElementKind, ShapeId>
        {
            [ElementKind.Fire] = new(JarShapeKind.Circle),
            [ElementKind.Lightning] = new(JarShapeKind.Square),
            [ElementKind.Ice] = new(JarShapeKind.Long),
        };

    private static readonly IReadOnlyDictionary<ShapeId, string> ShapeElements =
        ElementShapes.ToDictionary(
            pair => pair.Value,
            pair => DisplayName(pair.Key));

    public static ShapeId ShapeFor(ElementKind element) =>
        ElementShapes.TryGetValue(element, out var shape)
            ? shape
            : throw new ArgumentOutOfRangeException(nameof(element), element, "没有配置对应的 V3 Jar ShapeId。");

    public static string DisplayName(ElementKind element) => element switch
    {
        ElementKind.Fire => "火",
        ElementKind.Lightning => "电",
        ElementKind.Ice => "冰",
        _ => throw new ArgumentOutOfRangeException(nameof(element)),
    };

    public static string DisplayNameFor(ShapeId shape) =>
        ShapeElements.TryGetValue(shape, out var element) ? element : "未映射";
}
