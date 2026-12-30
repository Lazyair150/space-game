using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;
public sealed partial class LocalDuelService
{
// 只读回放导出、转录导入与回放适配端口。

    /// 导出拥有者可见的完整只读回放，包含初始视图、投影事件和当前视图。
    /// 使用与实时状态相同的 Authority 投影器，确保对手私有资源域不会进入导出内容。
    /// 返回值仅包含回放数据；Host 不通过此接口导入或恢复会话。
    /// </summary>
    public HostReplayExportDto ExportReadOnlyReplay()
    {
        lock (_gate)
        {
            return HostReadOnlyReplayExporter.Export(
                RequireBattleSession(),
                _concepts,
                _transcript,
                _content,
                CurrentState());
        }
    }

    /// <summary>
    /// <summary>导出当前已开始战斗的已接受命令转录。</summary>
    public HostTranscriptDto ExportTranscript()
    {
        lock (_gate)
        {
            if (_fixtureMode)
            {
                throw new InvalidOperationException("Transcript export is not available in fixture mode.");
            }

            var session = RequireBattleSession();
            var meta = _content.ToMeta();
            return _transcript.Export(
                TranscriptFormat,
                AtbDuelApi.Version,
                meta.ContentVersion,
                _content.ContentHash,
                _seed,
                _hotSeat,
                session.ExportReplayDigest());
        }
    }

    /// <summary>
    /// 根据已接受命令转录重建战斗。格式、API、内容和运行模式校验均在触碰实时状态前完成；
    /// 随后通过公开 Host 命令入口执行回放，
    /// 并要求最终内核摘要与原记录一致。
    /// </summary>
    public HostStateDto ImportTranscript(HostTranscriptDto transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        lock (_gate)
        {
            return LocalDuelReplayUseCases.ImportTranscript(
                transcript,
                _fixtureMode,
                _hotSeat,
                _content,
                TranscriptFormat,
                replay => new LocalDuelService(
                    _content,
                    fixtureMode: false,
                    hotSeat: replay.HotSeat,
                    initialSeed: replay.Seed,
                    suppressCollectionWrites: true,
                    backendFactory: _backendFactory),
                replay => replay._transcript.BeginReplay(),
                (replay, operations) => replay.RestoreStartingCollectionState(operations),
                ReplayTranscriptOperation,
                replay => replay._session?.ExportReplayDigest(),
                AdoptSessionFrom,
                operations => _transcript.ReplaceOperations(operations),
                replay => replay._transcript.EndReplay(),
                Snapshot);
        }
    }

    /// <summary>
    /// 将隔离的回放库存回退到转录中角色与技能库存变更发生之前的状态。
    /// 预检期间绝不修改实时库存。
    /// </summary>
    private void RestoreStartingCollectionState(IReadOnlyList<HostTranscriptOperation> operations)
        => LocalDuelTranscriptReplayer.RestoreStartingCollectionState(new ReplayTarget(this), operations);

    private static void ReplayTranscriptOperation(
        LocalDuelService replay,
        HostTranscriptOperation operation,
        int index)
        => LocalDuelTranscriptReplayer.ReplayTranscriptOperation(new ReplayTarget(replay), operation, index);

    /// <summary>
    /// Narrow adapter lets the single transcript replayer operate on a candidate service
    /// without making the public LocalDuelService expose its internal replay port.
    /// </summary>
    private sealed class ReplayTarget(LocalDuelService service) : IHostReplayTarget
    {
        public HostConceptSelection Concepts
        {
            get => service._concepts;
            set => service._concepts = value;
        }

        public HostContentRuntime Content => service._content;

        public PlayerCharacterCollectionStore Collection
        {
            get => service._characterCollection;
            set => service._characterCollection = value;
        }

        public PreparationSession? Preparation
        {
            get => service._preparation;
            set => service._preparation = value;
        }

        public AuthoritySession? Session => service._session;
        public bool HotSeat => service._hotSeat;
        public PlayerSide ActiveSeat => service._activeSeat;
        public long PreparationRevision => service.PreparationRevision;
        public PlayerSide ActivePreparationSeat() => service.ActivePreparationSeat();
        public PreparationSession CreatePreparation() => service.CreatePreparation();

        public void RestoreSkillInventories(
            PreparationSession? preparation,
            PlayerCharacterCollectionStore collection)
            => LocalDuelService.RestoreSkillInventories(preparation, collection);

        public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
            => service.ApplyConcepts(request);

        public HostWriteResponse UpdateCharacterProfile(HostCharacterProfileUpdateRequest request)
            => service.UpdateCharacterProfile(request);

        public HostWriteResponse UpdateWeaponProfile(HostWeaponProfileUpdateRequest request)
            => service.UpdateWeaponProfile(request);

        public HostCharacterTransferResponse TransferCharacter(HostCharacterTransferRequest request)
            => service.TransferCharacter(request);

        public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
            => service.ApplyPreparation(request);

        public HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request)
            => service.SubmitForSeat(seat, request);

        public HostStateDto Handoff() => service.Handoff();
    }
}
