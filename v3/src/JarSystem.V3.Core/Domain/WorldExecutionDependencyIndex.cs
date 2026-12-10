namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 活动 Execution 对区域/工作台槽位的依赖索引。
/// 只用于阻止仍被活动执行使用的工作台被卸载，不拥有 Execution 生命周期。
/// </summary>
internal sealed class WorldExecutionDependencyIndex
{
    private readonly Dictionary<int, HashSet<Zone>> _dependencies = [];

    public void Register(int executionId, IEnumerable<Zone> zones)
    {
        _dependencies[executionId] = new HashSet<Zone>(zones, ReferenceEqualityComparer.Instance);
    }

    public void Unregister(int executionId) => _dependencies.Remove(executionId);

    public bool HasActiveExecutionDependingOn(Zone zone) =>
        _dependencies.Values.Any(zones => zones.Contains(zone));
}
