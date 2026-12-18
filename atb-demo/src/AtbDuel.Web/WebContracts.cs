using AtbDuel.Contracts;

namespace AtbDuel.Web;

public sealed record NewSessionRequest(ulong? Seed = null);

public sealed record NewSessionResponse(ulong Seed);

public sealed record SetupRequest(DuelSide Side, DuelSetupSubmission Submission);

public sealed record PlanRequest(DuelSide Side, DuelActionPlan Plan);

public sealed record ReplayImportResult(bool Success, IReadOnlyList<DuelError> Errors);

public sealed record HostCapabilities(
    bool HotSeat,
    bool Preview,
    bool TickHostDriven,
    bool ReplayExport,
    bool ReplayImport);

public sealed record MetaResponse(
    string ApiVersion,
    string ContentVersion,
    string ContentHash,
    DuelRuleset Ruleset,
    DuelContentPack Content,
    HostCapabilities Capabilities,
    ulong Seed);
