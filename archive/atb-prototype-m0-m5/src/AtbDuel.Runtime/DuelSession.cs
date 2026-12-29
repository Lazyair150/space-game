using AtbDuel.Contracts;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using CoreResult = AtbDuel.Core.Engine.CoreResult;

namespace AtbDuel.Runtime;

/// <summary>
/// 对局的唯一对外会话门面：持有 Core 唯一状态与事件日志，按视角投影快照/事件并记录回放命令。
/// 非线程安全：创建线程或宿主串行队列为唯一访问者，宿主须自行串行化调用。
/// </summary>
public sealed class DuelSession
{
    private readonly DuelContent _content;
    private readonly DuelMatch _match;
    private readonly ulong _seed;
    private readonly string _contentHash;
    private readonly List<DuelEvent> _log = [];
    private readonly List<DuelReplayCommand> _commands = [];
    private long _nextSequence = 1;

    private DuelSession(DuelContent content, DuelMatch match, ulong seed, string contentHash)
    {
        _content = content;
        _match = match;
        _seed = seed;
        _contentHash = contentHash;
    }

    /// <summary>校验内容包并创建新对局；内容无效或不满足规则约束时返回结构化错误列表。</summary>
    public static bool TryCreate(
        DuelContentPack content,
        ulong seed,
        out DuelSession? session,
        out IReadOnlyList<DuelError> errors)
    {
        session = null;
        if (!ContentMapper.TryBuildContent(content, out var coreContent, out errors))
            return false;

        var match = DuelMatch.Create(coreContent!, seed);
        session = new DuelSession(
            coreContent!,
            match,
            seed,
            ContentMapper.ComputeContentHash(coreContent!));
        return true;
    }

    /// <summary>从回放重建对局；内容版本/哈希/规则集不匹配或命令序列非法时返回结构化错误。</summary>
    public static bool TryFromReplay(
        DuelContentPack content,
        DuelReplay replay,
        out DuelSession? session,
        out IReadOnlyList<DuelError> errors)
    {
        session = null;
        if (replay is null)
        {
            errors = [new DuelError(DuelErrorCode.ReplayInvalid, "$", "回放内容为空。")];
            return false;
        }

        if (!ContentMapper.TryBuildContent(content, out var coreContent, out errors))
            return false;

        var contentHash = ContentMapper.ComputeContentHash(coreContent!);
        if (replay.ApiVersion != DuelApiVersion.Version)
        {
            errors =
            [
                new DuelError(
                    DuelErrorCode.ReplayInvalid,
                    "$.apiVersion",
                    $"回放 API 版本 {replay.ApiVersion} 与当前契约 {DuelApiVersion.Version} 不一致。"),
            ];
            return false;
        }

        if (replay.ContentVersion != coreContent!.ContentVersion ||
            replay.ContentHash != contentHash ||
            !Equals(replay.Ruleset, ContentMapper.ToContract(coreContent.Ruleset)))
        {
            errors =
            [
                new DuelError(
                    DuelErrorCode.ReplayContentMismatch,
                    "$.contentHash",
                    "回放所记录的内容版本、哈希或规则集与当前内容包不一致。"),
            ];
            return false;
        }

        if (replay.Commands is null)
        {
            errors = [new DuelError(DuelErrorCode.ReplayInvalid, "$.commands", "回放命令列表缺失。")];
            return false;
        }

        var rebuilt = new DuelSession(coreContent, DuelMatch.Create(coreContent, replay.Seed), replay.Seed, contentHash);
        for (var index = 0; index < replay.Commands.Count; index++)
        {
            var command = replay.Commands[index];
            DuelCommandResult? result = command switch
            {
                DuelReplaySetupCommand setup => rebuilt.SubmitSetup(setup.Side, setup.Submission),
                DuelReplayBeginBattleCommand => rebuilt.BeginBattle(),
                DuelReplayAdvanceTickCommand => rebuilt.AdvanceTick(),
                DuelReplaySubmitPlanCommand plan => rebuilt.SubmitPlan(plan.Side, plan.Plan),
                _ => null,
            };

            if (result is null || !result.Success)
            {
                var detail = result?.Error is { } error
                    ? $"{error.Code}: {error.Detail}"
                    : "无法识别的回放命令。";
                errors =
                [
                    new DuelError(
                        DuelErrorCode.ReplayInvalid,
                        $"$.commands[{index}]",
                        detail),
                ];
                return false;
            }
        }

        session = rebuilt;
        return true;
    }

    /// <summary>获取指定视角的当前完整快照；视角不可见字段直接省略。</summary>
    public DuelSnapshot GetSnapshot(DuelSide viewer)
    {
        ValidateViewer(viewer);
        return SnapshotProjector.Project(_match.State, _content, _contentHash, viewer);
    }

    /// <summary>返回序列号大于 afterSequence 的追加式事件；当前所有事件均为公开事实。</summary>
    public IReadOnlyList<DuelEvent> GetEvents(DuelSide viewer, long afterSequence = 0)
    {
        ValidateViewer(viewer);
        return _log
            .Where(evt => evt.Sequence is { } sequence && sequence > afterSequence && IsVisibleTo(evt, viewer))
            .ToArray();
    }

