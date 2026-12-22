using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// G1 / ADR-0028 D1 red tests: configuration is a separate capability fact from lifecycle freeze.
/// </summary>
public sealed class ConfigurationLockTests
{
    [Fact]
    public void Configuration_lock_rejects_every_configuration_write_but_not_world_tick_work()
    {
        var factory = new FakeBackendFactory();
        using var domain = CharacterDomain.Create(DomainFixtures.Setup(), factory);
        var producer = domain.CreateProducer(DomainFixtures.Producer(interval: 1, amount: 1, buffer: 1));
        var workbench = domain.CreateWorkbench(DomainFixtures.Workbench());
        var order = domain.CreateOrder(DomainFixtures.Order());
        Assert.True(domain.Install(producer.Id).Accepted);
        Assert.True(domain.Install(workbench.Id).Accepted);
        Assert.True(domain.Install(order.Id).Accepted);
        var spare = domain.CreateProducer(DomainFixtures.Producer(id: "spare-producer"));
        var before = (domain.AssemblyVersion, domain.Modules.Count, domain.AssemblyChanges.Count, domain.Events.Count);

        domain.LockConfiguration();
        domain.LockConfiguration();
        Assert.True(domain.IsConfigurationLocked);
        Assert.False(domain.IsFrozen);
        Assert.Equal(before, (domain.AssemblyVersion, domain.Modules.Count, domain.AssemblyChanges.Count, domain.Events.Count));

        Assert.Throws<InvalidOperationException>(() => domain.CreateProducer(DomainFixtures.Producer(id: "new-producer")));
        Assert.Throws<InvalidOperationException>(() => domain.CreateWorkbench(DomainFixtures.Workbench(id: "new-workbench")));
        Assert.Throws<InvalidOperationException>(() => domain.CreateOrder(DomainFixtures.Order(id: "new-order")));
        Assert.Equal(DomainRejectCode.ConfigurationLocked, domain.Disable(producer.Id).Reject);
        Assert.Equal(DomainRejectCode.ConfigurationLocked, domain.Uninstall(order.Id).Reject);
        Assert.Equal(DomainRejectCode.ConfigurationLocked, domain.Enable(producer.Id).Reject);
        Assert.Equal(DomainRejectCode.ConfigurationLocked, domain.Install(spare.Id).Reject);
        Assert.Equal(before, (domain.AssemblyVersion, domain.Modules.Count, domain.AssemblyChanges.Count, domain.Events.Count));

        // The lock must not stop the single world-tick pipeline or order readouts.
        var eventsAfterLock = domain.Events.Count;
        domain.OnWorldTickEnd(1);
        Assert.Equal(1, domain.LastWorldTick);
        Assert.False(domain.IsFrozen);
        Assert.True(domain.Events.Count > eventsAfterLock);
        Assert.NotEmpty(domain.Readouts);

        // Lifecycle freeze keeps its precedence and is a different state.
        Assert.True(domain.Freeze("unit-died"));
        Assert.Equal(DomainRejectCode.DomainFrozen, domain.Disable(producer.Id).Reject);
        Assert.Throws<InvalidOperationException>(() => domain.CreateOrder(DomainFixtures.Order(id: "frozen-order")));
        Assert.Equal(DomainRejectCode.DomainFrozen, domain.Install(spare.Id).Reject);
    }
}
