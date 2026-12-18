namespace AtbDuel.Core.Errors;

internal enum DuelErrorCode
{
    InvalidPhase,
    WrongSide,
    SetupAlreadySubmitted,
    InvalidSetup,
    NoPendingAction,
    InvalidPlan,
    NoValidSwapTarget,
    NoReserveWeapon,
    TargetRequired,
    TargetNotAllowed,
    TargetInvalid,
    SkillUnavailable,
    NoSkillTarget,
    CannotAdvanceTick,
}

internal sealed record DuelError(DuelErrorCode Code, string? Detail = null);