    /// <summary>锁定一方准备配置；双方均锁定后自动进入 Reveal 并公开阵容与当前武器。</summary>
    public DuelCommandResult SubmitSetup(DuelSide side, DuelSetupSubmission submission)
    {
        if (!ContentMapper.IsValidSide(side))
            return Fail(DuelErrorCode.WrongSide, "未知的对局方。");

        var coreSubmission = ContentMapper.ToCore(submission);
        return Execute(
            () => _match.SubmitSetup(ContentMapper.MapSide(side), coreSubmission!),
            () => new DuelReplaySetupCommand(side, CloneSetup(submission)));
    }

    /// <summary>Reveal → Battle：开始第 1 回合并启动行动条。</summary>
    public DuelCommandResult BeginBattle() =>
        Execute(
            () => _match.BeginBattle(),
            () => new DuelReplayBeginBattleCommand());

    /// <summary>仅在 Battle 且没有待指派行动时推进一个 tick。</summary>
    public DuelCommandResult AdvanceTick() =>
        Execute(
            () => _match.AdvanceTick(),
            () => new DuelReplayAdvanceTickCommand());

    /// <summary>对当前待指派行动执行只读预览；不改变状态、不追加事件、不消耗随机源。</summary>
    public DuelPreviewResult PreviewPlan(DuelSide side, DuelActionPlan plan)
    {
        if (!ContentMapper.IsValidSide(side))
            return new DuelPreviewResult(
                false,
                new DuelError(DuelErrorCode.WrongSide, null, "未知的对局方。"),
                null);

        var corePlan = ContentMapper.ToCore(plan);
        var result = _match.PreviewPlan(ContentMapper.MapSide(side), corePlan!);
        if (!result.Success)
        {
            return new DuelPreviewResult(
                false,
                ContentMapper.ToContract(result.Error!),
                null);
        }

        var preview = result.Preview!;
        var contractPreview = new DuelActionPreview(
            preview.Unit.Value,
            ContentMapper.MapOrder(preview.Order),
            preview.ViewCell,
            preview.AttackRange,
            preview.EffectiveWeapon?.Id.Value,
            preview.IsBarehand,
            preview.Skill?.Id.Value,
            preview.AttackCandidates.Select(id => id.Value).ToArray(),
            preview.SkillCandidates.Select(id => id.Value).ToArray(),
            preview.ContainsRandom,
            preview.SkillWeaponInstanceId?.Value,
            preview.SkillPromotedWeaponInstanceId?.Value,
            preview.DeterministicEvents.Select(evt => EventMapper.Map(evt, null)).ToArray());

        return new DuelPreviewResult(true, null, contractPreview);
    }

    /// <summary>提交并结算当前待指派行动；成功后记录回放命令并返回新事件。</summary>
    public DuelCommandResult SubmitPlan(DuelSide side, DuelActionPlan plan)
    {
        if (!ContentMapper.IsValidSide(side))
            return Fail(DuelErrorCode.WrongSide, "未知的对局方。");

        var corePlan = ContentMapper.ToCore(plan);
        return Execute(
            () => _match.SubmitPlan(ContentMapper.MapSide(side), corePlan!),
            () => new DuelReplaySubmitPlanCommand(side, ClonePlan(plan)));
    }

    /// <summary>导出当前对局的完整回放（种子 + 已成功改变状态的命令序列 + 内容校验信息）。</summary>
    public DuelReplay ExportReplay() =>
        new(
            DuelApiVersion.Version,
            _content.ContentVersion,
            _contentHash,
            ContentMapper.ToContract(_content.Ruleset),
            _seed,
            _commands.ToArray());

    private DuelCommandResult Execute(Func<CoreResult> action, Func<DuelReplayCommand>? replayCommand)
    {
        var result = action();
        if (!result.Success)
        {
            return new DuelCommandResult(
                false,
                ContentMapper.ToContract(result.Error!),
                _match.State.Revision,
                Array.Empty<DuelEvent>());
        }

        var events = new List<DuelEvent>(result.Events.Length);
        foreach (var coreEvent in result.Events)
        {
            var mapped = EventMapper.Map(coreEvent, _nextSequence++);
            _log.Add(mapped);
            events.Add(mapped);
        }

        if (replayCommand is not null)
            _commands.Add(replayCommand());

        return new DuelCommandResult(true, null, _match.State.Revision, events);
    }

    private DuelCommandResult Fail(DuelErrorCode code, string? detail) =>
        new(false, new DuelError(code, null, detail), _match.State.Revision, Array.Empty<DuelEvent>());

    private static void ValidateViewer(DuelSide viewer)
    {
        if (!ContentMapper.IsValidSide(viewer))
            throw new ArgumentOutOfRangeException(nameof(viewer), viewer, "未知的视角方。");
    }

    // 当前所有事件均为公开事实（含已提交的计划与已公开武器）。若未来引入私有事件，
    // 必须在此按 viewer 过滤并以投影泄漏测试覆盖。
    private static bool IsVisibleTo(DuelEvent evt, DuelSide viewer) => true;

    private static DuelSetupSubmission CloneSetup(DuelSetupSubmission submission) =>
        new(submission.Units
            .Select(unit => new DuelSetupUnit(
                unit.CharacterId,
                unit.CurrentWeaponDefId,
                unit.ReserveWeaponDefId,
                unit.Cell))
            .ToArray());

    private static DuelActionPlan ClonePlan(DuelActionPlan plan) =>
        new(
            plan.Order,
            new DuelPrepAction(plan.Prep.Kind, plan.Prep.TargetUnitId),
            new DuelCombatAction(plan.Combat.Kind, plan.Combat.TargetUnitId));
}
