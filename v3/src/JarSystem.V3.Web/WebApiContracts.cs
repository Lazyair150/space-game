using JarSystem.V3.Contracts;

namespace JarSystem.V3.Web;

public sealed record CreateWorkbenchRequest(
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<string> MainShapes,
    IReadOnlyList<string> ExtraShapes,
    IReadOnlyList<V3Liquid> AcceptedLiquids,
    V3Liquid StoredLiquidType,
    int StoredLiquidCount,
    Guid? Identity = null);

public sealed record AttachWorkbenchRequest(V3Zone Slot, V3WorkbenchId WorkbenchId);
public sealed record AddJarRequest(V3Zone Zone, V3JarType Type, Guid? Identity = null);
public sealed record RemoveJarRequest(V3Zone Zone, V3JarId JarId);
public sealed record TransferJarRequest(V3ResourceAddress Source, V3ResourceAddress Target, V3JarId JarId);
public sealed record AddLiquidRequest(V3Zone Zone, V3Liquid Type, int Count);
public sealed record RemoveLiquidRequest(V3Zone Zone, int Count, V3Liquid? Type = null);
public sealed record TransferLiquidRequest(V3ResourceAddress Source, V3ResourceAddress Target, V3Liquid Type);
public sealed record OrderLineRequest(V3JarType Type, int Count);
public sealed record OrderRequest(V3OrderType Type, IReadOnlyList<OrderLineRequest> Lines);
public sealed record OrderBatchPreviewItem(string OrderId, string Name, OrderRequest Request);
public sealed record OrderBatchPreviewRequest(IReadOnlyList<OrderBatchPreviewItem> Orders);
public sealed record AbortExecutionRequest(string Reason);
public sealed record RunSchedulerRequest(int MaxTicks = 10000);

public static class OrderRequestMapper
{
    public static V3OrderRequest ToContract(this OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var counts = new Dictionary<V3JarType, int>();
        foreach (var line in request.Lines ?? Array.Empty<OrderLineRequest>())
        {
            if (line is null) throw new ArgumentException("订单需求行不能为空。");
            if (line.Count <= 0) throw new ArgumentException("订单需求数量必须大于零。");
            counts[line.Type] = checked(counts.GetValueOrDefault(line.Type) + line.Count);
        }
        if (counts.Count == 0) throw new ArgumentException("订单至少需要一条 Jar 需求。");
        return new V3OrderRequest(request.Type, counts);
    }
}
