namespace AtbDuel.ResourceWorld.Core.Domain;

/// <summary>
/// 一只 Jar 的稳定身份。
/// <para>
/// 身份在构造时确定，此后不随所在 Zone、形状、液性或被哪次 Execution 占用而改变；
/// 它不等于 <see cref="Jar.ExecutionId"/>（占用关系）或 CommitId（提交事件）。
/// 默认由 <see cref="New"/> 生成；调用方在跨会话恢复、重放或需要可复现测试时
/// 可以显式传入同一身份（调用方负责保存与还原），与 <see cref="WorkbenchId"/> 同构。
/// </para>
/// <para>
/// 该身份是 Host 侧投影（例如逐 Jar 库存输送带）与 V3 提交事实之间的一一对应依据。
/// Runtime 的 <c>V3JarId</c> 由本身份派生，不再自行生成，因此同一只 Jar 在
/// 同一份命令日志的重放中保持同一身份。
/// </para>
/// </summary>
internal readonly record struct JarId(Guid Value)
{
    /// <summary>生成一个新的 Jar 身份。作用域是当前进程内的 Guid 空间。</summary>
    public static JarId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("N");
}
