using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Replay contract for draft branches: every rebuilt authority branch constructs its character
/// domains through the lifecycle factory, so an injected policy instance is never shared
/// between the confirmed authority and its draft branches.
/// </summary>
public sealed class LifecycleFactoryReplayTests
{
    [Fact]
    public void Draft_rebuild_requests_a_fresh_lifecycle_policy_per_character_domain()
    {
        var created = 0;
        IOrderLifecyclePolicy Factory()
        {
            created++;
            return StatelessOrderLifecyclePolicy.Instance;
        }

        var session = AuthorityFixtures.NewSession(
            7,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, cell: 3, baseTick: 2, maxHp: 10, lifecycleFactory: Factory),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 6, maxHp: 10, lifecycleFactory: Factory));
        using (session)
        {
            Assert.Equal(2, created);
            AuthorityFixtures.BindBoth(session);
            AuthorityFixtures.Begin(session, "lifecycle-begin");
            for (var i = 0; i < 10 && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId != 1; i++)
            {
                AuthorityFixtures.Advance(session);
            }

            Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
            var opened = session.OpenActionDraft(PlayerSide.Player0);
            Assert.True(opened.Accepted, opened.Reject?.ToString());
            Assert.Equal(4, created);
            Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        }
    }
}
