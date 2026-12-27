using AtbDuel.Contracts;
using AtbDuel.Kernel;
using System.Text.Json;
using ActionReject = AtbDuel.Contracts.ActionReject;

namespace AtbDuel.Authority;

public sealed partial class AuthoritySession
{
    private ActionDraftState? _draft;

    /// <summary>
    /// 打开（或返回）待操作单位的私有草稿。草稿会从最近一次已确认状态
    /// 分叉整个 Authority，包括 ATB 内核、角色资源域和内嵌资源域后端。
    /// 此操作不会改变任何公开状态。
    /// </summary>
    public ActionDraftResult OpenActionDraft(PlayerSide seat)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(seat))
        {
            throw new ArgumentOutOfRangeException(nameof(seat));
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectDraft(ActionDraftRejectCode.SessionNotActive);
        }

        if (!_controllers.IsBound(seat))
        {
            return RejectDraft(ActionDraftRejectCode.SeatNotBound);
        }

        if (_match.State.Battle.PendingUnitId is not UnitId pending)
        {
            return RejectDraft(ActionDraftRejectCode.NoPendingActor);
        }

        if (_sides[pending] != (KernelSide)(int)seat)
        {
            return RejectDraft(ActionDraftRejectCode.NotYourTurn);
        }

        if (_draft is not null)
        {
            return _draft.Owner == seat
                ? AcceptedDraft(_draft)
                : RejectDraft(ActionDraftRejectCode.DraftNotOwned);
        }

        var working = RebuildConfirmedState();
        try
        {
            var draft = new ActionDraftState
            {
                DraftId = Guid.NewGuid().ToString("N"),
                Owner = seat,
                ActorUnitId = pending.Value,
                BaseRevision = _publicRevision,
                Steps = [],
                Working = working,
            };
            _draft = draft;
            return AcceptedDraft(draft);
        }
        catch
        {
            working.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 在拥有者私有分支上执行一个额外的真实步骤。系统会根据 Authority 已接受的
    /// 操作日志重建完整已确认前缀，再将扩展后的计划
    /// 作为真实 SubmitPlan 在新分支上执行（包括资源域订单执行）。
    /// 被拒绝的步骤不会改变上一份草稿帧或公开 Authority 状态。
    /// </summary>
    public ActionDraftResult TryAppendActionDraftStep(PlayerSide seat, string draftId, ActionPlanStep step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        var draft = found!;
        if (step is null || string.IsNullOrWhiteSpace(step.ActionId))
        {
            return RejectDraft(ActionDraftRejectCode.MalformedStep, draft);
        }

        var nextSteps = new List<ActionPlanStep>(draft.Steps.Count + 1);
        nextSteps.AddRange(draft.Steps);
        nextSteps.Add(AuthorityIntentLedger.CloneStep(step));
        var outcome = ExecuteDraftSteps(seat, nextSteps);
        if (outcome.Session is null)
        {
            if (outcome.ActionReject is null)
            {
                throw new InvalidOperationException("A draft step was rejected without an action rejection.");
            }

            return new ActionDraftResult(false, null, outcome.ActionReject, BuildDraftProjection(draft));
        }

        var previous = draft.Working;
        draft.Working = outcome.Session;
        draft.Steps = nextSteps;
        previous.Dispose();
        return AcceptedDraft(draft);
    }

    /// <summary>
    /// 重建一条只包含前 <paramref name="depth"/> 个草稿步骤的新分支。
    /// 深度为零表示已确认根状态。被丢弃的草稿效果不会在原分支中撤销；
    /// 保留分支会从已确认历史重新执行，因此这些效果自然不再存在。
    /// </summary>
    public ActionDraftResult RollbackActionDraft(PlayerSide seat, string draftId, int depth)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        var draft = found!;
        if (depth < 0 || depth > draft.Steps.Count)
        {
            return RejectDraft(ActionDraftRejectCode.InvalidDepth, draft);
        }

        if (depth == draft.Steps.Count)
        {
            return AcceptedDraft(draft);
        }

        var prefix = draft.Steps.Take(depth).Select(AuthorityIntentLedger.CloneStep).ToList();
        var outcome = ExecuteDraftSteps(seat, prefix);
        if (outcome.Session is null)
        {
            throw new InvalidOperationException(
                $"An accepted draft prefix could not be replayed ({outcome.ActionReject?.Code.ToString() ?? "unknown"}).");
        }

        var previous = draft.Working;
        draft.Working = outcome.Session;
        draft.Steps = prefix;
        previous.Dispose();
        return AcceptedDraft(draft);
    }

    /// <summary>仅供拥有者查询私有草稿投影；其他席位返回 null。</summary>
    public ActionDraftProjection? GetActionDraftView(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_draft is null
            || _draft.Owner != seat
            || !string.Equals(_draft.DraftId, draftId, StringComparison.Ordinal))
        {
            return null;
        }

        return BuildDraftProjection(_draft);
    }

    /// <summary>丢弃拥有者的草稿；公开 Authority 从未接触该草稿。</summary>
    public ActionDraftResult CancelActionDraft(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out _);
        if (reject is not null)
        {
            return RejectDraft(reject.Value);
        }

        InvalidateActionDraft();
        return new ActionDraftResult(true, null, null, null);
    }

    /// <summary>
    /// 通过常规公开 SubmitPlan 路径原子确认当前草稿。若出现任何
    /// 拒绝（例如预期 Revision 已过期），草稿仍保持打开且内容不变。
    /// <paramref name="intentId"/> 为 null 时生成新 ID；Revision 为 null 时使用当前
    /// 公开 Revision。
    /// </summary>
    public IntentAck ConfirmActionDraft(
        PlayerSide seat,
        string draftId,
        string? intentId = null,
        long? expectedRevision = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reject = ValidateActionDraft(seat, draftId, out var found);
        if (reject is not null)
        {
            throw new InvalidOperationException($"Action draft cannot be confirmed: {reject.Value}.");
        }

        var draft = found!;
        if (draft.Steps.Count == 0)
        {
            throw new InvalidOperationException("Cannot confirm an empty action draft.");
        }

        var envelope = new IntentEnvelope
        {
            IntentId = intentId ?? "draft-confirm-" + Guid.NewGuid().ToString("N"),
            ApiVersion = AtbDuelApi.Version,
            Kind = IntentKind.SubmitPlan,
            ExpectedRevision = expectedRevision ?? _publicRevision,
            PlayerSlot = seat,
            Plan = new ActionPlan { Steps = draft.Steps.Select(AuthorityIntentLedger.CloneStep).ToArray() },
        };

        // 在提交公开命令前先解除草稿关联，避免 OnPublicCommandAccepted 释放
        // 即将提升为正式状态的草稿；若 Authority 拒绝确认，则恢复该草稿。
        _draft = null;
        IntentAck ack;
        try
        {
            ack = SubmitIntent(seat, envelope);
        }
        catch
        {
            if (_draft is null)
            {
                _draft = draft;
            }

            throw;
        }

        if (!ack.Accepted)
        {
            if (ack.Reject == AuthorityRejectCode.SessionFaulted)
            {
                // 规范命令路径已经使草稿失效并隔离了
                // 会话。绝不能在终态 Authority 上复活工作分支。
                draft.Working.Dispose();
                return ack;
            }

            _draft = draft;
            return ack;
        }

        draft.Working.Dispose();
        return ack;
    }

    /// <summary>
    /// 供传输网关使用的无副作用草稿校验。若会话已不处于活动状态，
    /// 仍会像普通草稿操作一样使现有草稿失效。
    /// </summary>
    internal ActionDraftRejectCode? PeekActionDraftReject(PlayerSide seat, string draftId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ValidateActionDraft(seat, draftId, out _);
    }

    private ActionDraftRejectCode? ValidateActionDraft(
        PlayerSide seat,
        string draftId,
        out ActionDraftState? found)
    {
        found = _draft;
        if (found is null)
        {
            return ActionDraftRejectCode.DraftNotOpen;
        }

        if (_status != AuthoritySessionStatus.Active)
        {
            InvalidateActionDraft();
            found = null;
            return ActionDraftRejectCode.SessionNotActive;
        }

        if (found.Owner != seat)
        {
            found = null;
            return ActionDraftRejectCode.DraftNotOwned;
        }

        if (!string.Equals(found.DraftId, draftId, StringComparison.Ordinal))
        {
            found = null;
            return ActionDraftRejectCode.DraftNotOpen;
        }

        return null;
    }

    private void InvalidateActionDraft()
    {
        var draft = _draft;
        if (draft is null)
        {
            return;
        }

        _draft = null;
        draft.Working.Dispose();
    }

    private ActionDraftResult RejectDraft(ActionDraftRejectCode code, ActionDraftState? draft = null)
        => new(false, code, null, draft is null ? null : BuildDraftProjection(draft));

    private ActionDraftResult AcceptedDraft(ActionDraftState draft)
        => new(true, null, null, BuildDraftProjection(draft));

    private ActionDraftProjection BuildDraftProjection(ActionDraftState draft)
        => new(
            draft.DraftId,
            draft.Owner,
            draft.ActorUnitId,
            draft.BaseRevision,
            draft.Steps.Count,
            draft.Steps.Select(AuthorityIntentLedger.CloneStep).ToArray(),
            draft.Working.GetView(SeatViewer(draft.Owner)));

    /// <summary>
    /// 通过在全新组合上重放已接受的
    /// 公开操作日志，在当前已确认状态上构建一个未被观察的 Authority。控制器绑定不属于游戏状态，
    /// 因此此处会为真实 Authority 接纳的每个席位绑定一个惰性本地控制器。
    /// </summary>
    private AuthoritySession RebuildConfirmedState()
    {
        var root = new AuthoritySession(_setup);
        try
        {
            foreach (var seat in _controllers.BoundSeats.ToArray())
            {
                root.BindController(seat, new LocalHumanController());
            }

            _intents.ReplayOnto(root);

            if (!string.Equals(
                    CaptureConfirmedFingerprint(),
                    root.CaptureConfirmedFingerprint(),
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Confirmed-state history replay diverged from the live authority; " +
                    "an accepted state change was not recorded for rollback.");
            }

            return root;
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 捕获已确认状态回放必须复现的确定性 Authority 自有状态。
    /// 控制器绑定和私有草稿被有意排除：两者都不属于
    /// 已确认的游戏状态。这是失败即关闭的完整性检查，不是修复
    /// 缺失历史记录的手段。
    /// </summary>
    private string CaptureConfirmedFingerprint()
        => JsonSerializer.Serialize(new
        {
            Revision = _publicRevision,
            _status,
            GlobalTick = _domains.GlobalTick,
            ReplayDigest = ExportReplayDigest(),
            Player0 = ExportProjectedReplay(ViewerScope.Player0),
            Player1 = ExportProjectedReplay(ViewerScope.Player1),
            Spectator = ExportProjectedReplay(ViewerScope.Spectator),
        });

    private (AuthoritySession? Session, ActionReject? ActionReject) ExecuteDraftSteps(
        PlayerSide seat,
        IReadOnlyList<ActionPlanStep> steps)
    {
        var candidate = RebuildConfirmedState();
        try
        {
            if (steps.Count == 0)
            {
                return (candidate, null);
            }

            var envelope = new IntentEnvelope
            {
                IntentId = "draft-step-" + Guid.NewGuid().ToString("N"),
                ApiVersion = AtbDuelApi.Version,
                Kind = IntentKind.SubmitPlan,
                ExpectedRevision = candidate.Revision,
                PlayerSlot = seat,
                Plan = new ActionPlan { Steps = steps.Select(AuthorityIntentLedger.CloneStep).ToArray() },
            };
            var ack = candidate.SubmitIntent(seat, envelope);
            if (ack.Accepted)
            {
                return (candidate, null);
            }

            var actionReject = ack.ActionReject;
            candidate.Dispose();
            if (actionReject is not null)
            {
                return (null, actionReject);
            }

            throw new InvalidOperationException(
                $"Draft branch could not be executed against the confirmed root ({ack.Reject}).");
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    private sealed class ActionDraftState
    {
        public required string DraftId { get; init; }
        public required PlayerSide Owner { get; init; }
        public required int ActorUnitId { get; init; }
        public required long BaseRevision { get; init; }
        public required List<ActionPlanStep> Steps { get; set; }
        public required AuthoritySession Working { get; set; }
    }
}
