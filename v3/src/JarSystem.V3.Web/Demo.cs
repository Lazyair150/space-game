namespace JarSystem.V3.Web;

/// <summary>默认沙盒场景：起点是世界配置 + 订单配置，之后完全由用户改。</summary>
internal static class Demo
{
    public static WorldConfigDto DefaultWorld => new(
        new WorkbenchConfigDto(
            new[] { "圆", "方" },
            new[] { "三角" },
            new[] { "阳" },
            "阳",
            2,
            7,
            7),
        new WorkbenchConfigDto(
            new[] { "长" },
            new[] { "三角" },
            new[] { "阳" },
            "阳",
            0,
            7,
            7),
        new List<InitialJarDto>
        {
            new("main", "方", "空"),
            new("secondary", "三角", "空"),
            new("resource", "圆", "空"),
        });

    public static IReadOnlyList<OrderConfigDto> DefaultOrders => new List<OrderConfigDto>
    {
        new("B", new List<DemandConfigDto>
        {
            new("长", "空", 1),
            new("三角", "空", 1),
        }),
        new("B", new List<DemandConfigDto>
        {
            new("长", "空", 1),
        }),
        new("A", new List<DemandConfigDto>
        {
            new("方", "空", 1),
        }),
        new("A", new List<DemandConfigDto>
        {
            new("长", "阳", 1),
        }),
        new("A", new List<DemandConfigDto>
        {
            new("圆", "空", 1),
        }),
    };
}
