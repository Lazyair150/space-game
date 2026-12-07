using JarSystem.V3.Contracts;

/// <summary>
/// Maps host-owned entity keys to V3 handles. This registry belongs to the host,
/// so game object IDs never become Core domain dependencies.
/// </summary>
public sealed class HostIdentityRegistry
{
    private readonly Dictionary<string, V3WorkbenchId> _workbenches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, V3JarId> _jars = new(StringComparer.Ordinal);
    private readonly Dictionary<string, V3ExecutionHandle> _executions = new(StringComparer.Ordinal);

    public void RegisterWorkbench(string hostKey, V3WorkbenchId handle) =>
        Register(_workbenches, hostKey, handle);

    public V3WorkbenchId ResolveWorkbench(string hostKey) =>
        Resolve(_workbenches, hostKey);

    public void RegisterJar(string hostKey, V3JarId handle) =>
        Register(_jars, hostKey, handle);

    public V3JarId ResolveJar(string hostKey) =>
        Resolve(_jars, hostKey);

    public void ForgetJar(string hostKey) =>
        Forget(_jars, hostKey);

    public void RegisterExecution(string hostKey, V3ExecutionHandle handle) =>
        Register(_executions, hostKey, handle);

    public V3ExecutionHandle ResolveExecution(string hostKey) =>
        Resolve(_executions, hostKey);

    private static void Register<T>(Dictionary<string, T> map, string hostKey, T handle)
        where T : struct
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);
        if (!map.TryAdd(hostKey, handle))
            throw new InvalidOperationException($"Host identity key is already registered: {hostKey}");
    }

    private static T Resolve<T>(IReadOnlyDictionary<string, T> map, string hostKey)
        where T : struct
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);
        return map.TryGetValue(hostKey, out var handle)
            ? handle
            : throw new KeyNotFoundException($"Host identity key was not registered: {hostKey}");
    }

    private static void Forget<T>(Dictionary<string, T> map, string hostKey)
        where T : struct
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostKey);
        if (!map.Remove(hostKey))
            throw new KeyNotFoundException($"Host identity key was not registered: {hostKey}");
    }
}
