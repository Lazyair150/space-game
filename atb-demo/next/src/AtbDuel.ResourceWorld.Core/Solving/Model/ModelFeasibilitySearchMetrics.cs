namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>一次库存匹配搜索的诊断计数；不参与规则判定或路径代价。</summary>
internal sealed record ModelFeasibilitySearchMetrics(
    long VisitedNodes,
    long InventoryPruned,
    long SharedInventoryPruned,
    long CapacityPruned,
    long CostBoundPruned,
    long CompleteCandidates)
{
    public long TotalPruned => InventoryPruned + SharedInventoryPruned + CapacityPruned + CostBoundPruned;
}
