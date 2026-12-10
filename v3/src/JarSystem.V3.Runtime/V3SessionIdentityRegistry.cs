using System.Diagnostics.CodeAnalysis;
using JarSystem.V3.Contracts;
using V3Domain = global::JarSystem.V3.Core.Domain;
using V3Solving = global::JarSystem.V3.Core.Solving;

namespace JarSystem.V3.Runtime;

internal sealed class V3SessionIdentityRegistry
{
    private readonly Dictionary<V3WorkbenchId, V3Domain.Workbench> _workbenches = [];
    private readonly Dictionary<V3JarId, V3Domain.Jar> _jars = [];
    private readonly Dictionary<V3Domain.Jar, V3JarId> _jarIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<V3ExecutionHandle, V3Solving.Execution> _executions = [];
    private readonly Dictionary<V3Solving.Execution, V3ExecutionHandle> _executionHandles =
        new(ReferenceEqualityComparer.Instance);

    internal IEnumerable<KeyValuePair<V3WorkbenchId, V3Domain.Workbench>> Workbenches => _workbenches;
    internal IEnumerable<KeyValuePair<V3ExecutionHandle, V3Solving.Execution>> Executions => _executions;

    internal bool ContainsWorkbench(V3WorkbenchId id) => _workbenches.ContainsKey(id);
    internal bool TryGetWorkbench(V3WorkbenchId id, [NotNullWhen(true)] out V3Domain.Workbench? workbench) =>
        _workbenches.TryGetValue(id, out workbench);

    internal void RegisterWorkbench(V3Domain.Workbench workbench)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        var id = new V3WorkbenchId(workbench.Id.Value);
        if (_workbenches.TryGetValue(id, out var existing) && !ReferenceEquals(existing, workbench))
            throw new InvalidOperationException($"Workbench 身份重复：{id}。");
        _workbenches[id] = workbench;
    }

    internal bool TryGetJar(V3JarId id, [NotNullWhen(true)] out V3Domain.Jar? jar) =>
        _jars.TryGetValue(id, out jar);

    internal V3JarId RegisterJar(V3Domain.Jar jar)
    {
        ArgumentNullException.ThrowIfNull(jar);
        if (_jarIds.TryGetValue(jar, out var existing))
        {
            if (!_jars.TryGetValue(existing, out var registered) || !ReferenceEquals(registered, jar))
                throw new InvalidOperationException($"Jar 反向身份索引不一致：{existing}。");
            return existing;
        }

        var id = GetJarId(jar);
        if (_jars.ContainsKey(id))
            throw new InvalidOperationException($"Jar 身份重复：{id}。");

        _jars.EnsureCapacity(_jars.Count + 1);
        _jarIds.EnsureCapacity(_jarIds.Count + 1);
        _jars.Add(id, jar);
        try { _jarIds.Add(jar, id); }
        catch { _jars.Remove(id); throw; }
        return id;
    }

    internal void UnregisterJar(V3Domain.Jar jar, V3JarId id)
    {
        if (!_jars.TryGetValue(id, out var registered) || !ReferenceEquals(registered, jar) ||
            !_jarIds.TryGetValue(jar, out var reverseId) || reverseId != id)
            throw new InvalidOperationException($"Jar 身份索引无法安全回滚：{id}。");
        _jars.Remove(id);
        _jarIds.Remove(jar);
    }

    internal void ReconcileActiveJars(IEnumerable<V3Domain.Jar> activeJars)
    {
        ArgumentNullException.ThrowIfNull(activeJars);
        var active = new HashSet<V3Domain.Jar>(activeJars, ReferenceEqualityComparer.Instance);
        foreach (var pair in _jarIds.ToArray())
        {
            if (active.Contains(pair.Key)) continue;
            _jarIds.Remove(pair.Key);
            if (_jars.TryGetValue(pair.Value, out var registered) && ReferenceEquals(registered, pair.Key))
                _jars.Remove(pair.Value);
        }
    }

    internal void RegisterExecution(V3ExecutionHandle handle, V3Solving.Execution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        _executions.EnsureCapacity(_executions.Count + 1);
        _executionHandles.EnsureCapacity(_executionHandles.Count + 1);
        _executions.Add(handle, execution);
        try
        {
            _executionHandles.Add(execution, handle);
        }
        catch
        {
            _executions.Remove(handle);
            throw;
        }
    }

    internal bool TryGetExecution(V3ExecutionHandle handle, [NotNullWhen(true)] out V3Solving.Execution? execution) =>
        _executions.TryGetValue(handle, out execution);

    internal V3ExecutionHandle GetExecutionHandle(V3Solving.Execution execution) => _executionHandles[execution];

    internal V3ExecutionHandle? FindExecutionHandle(int? executionId)
    {
        if (executionId is null) return null;
        var execution = _executions.Values.FirstOrDefault(item => item.ExecutionId == executionId);
        return execution is null ? null : _executionHandles[execution];
    }

    internal void Clear()
    {
        _workbenches.Clear();
        _jars.Clear();
        _jarIds.Clear();
        _executions.Clear();
        _executionHandles.Clear();
    }

    internal static V3JarId GetJarId(V3Domain.Jar jar) => new(jar.Id.Value);
}
