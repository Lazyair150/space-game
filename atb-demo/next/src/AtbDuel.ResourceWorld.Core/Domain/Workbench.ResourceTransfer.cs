namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed partial class Workbench
{
    /// <summary>
    /// Applies the final stored-liquid count of an already validated resource-transfer script.
    /// Shape modifications and jar moves are performed by <see cref="World"/> inside its
    /// ResourceTransfer transition; this primitive never changes the stored liquid kind.
    /// </summary>
    internal void ApplyResourceTransferStoredLiquidCount(int finalCount)
    {
        if (finalCount < 0 || finalCount > LiquidCapacity)
        {
            throw new InvalidOperationException(
                $"资源转移后的工作台存量液越界：{finalCount}/{LiquidCapacity}。");
        }

        _storedLiquidCount = finalCount;
    }
}
