using AtbDuel.ResourceWorld.Core.Domain;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// 批次 B 的契约测试：物理层 Check 族的一致性。
/// 判据是"控制流不得由拒绝原因的文案决定"，以及"同一语义条件在 Check 族内处理方式一致"。
/// </summary>
public sealed class ZoneCheckContractTests
{
    // ---------- H-07：RemoveJar 的控制流不得依赖拒绝文案 ----------

    [Fact]
    public void RejectionKindIsStructuralNotTextual()
    {
        // 拒绝结果必须携带结构化判据，而不是让调用方去匹配 Reason 的文字。
        var zone = new Zone("源", jarCapacity: 4);
        var jar = TestData.Jar("圆");
        zone.AddJar(jar);
        jar.ExecutionId = 7;

        var check = zone.CheckRemoveJar(jar, executionId: null);

        Assert.False(check.Accepted);
        Assert.Equal(ZoneRejectKind.JarOccupiedByOtherExecution, check.Kind);
    }

    [Fact]
    public void OccupiedJarStillThrowsFromRemoveJarRegardlessOfReasonText()
    {
        // 行为不变：属主之外移除被占用的 jar 抛异常。
        // 判据从"Reason 含'占用'"换成结构化 Kind。
        var zone = new Zone("源", jarCapacity: 4);
        var jar = TestData.Jar("圆");
        zone.AddJar(jar);
        jar.ExecutionId = 7;

        Assert.Throws<InvalidOperationException>(() => zone.RemoveJar(jar));
        Assert.Contains(jar, zone.Jars);
    }

    [Fact]
    public void NonOccupiedRejectionStillReturnsFalse()
    {
        var zone = new Zone("源", jarCapacity: 4);
        var absent = TestData.Jar("圆");

        var check = zone.CheckRemoveJar(absent);

        Assert.False(check.Accepted);
        Assert.NotEqual(ZoneRejectKind.JarOccupiedByOtherExecution, check.Kind);
        Assert.False(zone.RemoveJar(absent));
    }

    // ---------- H-23：Check 族对"jar 不属于本次执行"处理方式一致 ----------

    [Fact]
    public void TransferCheckRejectsOccupiedJarInsteadOfThrowing()
    {
        var source = new Zone("源", jarCapacity: 4);
        var target = new Zone("目标", jarCapacity: 4);
        var jar = TestData.Jar("圆");
        source.AddJar(jar);
        jar.ExecutionId = 7;

        // Check 族的约定是"只读复核，返回结构化结果"；抛异常属于另一类契约。
        var check = source.CheckTransferJarTo(target, jar, executionId: 3);

        Assert.False(check.Accepted);
        Assert.Equal(ZoneRejectKind.JarOccupiedByOtherExecution, check.Kind);
        Assert.Contains(jar, source.Jars);
        Assert.DoesNotContain(jar, target.Jars);
    }

    [Fact]
    public void RemoveAndTransferChecksAgreeOnOccupiedJarKind()
    {
        var source = new Zone("源", jarCapacity: 4);
        var target = new Zone("目标", jarCapacity: 4);
        var jar = TestData.Jar("圆");
        source.AddJar(jar);
        jar.ExecutionId = 7;

        var remove = source.CheckRemoveJar(jar, executionId: 3);
        var transfer = source.CheckTransferJarTo(target, jar, executionId: 3);

        Assert.Equal(remove.Kind, transfer.Kind);
        Assert.Equal(remove.Accepted, transfer.Accepted);
    }

    // ---------- H-13：双参预留重载不得把普通区解析为 Empty ----------

    [Fact]
    public void TwoArgumentReservationOverloadsRejectPlainZone()
    {
        // 双参重载的语义是"按本区当前液种"；普通区没有单一液种，
        // 解析为 LiquidMark.Empty 会静默 no-op 或插入一条永不匹配的 Empty 预留。
        var zone = new Zone("普通区", liquidCapacity: 4);
        Assert.True(zone.TryAddLiquid(LiquidMark.Yang, 2));
        Assert.True(zone.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 5));

        Assert.Throws<InvalidOperationException>(() => zone.ConsumeReservedLiquid(5, 1));
        Assert.Throws<InvalidOperationException>(() => zone.AddReservedLiquid(5, 1));

        // 账本不被污染：预留仍为 2，AvailableLiquidCount 不被 Empty 预留压低。
        Assert.Equal(2, zone.ReservedLiquidCountFor(5, LiquidMark.Yang));
        Assert.Equal(0, zone.AvailableLiquidCount);
        Assert.DoesNotContain(
            zone.LiquidReservationDetailsSnapshot(),
            pair => pair.Key.Type == LiquidMark.Empty);
    }

    [Fact]
    public void TwoArgumentReservationOverloadsStillWorkOnWorkbenchZone()
    {
        var workbench = TestData.MainWorkbench(storedLiquidCount: 2);
        var zone = new Zone("工作台区", workbench);
        Assert.True(zone.TryReserveLiquid(LiquidMark.Yang, 2, executionId: 5));

        zone.ConsumeReservedLiquid(5, 1);
        Assert.Equal(1, zone.ReservedLiquidCountFor(5, LiquidMark.Yang));

        zone.AddReservedLiquid(5, 1);
        Assert.Equal(2, zone.ReservedLiquidCountFor(5, LiquidMark.Yang));
    }
}
