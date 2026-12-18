using System.Collections.Immutable;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;

namespace AtbDuel.Core.Engine;

internal sealed record CoreResult(
    bool Success,
    DuelError? Error,
    ImmutableArray<DuelEvent> Events)
{
    public static CoreResult Ok(ImmutableArray<DuelEvent> events) => new(true, null, events);

    public static CoreResult Fail(DuelErrorCode code, string? detail = null) =>
        new(false, new DuelError(code, detail), ImmutableArray<DuelEvent>.Empty);
}

internal sealed record PreviewResult(ActionPreview? Preview, DuelError? Error)
{
    public bool Success => Preview is not null;

    public static PreviewResult Ok(ActionPreview preview) => new(preview, null);

    public static PreviewResult Fail(DuelErrorCode code, string? detail = null) =>
        new(null, new DuelError(code, detail));
}
