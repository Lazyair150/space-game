using System.Collections.Concurrent;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

/// <summary>
/// Owns one V3WorldSession and serializes every Runtime call onto the thread
/// that created the session. ASP.NET request threads never touch Runtime directly.
/// </summary>
public sealed class V3SessionDispatcher : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _ownerThread;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _lifecycleGate = new();
    private readonly TaskCompletionSource _disposeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _shutdownCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly V3WorldOptions _initialOptions;
    private readonly Func<V3WorldOptions, V3WorldSession> _sessionFactory;
    private V3WorldSession? _session;
    private ResourceSupplyEngine? _supply;
    private bool _disposed;

    public V3SessionDispatcher()
        : this(CreateDemoOptions(), V3WorldSession.Create)
    {
    }

    /// <summary>
    /// Internal host composition seam. The public host continues to use the default
    /// demo Session factory; tests can inject Core participants without exposing
    /// Core wiring through the public Web API.
    /// </summary>
    internal V3SessionDispatcher(
        V3WorldOptions initialOptions,
        Func<V3WorldOptions, V3WorldSession> sessionFactory)
    {
        _initialOptions = initialOptions ?? throw new ArgumentNullException(nameof(initialOptions));
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _ownerThread = new Thread(Run)
        {
            IsBackground = true,
            Name = "V3WorldSession.Owner"
        };
        _ownerThread.Start();
        _ready.Task.GetAwaiter().GetResult();
    }

    public T Invoke<T>(Func<V3WorldSession, T> action) =>
        Enqueue(() => action(_session!));

    public T InvokeSupply<T>(Func<V3WorldSession, ResourceSupplyEngine, T> action) =>
        Enqueue(() => action(_session!, _supply!));

    private T Enqueue<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Environment.CurrentManagedThreadId == _ownerThread.ManagedThreadId)
        {
            lock (_lifecycleGate)
                ObjectDisposedException.ThrowIf(_disposed, this);
            return action();
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _queue.Add(() =>
            {
                try { completion.SetResult(action()); }
                catch (Exception exception) { completion.SetException(exception); }
            });
        }
        return completion.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        try
        {
            _session = _sessionFactory(_initialOptions);
            var initialSnapshot = _session.CaptureSnapshot();
            _supply = new ResourceSupplyEngine(
                initialSnapshot.ShapeCatalog,
                _initialOptions.InitialResourceLiquidType,
                _initialOptions.InitialResourceLiquidCount);
            _supply.RecordInitialResourceJars(initialSnapshot);
            _ready.TrySetResult();
        }
        catch (Exception exception)
        {
            _ready.TrySetException(exception);
            return;
        }

        foreach (var work in _queue.GetConsumingEnumerable())
            work();
    }

    private static V3WorldOptions CreateDemoOptions()
    {
        var main = new V3WorkbenchDefinition(
            JarCapacity: 8, LiquidCapacity: 12,
            MainShapes: new[] { "圆", "方" }, ExtraShapes: new[] { "三角" },
            AcceptedLiquids: new[] { V3Liquid.Yin, V3Liquid.Yang },
            StoredLiquidType: V3Liquid.Yin, StoredLiquidCount: 4);

        var secondary = new V3WorkbenchDefinition(
            JarCapacity: 8, LiquidCapacity: 12,
            MainShapes: new[] { "长" }, ExtraShapes: new[] { "圆", "方" },
            AcceptedLiquids: new[] { V3Liquid.Yin, V3Liquid.Yang },
            StoredLiquidType: V3Liquid.Yang, StoredLiquidCount: 4);

        return new V3WorldOptions(
            MainWorkbench: main,
            SecondaryWorkbench: secondary,
            InitialResourceLiquidType: V3Liquid.Yin,
            InitialResourceLiquidCount: 6);
    }

    /// <summary>在 Session owner thread 上销毁当前世界并按新启动配置创建世界。</summary>
    public object RecreateWorld(V3WorldOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Enqueue<object>(() =>
        {
            // Disposal is the only operation after publication that can reject due to
            // Session lifecycle state. Preflight it before constructing/publishing the
            // replacement so a reentrant StateChanged callback cannot observe a
            // failed call that has nevertheless swapped the active Session/Supply pair.
            var previous = _session;
            previous?.EnsureCanDispose();

            // Prepare the complete replacement off to the side. Until both Runtime
            // and supply state are ready, the currently published pair remains usable.
            V3WorldSession? replacement = null;
            try
            {
                replacement = _sessionFactory(options);
                var replacementSnapshot = replacement.CaptureSnapshot();
                var replacementSupply = new ResourceSupplyEngine(
                    replacementSnapshot.ShapeCatalog,
                    options.InitialResourceLiquidType,
                    options.InitialResourceLiquidCount);
                replacementSupply.RecordInitialResourceJars(replacementSnapshot);

                _session = replacement;
                _supply = replacementSupply;
                replacement = null; // Ownership transferred to the dispatcher.
                previous?.Dispose();

                return _session.CaptureSnapshot();
            }
            finally
            {
                // If preparation fails, dispose only the unpublished candidate.
                replacement?.Dispose();
            }
        });
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId == _ownerThread.ManagedThreadId)
            throw new InvalidOperationException("不能从 Session owner thread 内关闭 Dispatcher。");

        var ownsDisposal = false;
        var shouldJoinOwner = false;
        lock (_lifecycleGate)
        {
            if (!_disposed)
            {
                ownsDisposal = true;
                _disposed = true;
                if (_ownerThread.IsAlive)
                {
                    _queue.Add(() =>
                    {
                        try
                        {
                            _session?.Dispose();
                            _disposeCompletion.TrySetResult();
                        }
                        catch (Exception exception)
                        {
                            _disposeCompletion.TrySetException(exception);
                        }
                    });
                    _queue.CompleteAdding();
                    shouldJoinOwner = true;
                }
                else
                {
                    _disposeCompletion.TrySetResult();
                }
            }
        }

        if (!ownsDisposal)
        {
            _shutdownCompletion.Task.GetAwaiter().GetResult();
            return;
        }

        Exception? disposalFailure = null;
        try
        {
            _disposeCompletion.Task.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            disposalFailure = exception;
        }

        try
        {
            if (shouldJoinOwner)
                _ownerThread.Join();
            _queue.Dispose();

            if (disposalFailure is null)
                _shutdownCompletion.TrySetResult();
            else
                _shutdownCompletion.TrySetException(disposalFailure);
        }
        catch (Exception exception)
        {
            _shutdownCompletion.TrySetException(exception);
        }

        _shutdownCompletion.Task.GetAwaiter().GetResult();
    }
}
