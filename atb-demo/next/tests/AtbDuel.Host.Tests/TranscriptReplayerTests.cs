using System.Reflection;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Host;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// 转录重放器经窄接口访问会话协调器；畸形转录必须在触碰实时状态前带操作序号拒绝。
/// </summary>
public sealed class TranscriptReplayerTests
{
    [Fact]
    public void Local_service_keeps_replay_port_behind_private_adapter()
    {
        Assert.DoesNotContain(typeof(IHostReplayTarget), typeof(LocalDuelService).GetInterfaces());
        Assert.True(typeof(IHostReplayTarget).IsNotPublic);

        var adapter = typeof(LocalDuelService).GetNestedType("ReplayTarget", BindingFlags.NonPublic);
        Assert.NotNull(adapter);
        Assert.True(adapter!.IsNestedPrivate);
        Assert.Contains(typeof(IHostReplayTarget), adapter.GetInterfaces());
    }

    [Fact]
    public void Character_creation_is_recorded_rewound_and_replayed_with_stable_identity()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        using var liveCollection = new PlayerCharacterCollectionStore(
            content.Document, persistent: false, suppressWrites: true);
        var preparation = PreparationSession.Create(content.Document, seed: 9917);
        var transcript = new HostTranscript();

        var created = LocalDuelCharacterUseCases.CreateCharacter(
            new HostCharacterCreateRequest
            {
                Revision = preparation.Revision,
                RoleId = content.Document.Roles[0].Id,
                Name = "Transcript-created character",
            },
            preparation,
            liveCollection,
            transcript,
            () => PlayerSide.Player0,
            () => null!);

        Assert.True(created.Accepted);
        var operation = Assert.Single(transcript.Operations);
        Assert.Equal("collection.character.create", operation.Op);
        Assert.Equal(PlayerSide.Player0, operation.Seat);
        Assert.Equal(content.Document.Roles[0].Id, operation.CharacterRoleId);
        Assert.Equal("Transcript-created character", operation.CharacterName);
        Assert.False(string.IsNullOrWhiteSpace(operation.CharacterInstanceId));

        using var candidateCollection = liveCollection.CreateIsolatedCopy(content.Document);
        HostCollectionTranscriptRewinder.RewindToTranscriptStart(candidateCollection, transcript.Operations);
        Assert.False(candidateCollection.TryGet(PlayerSide.Player0, operation.CharacterInstanceId!, out _));

        var replayPreparation = PreparationSession.Create(content.Document, seed: 9917);
        var target = new StubReplayTarget
        {
            ContentRuntime = content,
            Collection = candidateCollection,
            Preparation = replayPreparation,
        };
        LocalDuelTranscriptReplayer.ReplayTranscriptOperation(target, operation, 0);

        Assert.True(candidateCollection.TryGet(PlayerSide.Player0, operation.CharacterInstanceId!, out var replayed));
        Assert.Equal(operation.CharacterRoleId, replayed.RoleId);
        Assert.Equal(operation.CharacterName, replayed.Name);
        Assert.Equal(operation.CharacterProfile, replayed.Profile);

