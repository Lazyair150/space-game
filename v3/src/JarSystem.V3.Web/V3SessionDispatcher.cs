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
    private readonly Func<V3WorldOptions, V3WorldSession> _sessionFactory;
    private V3WorldSession? _session;
    private ResourceSupplyEngine? _supply;
    private V3WorldOptions _currentOptions;
    private bool _disposed;

    /// <summary>
    /// 启动 Web 演示宿主的默认组合：演示世界配置 + 会话串行化 + 演示供给引擎。
    /// 这是 Web 宿主的组合入口，不是通用 SDK。外部程序集需要自己的世界配置时
    /// 可走 <see cref="V3SessionDispatcher(V3WorldOptions, Func{V3WorldOptions, V3WorldSession})"/>；
    /// 只需要会话串行化、不需要演示供给的宿主应直接用 <see cref="V3WorldSession"/>
    /// 在创建线程上实现单队列封装，避免引入 Web 宿主依赖。
    /// </summary>
    public V3SessionDispatcher()
        : this(CreateDemoOptions(), V3WorldSession.Create)
    {
    }

    /// <summary>
    /// 宿主组合接缝：按给定的启动配置与会话工厂创建宿主。
    /// 公开可见，外部程序集由此注入自己的世界配置，而不是被迫使用演示配置。
    /// </summary>
    public V3SessionDispatcher(
        V3WorldOptions initialOptions,
        Func<V3WorldOptions, V3WorldSession> sessionFactory)
    {
        var options = initialOptions ?? throw new ArgumentNullException(nameof(initialOptions));
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _currentOptions = NormalizeOptions(options);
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

    /// <summary>在同一 owner-thread 调用内读取世界、供给与当前生效的启动配置。</summary>
    internal T InvokeState<T>(Func<V3WorldSession, ResourceSupplyEngine, V3WorldOptions, T> action) =>
        Enqueue(() => action(_session!, _supply!, _currentOptions));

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
            _session = _sessionFactory(_currentOptions);
            var initialSnapshot = _session.CaptureSnapshot();
            _supply = new ResourceSupplyEngine(
                initialSnapshot.ShapeCatalog,
                _currentOptions.InitialResourceLiquidType,
                _currentOptions.InitialResourceLiquidCount);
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

    /// <summary>
    /// 暴露当前生效的启动配置：ResourceAcceptedLiquids 为空时解析为 Core 的默认液性集合，
    /// 使宿主侧导出的配置文件与真实世界约束一致。
    /// </summary>
    private static V3WorldOptions NormalizeOptions(V3WorldOptions options) =>
        options.ResourceAcceptedLiquids is null
            ? options with { ResourceAcceptedLiquids = new[] { V3Liquid.Yin, V3Liquid.Yang } }
            : options;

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
            InitialResourceLiquidCount: 6,
            // 资源区容量必须有界：容量上界是 V3 的正常物理响应，也是供给背压的来源。
            // 留成 int.MaxValue 会让无人消费的资源无限堆积——世界规模、每次提交的快照成本
            // 与提交观察的内存占用都随库存线性增长，控制台会逐渐失去响应。
            // 这两个值与控制台「世界启动配置」表单的默认值一致。
            ResourceJarCapacity: 64,
            ResourceLiquidCapacity: 64,
            ResourceAcceptedLiquids: new[] { V3Liquid.Yin, V3Liquid.Yang });
    }

    /// <summary>在 Session owner thread 上销毁当前世界并按新启动配置创建世界。</summary>
    public object RecreateWorld(V3WorldOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var normalized = NormalizeOptions(options);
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
                replacement = _sessionFactory(normalized);
                var replacementSnapshot = replacement.CaptureSnapshot();
                var replacementSupply = new ResourceSupplyEngine(
                    replacementSnapshot.ShapeCatalog,
                    normalized.InitialResourceLiquidType,
                    normalized.InitialResourceLiquidCount);
                replacementSupply.RecordInitialResourceJars(replacementSnapshot);

                _session = replacement;
                _supply = replacementSupply;
                _currentOptions = normalized;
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
