using System.Reflection;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Host;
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

    private sealed class StubReplayTarget : IHostReplayTarget
    {
        public HostConceptSelection Concepts { get; set; } = HostConceptCatalog.Default;
        public HostContentRuntime Content => null!;
        public PlayerCharacterCollectionStore Collection { get; set; } = null!;
        public PreparationSession? Preparation { get; set; }
        public AuthoritySession? Session { get; set; }
        public bool HotSeat { get; set; }
        public PlayerSide ActiveSeat => PlayerSide.Player0;
        public long PreparationRevision => 1;
        public PlayerSide ActivePreparationSeat() => PlayerSide.Player0;
        public PreparationSession CreatePreparation() => null!;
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
