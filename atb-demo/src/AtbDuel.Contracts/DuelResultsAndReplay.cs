using System.Text.Json.Serialization;

namespace AtbDuel.Contracts;

/// <summary>结构化错误：稳定枚举码 + 可选的字段路径与说明；宿主据此生成文案，不解析字符串。</summary>
public sealed record DuelError(DuelErrorCode Code, string? Path = null, string? Detail = null);

/// <summary>写命令结果。成功时 Revision 为命令后的修订号并携带新事件；被拒绝时不改变状态与事件流。</summary>
public sealed record DuelCommandResult(
    bool Success,
    DuelError? Error,
    int Revision,
    IReadOnlyList<DuelEvent> Events);

public sealed record DuelPreviewResult(
    bool Success,
    DuelError? Error,
    DuelActionPreview? Preview);

/// <summary>
/// 回放命令。仅记录成功改变状态的命令；预览、被拒绝的命令与被拒绝的计划不进入日志。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DuelReplaySetupCommand), "setup")]
[JsonDerivedType(typeof(DuelReplayBeginBattleCommand), "beginBattle")]
[JsonDerivedType(typeof(DuelReplayAdvanceTickCommand), "advanceTick")]
[JsonDerivedType(typeof(DuelReplaySubmitPlanCommand), "submitPlan")]
public abstract record DuelReplayCommand;

public sealed record DuelReplaySetupCommand(DuelSide Side, DuelSetupSubmission Submission)
    : DuelReplayCommand;

public sealed record DuelReplayBeginBattleCommand() : DuelReplayCommand;

public sealed record DuelReplayAdvanceTickCommand() : DuelReplayCommand;

public sealed record DuelReplaySubmitPlanCommand(DuelSide Side, DuelActionPlan Plan)
    : DuelReplayCommand;

/// <summary>
/// 可导出的完整回放：内容版本/哈希/规则集 + 随机种子 + 命令序列。
/// 使用相同内容包重放必然重建同一状态与事件序列；不依赖系统时间或隐式随机源。
/// </summary>
public sealed record DuelReplay(
    string ApiVersion,
    string ContentVersion,
    string ContentHash,
    DuelRuleset Ruleset,
    ulong Seed,
    IReadOnlyList<DuelReplayCommand> Commands);
