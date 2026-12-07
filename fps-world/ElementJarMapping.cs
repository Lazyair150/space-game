namespace FpsWorld;

/// <summary>
/// FPS 语义适配：游戏元素通过 V3 契约层的形状字符串表达。
/// V3 只看形状身份，不认识火/电/冰。
/// </summary>
internal enum ElementKind
{
    Fire,
    Lightning,
    Ice,
}

internal static class ElementJarMapping
{
    private static readonly IReadOnlyDictionary<ElementKind, string> ElementShapes =
        new Dictionary<ElementKind, string>
        {
            [ElementKind.Fire] = "圆",
            [ElementKind.Lightning] = "方",
            [ElementKind.Ice] = "长",
        };

    private static readonly IReadOnlyDictionary<string, string> ShapeElements =
        ElementShapes.ToDictionary(
            pair => pair.Value,
            pair => DisplayName(pair.Key),
            StringComparer.Ordinal);

    public static string ShapeFor(ElementKind element) =>
        ElementShapes.TryGetValue(element, out var shape)
            ? shape
            : throw new ArgumentOutOfRangeException(nameof(element), element, "没有配置对应的 V3 Jar 形状。");

    public static string DisplayName(ElementKind element) => element switch
    {
        ElementKind.Fire => "火",
        ElementKind.Lightning => "电",
        ElementKind.Ice => "冰",
        _ => throw new ArgumentOutOfRangeException(nameof(element)),
    };

    public static string DisplayNameFor(string shape) =>
        ShapeElements.TryGetValue(shape, out var element) ? element : "未映射";
}