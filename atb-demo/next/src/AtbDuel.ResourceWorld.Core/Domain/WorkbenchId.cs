namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 工作台实例的稳定身份。
/// <para>
/// 身份在构造时确定，此后不随装配/卸载、槽位或 Generation 改变；它不等于外部装备身份，
/// 也不等于 ExecutionId/CommitId。默认由 <see cref="New"/> 生成；调用方在跨会话恢复或需要
/// 可复现测试时可以显式传入同一身份（调用方负责保存与还原）。
/// </para>
/// </summary>
internal readonly record struct WorkbenchId(Guid Value)
{
    /// <summary>生成一个新的工作台身份。作用域是当前进程内的 Guid 空间。</summary>
    public static WorkbenchId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("N");
}
