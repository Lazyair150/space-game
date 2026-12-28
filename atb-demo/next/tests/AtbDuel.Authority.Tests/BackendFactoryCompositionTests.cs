using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class BackendFactoryCompositionTests
{
    [Fact]
    public void Authority_uses_the_backend_factory_supplied_by_the_composition_root()
    {
        var factory = new ObservedBackendFactory();
        var setup = new AuthoritySetup
        {
            Seed = 17,
            BackendFactory = factory,
            Units =
            [
                new AuthorityUnitSetup
                {
                    UnitId = 1,
                    Side = PlayerSide.Player0,
                    Cell = 1,
                    Domain = AuthorityFixtures.Domain(1),
                },
            ],
        };

        Assert.Throws<FactoryInvocationObservedException>(() => AuthoritySession.Create(setup));
        Assert.True(factory.WasCalled);
    }

    private sealed class ObservedBackendFactory : ICharacterDomainBackendFactory
    {
        public bool WasCalled { get; private set; }

        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
        {
            WasCalled = true;
            throw new FactoryInvocationObservedException();
        }
    }

    private sealed class FactoryInvocationObservedException : Exception { }
}
