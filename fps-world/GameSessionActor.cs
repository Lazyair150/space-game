using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace FpsWorld;

/// <summary>
/// Serializes FPS host work onto one owner thread. It owns no game or V3 state.
/// </summary>
internal sealed class GameSessionActor : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private int _disposed;

    public GameSessionActor(string name)
    {
        _thread = new Thread(() =>
        {
            foreach (var work in _work.GetConsumingEnumerable())
                work();
        })
        {
            IsBackground = true,
            Name = name
        };
        _thread.Start();
    }

    public void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Invoke(() =>
        {
            action();
            return true;
        });
    }

    public T Invoke<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(GameSessionActor));
        if (Thread.CurrentThread == _thread)
            return action();

        T result = default!;
        Exception? error = null;
        using var completed = new ManualResetEventSlim();
        _work.Add(() =>
        {
            try { result = action(); }
            catch (Exception exception) { error = exception; }
            finally { completed.Set(); }
        });
        completed.Wait();
        if (error is not null)
            ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _work.CompleteAdding();
        if (Thread.CurrentThread != _thread)
            _thread.Join();
        _work.Dispose();
    }
}
