namespace JarSystem.V3.Core.Domain;

/// <summary>
/// 记录活跃 Execution 对区域拓扑的依赖，用于阻止执行期间卸载其工作台。
/// 只拥有依赖关系索引，不拥有 Execution 生命周期或 Zone 状态。
/// </summary>
internal sealed class WorldExecutionDependencyIndex
{
    private readonly Dictionary<int, HashSet<Zone>> _dependencies = [];

    public void Register(int executionId, IEnumerable<Zone> zones)
    {
        if (executionId <= 0) throw new ArgumentOutOfRangeException(nameof(executionId));
        ArgumentNullException.ThrowIfNull(zones);
        _dependencies[executionId] = new HashSet<Zone>(zones, ReferenceEqualityComparer.Instance);
    }

    public void Unregister(int executionId) => _dependencies.Remove(executionId);

    public bool Contains(int executionId) => _dependencies.ContainsKey(executionId);

    public bool ContainsExecution(int executionId) => _dependencies.ContainsKey(executionId);

    public bool HasActiveExecutionDependingOn(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return _dependencies.Values.Any(zones => zones.Contains(zone));
    }
}
