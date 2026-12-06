using System.Reflection;
using Xunit;

namespace JarSystem.V3.Tests;

/// <summary>
/// API-003 公开面快照测试：锁定 Contracts 与 Runtime 的公开类型清单。
/// 任何新增/删除公开类型都会使本测试失败，提醒开发者走 docs/43 的版本治理流程（ADR + 语义化版本）。
/// </summary>
public sealed class ApiPublicSurfaceTests
{
    private static string[] PublicTypes(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);
        return assembly.GetExportedTypes()
            .Select(type => type.FullName ?? type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    [Fact]
    public void ContractsPublicSurfaceIsStable()
    {
        Assert.Equal(
            new[]
            {
                "JarSystem.V3.Contracts.V3ApiVersion",
                "JarSystem.V3.Contracts.V3CommandResult",
                "JarSystem.V3.Contracts.V3ErrorCode",
                "JarSystem.V3.Contracts.V3ExecutionHandle",
                "JarSystem.V3.Contracts.V3ExecutionSnapshot",
                "JarSystem.V3.Contracts.V3ExecutionState",
                "JarSystem.V3.Contracts.V3InitialJar",
                "JarSystem.V3.Contracts.V3JarId",
                "JarSystem.V3.Contracts.V3JarSnapshot",
                "JarSystem.V3.Contracts.V3JarType",
                "JarSystem.V3.Contracts.V3Liquid",
                "JarSystem.V3.Contracts.V3OrderRequest",
                "JarSystem.V3.Contracts.V3OrderType",
                "JarSystem.V3.Contracts.V3ResourceAddress",
                "JarSystem.V3.Contracts.V3SchedulerRun",
                "JarSystem.V3.Contracts.V3SchedulerTick",
                "JarSystem.V3.Contracts.V3StateChangedEventArgs",
                "JarSystem.V3.Contracts.V3WorkbenchDefinition",
                "JarSystem.V3.Contracts.V3WorkbenchId",
                "JarSystem.V3.Contracts.V3WorkbenchSnapshot",
                "JarSystem.V3.Contracts.V3WorldId",
                "JarSystem.V3.Contracts.V3WorldOptions",
                "JarSystem.V3.Contracts.V3WorldSnapshot",
                "JarSystem.V3.Contracts.V3Zone",
                "JarSystem.V3.Contracts.V3ZoneSnapshot",
            },
            PublicTypes("JarSystem.V3.Contracts"));
    }

    [Fact]
    public void RuntimePublicSurfaceIsStable()
    {
        Assert.Equal(
            new[] { "JarSystem.V3.Runtime.V3WorldSession" },
            PublicTypes("JarSystem.V3.Runtime"));
    }
}
