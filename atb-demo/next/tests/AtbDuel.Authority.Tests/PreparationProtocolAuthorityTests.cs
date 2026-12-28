using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// PreparationSession asks the injected preparation protocol concept for its capabilities and
/// transitions instead of comparing lifecycle enum names.
/// </summary>
public sealed class PreparationProtocolAuthorityTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Injected_protocol_id_and_capabilities_drive_locks_and_compile()
    {
        var pack = Pack.Value;
        var protocol = new PreparationProtocolDefinition(
            "custom-hot-seat",
            PreparationProtocolDefinition.Standard.Initial,
            PreparationProtocolDefinition.Standard.Nodes,
            PreparationProtocolDefinition.Standard.Transitions);
        var session = AuthorityFixtures.CreatePreparation(pack, 901UL, protocol: protocol);
        Assert.Equal("custom-hot-seat", session.Protocol.Id);
        Assert.Equal("custom-hot-seat", session.GetCurrentView().ProtocolId);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(pack, pack.Roles[0], "char-p0", "w-p0")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 3).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        Assert.Equal(PreparationStage.PreparingPlayer1, session.Stage);

        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, Slot(pack, pack.Roles[1], "char-p1", "w-p1")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        Assert.Equal(PreparationStage.Revealed, session.Stage);

        Assert.Equal(PreparationRejectCode.RosterLocked, session.Lock(PlayerSide.Player1, session.Revision).Reject);
        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        Assert.Equal(PreparationStage.Consumed, session.Stage);
        using var compiled = compile.Session!;
        Assert.Equal(AuthoritySessionStatus.Setup, compiled.Status);
    }

    [Fact]
    public void Single_draft_protocol_reveals_immediately_after_player0_lock()
    {
        var pack = Pack.Value;
        var single = new PreparationProtocolDefinition(
            "single-draft",
            PreparationNode.PreparingPlayer0,
            [
                new PreparationNodeDefinition(PreparationNode.PreparingPlayer0, [PreparationCapability.DraftPlayer0]),
                new PreparationNodeDefinition(PreparationNode.Revealed, [PreparationCapability.Reveal]),
                new PreparationNodeDefinition(PreparationNode.Consumed, [PreparationCapability.Consumed]),
            ],
            [
                new PreparationTransitionDefinition(PreparationNode.PreparingPlayer0, PreparationTrigger.LockPlayer0, PreparationNode.Revealed),
                new PreparationTransitionDefinition(PreparationNode.Revealed, PreparationTrigger.Compile, PreparationNode.Consumed),
            ]);
        var session = AuthorityFixtures.CreatePreparation(pack, 902UL, protocol: single);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, Slot(pack, pack.Roles[0], "char-solo", "w-solo")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 3).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        Assert.Equal(PreparationStage.Revealed, session.Stage);
        Assert.Equal("single-draft", session.GetView(PlayerSide.Player1).ProtocolId);
        Assert.True(session.GetCurrentView().CanStartBattle);
        Assert.Equal(PreparationRejectCode.RosterLocked, session.Lock(PlayerSide.Player1, session.Revision).Reject);
    }

    private static PreparationSlotSelection Slot(ContentPackV2 pack, RoleCoreDefinition role, string characterId, string weaponInstanceId)
    {
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        return new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            CharacterInstanceId: characterId,
            CurrentWeaponInstanceId: weaponInstanceId,
            ArmorIds: []);
    }

    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + ": " + e.Message)));
                return Assert.IsType<ContentPackV2>(parsed.Document);
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate content/base.v2.json from " + AppContext.BaseDirectory);
    }
}