        // Concept replacement uses the separate preparation-rebuild path, not the battle
        // transcript dispatcher above. It must replay the creation before any later SetSlot.
        var rebuildTarget = new StubReplayTarget
        {
            ContentRuntime = content,
            Collection = liveCollection,
            Preparation = preparation,
        };
        var rebuilt = LocalDuelTranscriptReplayer.RebuildPreparation(
            rebuildTarget,
            HostConceptCatalog.Default,
            transcript.Operations);
        Assert.True(rebuilt.Revision > 1);
    }

    [Fact]
    public void Concept_rebuild_replays_character_creation_before_later_profile_updates()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        using var liveCollection = new PlayerCharacterCollectionStore(
            content.Document, persistent: false, suppressWrites: true);
        var preparation = PreparationSession.Create(content.Document, seed: 9917);
        var transcript = new HostTranscript();
        var roleId = content.Document.Roles[0].Id;

        var created = LocalDuelCharacterUseCases.CreateCharacter(
            new HostCharacterCreateRequest
            {
                Revision = preparation.Revision,
                RoleId = roleId,
                Name = "Concept-rebuild character",
            },
            preparation,
            liveCollection,
            transcript,
            () => PlayerSide.Player0,
            () => null!);
        Assert.True(created.Accepted);
        var characterId = Assert.Single(transcript.Operations).CharacterInstanceId!;

        Assert.True(liveCollection.TryGet(PlayerSide.Player0, characterId, out var owned));
        var editedProfile = owned.Profile! with { BaseTick = owned.Profile.BaseTick + 1 };
        var updated = LocalDuelCharacterUseCases.UpdateCharacterProfile(
            new HostCharacterProfileUpdateRequest
            {
                Revision = preparation.Revision,
                CharacterInstanceId = characterId,
                Profile = editedProfile,
            },
            preparation,
            liveCollection,
            transcript,
            () => PlayerSide.Player0,
            () => null!);
        Assert.True(updated.Accepted);

        var selection = new PreparationSlotSelection(roleId, 0, null, null, CharacterInstanceId: characterId);
        var setSlot = preparation.SetSlot(PlayerSide.Player0, preparation.Revision, 0, selection);
        Assert.True(setSlot.Accepted, setSlot.Reject.ToString());
        var normalizedSelection = preparation.GetSelection(PlayerSide.Player0, 0);
        liveCollection.SaveLoadout(PlayerSide.Player0, normalizedSelection);
        transcript.RecordPrep(
            HostPreparationOperation.SetSlot,
            new HostPreparationRequest
            {
                Operation = HostPreparationOperation.SetSlot,
                Revision = preparation.Revision,
                SlotIndex = 0,
                Selection = selection,
            },
            normalizedSelection);

        var target = new StubReplayTarget
        {
            ContentRuntime = content,
            Collection = liveCollection,
            Preparation = preparation,
        };
        var rebuilt = LocalDuelTranscriptReplayer.RebuildPreparation(
            target,
            HostConceptCatalog.Default,
            transcript.Operations);

        var slot = rebuilt.SetSlot(
            PlayerSide.Player0,
            rebuilt.Revision,
            0,
            new PreparationSlotSelection(roleId, 0, null, null, CharacterInstanceId: characterId));
        Assert.True(slot.Accepted, slot.Reject.ToString());
        var rebuiltCharacter = rebuilt.GetCurrentView().DraftSlots.Single(item =>
            item.CharacterInstanceId == characterId);
        Assert.Equal(editedProfile.BaseTick, rebuiltCharacter.EffectiveAttributes!.BaseTick);
    }

    [Fact]
    public void Unknown_operation_reports_its_transcript_index()
    {
        var target = new StubReplayTarget();
        var exception = Assert.Throws<ArgumentException>(() => LocalDuelTranscriptReplayer.ReplayTranscriptOperation(
            target,
            new HostTranscriptOperation("collection.unknown"),
            3));

        Assert.Contains("at 3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Intent_operation_without_kind_reports_its_transcript_index()
    {
        var target = new StubReplayTarget();
        var exception = Assert.Throws<InvalidOperationException>(() => LocalDuelTranscriptReplayer.ReplayTranscriptOperation(
            target,
            new HostTranscriptOperation("intent") { Seat = PlayerSide.Player0 },
            2));

        Assert.Contains("operation 2 is missing kind", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Handoff_outside_hot_seat_battle_is_rejected_with_index()
    {
        var target = new StubReplayTarget { HotSeat = false, Session = null };
        var exception = Assert.Throws<InvalidOperationException>(() => LocalDuelTranscriptReplayer.ReplayTranscriptOperation(
            target,
            new HostTranscriptOperation("handoff"),
            5));

        Assert.Contains("operation 5 (handoff)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Candidate_snapshot_failure_does_not_adopt_replayed_session()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        var meta = content.ToMeta();
        var transcript = new HostTranscriptDto(
            LocalDuelService.TranscriptFormat,
            AtbDuelApi.Version,
            meta.ContentVersion,
            content.ContentHash,
            Seed: 412,
            HotSeat: false,
            Operations: [],
            Digest: "verified-digest");
        var adopted = false;

        Assert.Throws<InvalidOperationException>(() => LocalDuelReplayUseCases.ImportTranscript(
            transcript,
            fixtureMode: false,
            hotSeat: false,
            content,
            LocalDuelService.TranscriptFormat,
            replay => new LocalDuelService(
                content,
                fixtureMode: false,
                hotSeat: false,
                initialSeed: transcript.Seed,
                suppressCollectionWrites: true,
                backendFactory: V3DomainBackendFactory.Default),
            beginReplay: _ => { },
            restoreStartingCollection: (_, _) => { },
            replayOperation: (_, _, _) => { },
            getReplayDigest: _ => "verified-digest",
            adoptSession: _ => adopted = true,
            replaceTranscript: _ => { },
            endReplay: _ => { },
            snapshotCandidate: _ => throw new InvalidOperationException("Injected candidate projection failure.")));

        Assert.False(adopted);
    }

    private sealed class StubReplayTarget : IHostReplayTarget
    {
        public HostConceptSelection Concepts { get; set; } = HostConceptCatalog.Default;
        public HostContentRuntime Content => ContentRuntime!;
        public HostContentRuntime? ContentRuntime { get; set; }
        public PlayerCharacterCollectionStore Collection { get; set; } = null!;
        public PreparationSession? Preparation { get; set; }
        public AuthoritySession? Session { get; set; }
        public bool HotSeat { get; set; }
        public PlayerSide ActiveSeat => PlayerSide.Player0;
        public long PreparationRevision => 1;
        public PlayerSide ActivePreparationSeat() => PlayerSide.Player0;
        public PreparationSession CreatePreparation() => PreparationSession.Create(Content.Document, seed: 9917);
        public void RestoreSkillInventories(PreparationSession? preparation, PlayerCharacterCollectionStore collection) { }
        public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request) => throw new InvalidOperationException("Not expected.");
        public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request) => throw new InvalidOperationException("Not expected.");
        public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request) => throw new InvalidOperationException("Not expected.");
        public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request) => throw new InvalidOperationException("Not expected.");
        public HostPreparationResponse ApplyPreparation(HostPreparationRequest request) => throw new InvalidOperationException("Not expected.");
        public HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request) => throw new InvalidOperationException("Not expected.");
        public HostStateDto Handoff() => throw new InvalidOperationException("Not expected.");
    }
}
