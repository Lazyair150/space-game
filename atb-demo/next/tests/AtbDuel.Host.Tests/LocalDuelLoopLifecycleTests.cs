using AtbDuel.Host;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class LocalDuelLoopLifecycleTests
{
    [Fact]
    public async Task Dispose_drains_queued_calls_and_rejects_new_calls()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        var loop = new LocalDuelLoop(content, fixtureMode: true, backendFactory: V3DomainBackendFactory.Default);
        using var start = new ManualResetEventSlim(false);

        var requests = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() =>
            {
                start.Wait(TestContext.Current.CancellationToken);
                try
                {
                    return loop.GetState();
                }
                catch (ObjectDisposedException)
                {
                    return null;
                }
            }, TestContext.Current.CancellationToken))
            .ToArray();

        start.Set();
        await Task.Run(() => loop.Dispose(), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        Assert.All(results, result => Assert.True(result is null || result.View is not null));
        Assert.Throws<ObjectDisposedException>(() => loop.GetState());

        // 重复释放必须安全且幂等。
        loop.Dispose();
    }
}
