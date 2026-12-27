using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

/// <summary>
/// 编译阶段的单个模块定义与启用状态。该计划只包含已通过准备聚合验证的数据，
/// 编译器负责把它们安装到新建的 AuthoritySession。
/// </summary>
internal sealed record PreparationProducerModulePlan(
    ProducerModuleDefinition Definition,
    bool Enabled);

internal sealed record PreparationWorkbenchModulePlan(
    WorkbenchModuleDefinition Definition,
    bool Enabled);

internal sealed record PreparationOrderModulePlan(
    OrderModuleDefinition Definition,
    bool Enabled);

internal sealed record PreparationUnitModulePlan(
    int UnitId,
    IReadOnlyList<PreparationProducerModulePlan> Producers,
    IReadOnlyList<PreparationWorkbenchModulePlan> Workbenches,
    IReadOnlyList<PreparationOrderModulePlan> Orders);

/// <summary>
/// 将准备聚合已经确认并锁定的配置编译为真实 AuthoritySession。
/// 该协作者不拥有准备状态、不修改 Revision，也不参与准备命令校验。
/// </summary>
internal static class PreparationCompiler
{
    public static AuthoritySession Compile(
        AuthoritySetup setup,
        IReadOnlyList<PreparationUnitModulePlan> modulePlans)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(modulePlans);

        var session = AuthoritySession.Create(setup);
        try
        {
            foreach (var unit in modulePlans)
            {
                foreach (var item in unit.Producers)
                {
                    var producer = session.CreateProducer(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, producer.Id.Value), unit.UnitId, "producer disable");
                    }
                }

                foreach (var item in unit.Workbenches)
                {
                    var workbench = session.CreateWorkbench(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, workbench.Id.Value), unit.UnitId, "workbench disable");
                    }
                }

                foreach (var item in unit.Orders)
                {
                    var order = session.CreateOrder(unit.UnitId, item.Definition);
                    RequireInstall(session.InstallModule(unit.UnitId, order.Id.Value), unit.UnitId, "order");
                    if (!item.Enabled)
                    {
                        RequireInstall(session.DisableModule(unit.UnitId, order.Id.Value), unit.UnitId, "order disable");
                    }
                }
            }

            session.BindController(PlayerSide.Player0, new LocalHumanController("local-human-p0"));
            session.BindController(PlayerSide.Player1, new LocalHumanController("local-human-p1"));
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static void RequireInstall(AuthorityChangeResult result, int unitId, string kind)
    {
        if (!result.Accepted)
        {
            throw new InvalidOperationException($"Could not install {kind} for unit {unitId}: {result.RejectCode}");
        }
    }
}
