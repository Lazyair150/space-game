using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;
public sealed partial class LocalDuelService
{
// 准备会话创建、概念选择与重建。

    private PreparationSession CreatePreparation()
        => PreparationSession.Create(
            _content.Document,
            _seed,
            _concepts.Battlefield,
            _concepts.Protocol,
            _concepts.PhaseGraph,
            _concepts.Tempo,
            _concepts.Visibility,
            _concepts.RuleSet,
            _backendFactory);

    /// <summary>
    /// 在战斗开始前替换一个或多个环境/规则概念；未提供的槽位保持当前概念不变。
    /// 系统会基于新概念重建准备会话，并重放此前已接受的准备命令。
    /// 若原准备内容不再兼容（例如将三人阵容放入 1v1 场地），
    /// 则拒绝请求且不触碰实时会话。
    /// </summary>
    public HostConceptResponse ApplyConcepts(HostConceptSelectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelPreparationUseCases.ApplyConcepts(
                request,
                _preparation,
                _concepts,
                _transcript,
                RebuildPreparation,
                preparation => _preparation = preparation,
                concepts => _concepts = concepts,
                Snapshot);
        }
    }

    private PreparationSession RebuildPreparation(
        HostConceptSelection selection,
        IReadOnlyList<HostTranscriptOperation> operations)
        => LocalDuelTranscriptReplayer.RebuildPreparation(new ReplayTarget(this), selection, operations);

    /// <summary>
    /// 将 Host 准备命令应用到 Authority 准备会话。
    /// 操作席位始终由 Authority 当前阶段推导，不接受浏览器提交的身份信息。
    /// </summary>
    public HostPreparationResponse ApplyPreparation(HostPreparationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelPreparationUseCases.ApplyPreparation(
                request,
                _preparation,
                _hotSeat,
                _characterCollection,
                _transcript,
                Snapshot,
                PreparationReject,
                session => _session = session,
                seat => _activeSeat = seat,
                preparation => _preparation = preparation,
                draftId => _draftId = draftId,
                note => _aiNote = note,
                Submit);
        }
    }
}
