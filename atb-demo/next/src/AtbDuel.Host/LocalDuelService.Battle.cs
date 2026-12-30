using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;
public sealed partial class LocalDuelService
{
// 战斗意图、行动草稿与 AI 驱动。

    public HostIntentResponse Submit(HostIntentRequest request) => SubmitForSeat(_activeSeat, request);

    /// <summary>
    /// 将指定 Host 席位的意图统一提交到 Authority 意图处理路径。
    /// 普通浏览器请求始终使用 <see cref="_activeSeat"/>；转录回放与确定性 AI 驱动
    /// 则通过此重载传入记录席位或当前驱动席位。
    /// </summary>
    private HostIntentResponse SubmitForSeat(PlayerSide seat, HostIntentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelBattleUseCases.Submit(
                RequireBattleSession(),
                seat,
                _hotSeat,
                _activeSeat,
                request,
                _transcript,
                _intentReceipts,
                () => $"host-{SeatTag(seat)}-{++_intentCounter}",
                draftId => _draftId = draftId,
                DriveAi,
                Snapshot);
        }
    }

    /// <summary>
    /// 向本地页面开放 Authority 的拥有者私有行动草稿能力。根据 ADR-0006，
    /// Host 不依赖 Transport；此适配层自行绑定活动席位并映射 Authority 的结构化拒绝结果，
    /// 不负责评估行动，也不直接修改规则状态。
    /// </summary>
    public HostDraftResponse ApplyDraft(HostDraftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return LocalDuelBattleUseCases.ApplyDraft(
                request,
                RequireBattleSession(),
                _activeSeat,
                _draftId,
                draftId => _draftId = draftId,
                MapDraftResult,
                Reject,
                (operation, draftId) => ConfirmDraft(operation, draftId),
                Snapshot);
        }
    }

    private HostDraftResponse ConfirmDraft(HostDraftOperation operation, string draftId)
        => LocalDuelBattleUseCases.ConfirmDraft(
            operation,
            draftId,
            RequireBattleSession(),
            _activeSeat,
            _hotSeat,
            _transcript,
            () => $"host-{SeatTag(_activeSeat)}-{++_intentCounter}",
            value => _draftId = value,
            Reject,
            DriveAi,
            Snapshot);

    private HostDraftResponse MapDraftResult(HostDraftOperation operation, ActionDraftResult result)
    {
        if (result.Draft is not null)
        {
            _draftId = result.Draft.DraftId;
        }

        return new HostDraftResponse(
            operation,
            result.Accepted,
            MapReject(result.Reject),
            result.ActionReject,
            null,
            Snapshot());
    }

    private HostDraftResponse Reject(HostDraftOperation operation, HostDraftRejectCode reject)
        => new(operation, false, reject, null, null, Snapshot());

    private HostPreparationResponse PreparationReject(HostPreparationOperation operation, PreparationRejectCode reject)
        => new(operation, false, reject, null, Snapshot());

    private static HostDraftRejectCode? MapReject(ActionDraftRejectCode? reject)
        => reject switch
        {
            null => null,
            ActionDraftRejectCode.SessionNotActive => HostDraftRejectCode.SessionNotActive,
            ActionDraftRejectCode.NoPendingActor => HostDraftRejectCode.NoPendingActor,
            ActionDraftRejectCode.NotYourTurn => HostDraftRejectCode.NotYourTurn,
            ActionDraftRejectCode.DraftNotOpen => HostDraftRejectCode.DraftNotOpen,
            ActionDraftRejectCode.DraftNotOwned => HostDraftRejectCode.DraftNotOwned,
            ActionDraftRejectCode.InvalidDepth => HostDraftRejectCode.InvalidDepth,
            ActionDraftRejectCode.MalformedStep => HostDraftRejectCode.MalformedStep,
            ActionDraftRejectCode.SeatNotBound => HostDraftRejectCode.SeatNotBound,
            _ => throw new ArgumentOutOfRangeException(nameof(reject), reject, "Unmapped draft rejection."),
        };

    private static string SeatTag(PlayerSide seat)
        => seat == PlayerSide.Player0 ? "p0" : "p1";

    private string NextFixtureIntentId() => $"host-begin-{++_intentCounter}";

    /// <summary>
    /// 通过与其他控制器相同的 InvokeController → SubmitIntent 路径驱动 AI。
    /// 当 AI 进入等待状态（通常表示轮到人类单位）或会话不再处于 Active 状态时停止。
    /// </summary>
    private void DriveAi()
    {
        var session = RequireBattleSession();
        _aiNote = null;
        for (var i = 0; i < 2000; i++)
        {
            if (session.Status != AuthoritySessionStatus.Active)
            {
                return;
            }

            var invocation = session.InvokeController(PlayerSide.Player1);
            if (invocation.Intent is null)
            {
                return;
            }

            if (invocation.Ack is null || !invocation.Ack.Accepted)
            {
                _aiNote = $"AI intent rejected: {invocation.Ack?.Reject}/{invocation.Ack?.ActionReject?.Code}";
                return;
            }

            if (invocation.Intent is { } aiIntent)
            {
                _transcript.RecordIntent(PlayerSide.Player1, aiIntent.Kind, aiIntent.Plan, aiIntent.UnitId, aiIntent.NewTarget);
            }
        }

        _aiNote = "AI loop bound reached.";
    }
}
