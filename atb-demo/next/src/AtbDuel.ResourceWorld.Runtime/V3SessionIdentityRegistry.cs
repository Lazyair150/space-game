using System.Diagnostics.CodeAnalysis;
using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;
using V3Solving = global::AtbDuel.ResourceWorld.Core.Solving;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Runtime 的句柄注册表：只负责公开句柄与 Core 对象之间的翻译（工作台与执行）。
/// Jar 的稳定身份与查询由 Core 拥有，Runtime 不再维护 Jar 镜像索引（ADR-0019）。
/// </summary>
internal sealed class V3SessionIdentityRegistry
{
    private readonly Dictionary<V3WorkbenchId, V3Domain.Workbench> _workbenches = [];
    private readonly Dictionary<V3ExecutionHandle, V3Solving.Execution> _executions = [];
    private readonly Dictionary<V3Solving.Execution, V3ExecutionHandle> _executionHandles =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, V3ExecutionHandle> _executionHandlesByExecutionId = [];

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

    internal void RegisterExecution(V3ExecutionHandle handle, V3Solving.Execution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        _executions.EnsureCapacity(_executions.Count + 1);
        _executionHandles.EnsureCapacity(_executionHandles.Count + 1);
        _executionHandlesByExecutionId.EnsureCapacity(_executionHandlesByExecutionId.Count + 1);
        _executions.Add(handle, execution);
        var handleAdded = false;
        var executionIdAdded = false;
        try
        {
            _executionHandles.Add(execution, handle);
            handleAdded = true;
            if (execution.ExecutionId is { } executionId)
            {
                _executionHandlesByExecutionId.Add(executionId, handle);
                executionIdAdded = true;
            }
        }
        catch
        {
            _executions.Remove(handle);
            if (handleAdded) _executionHandles.Remove(execution);
            if (executionIdAdded && execution.ExecutionId is { } addedId)
                _executionHandlesByExecutionId.Remove(addedId);
            throw;
        }
    }

    internal bool TryGetExecution(V3ExecutionHandle handle, [NotNullWhen(true)] out V3Solving.Execution? execution) =>
        _executions.TryGetValue(handle, out execution);

    internal V3ExecutionHandle GetExecutionHandle(V3Solving.Execution execution) => _executionHandles[execution];

    internal V3ExecutionHandle? FindExecutionHandle(int? executionId)
    {
        if (executionId is null) return null;
        return _executionHandlesByExecutionId.TryGetValue(executionId.Value, out var handle) ? handle : null;
    }

    internal void Clear()
    {
        _workbenches.Clear();
        _executions.Clear();
        _executionHandles.Clear();
        _executionHandlesByExecutionId.Clear();
    }

    internal static V3JarId GetJarId(V3Domain.Jar jar) => new(jar.Id.Value);
}
