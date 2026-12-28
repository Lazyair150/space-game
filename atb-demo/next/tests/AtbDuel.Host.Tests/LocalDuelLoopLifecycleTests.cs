using System.Text.Json;
using AtbDuel.Characters;
using AtbDuel.Host;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class LocalDuelLoopLifecycleTests
{
    [Fact]
    public void Reset_build_failure_preserves_the_live_fixture_session()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        using var service = new LocalDuelService(
            content,
            fixtureMode: true,
            backendFactory: new FailAfterInitialFixtureFactory());

        var before = JsonSerializer.Serialize(service.GetState());

        Assert.Throws<InvalidOperationException>(() => service.Reset(123456UL));

        var after = JsonSerializer.Serialize(service.GetState());
        Assert.Equal(before, after);
    }

    private sealed class FailAfterInitialFixtureFactory : ICharacterDomainBackendFactory
    {
        private int _created;

        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
        {
            if (Interlocked.Increment(ref _created) > 6)
                throw new InvalidOperationException("Injected candidate-session construction failure.");

            return V3DomainBackendFactory.Default.Create(spec);
        }
    }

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
