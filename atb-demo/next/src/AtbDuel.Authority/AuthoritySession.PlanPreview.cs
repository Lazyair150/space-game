using AtbDuel.Contracts;
using AtbDuel.Kernel;
using ContractActionLockSlot = AtbDuel.Contracts.ActionLockSlot;
using ContractActionReject = AtbDuel.Contracts.ActionReject;
using ContractActionRejectCode = AtbDuel.Contracts.ActionRejectCode;
using ContractActionStepPreview = AtbDuel.Contracts.ActionStepPreview;
using ContractPlanPreview = AtbDuel.Contracts.PlanPreview;
using ContractPreviewEffect = AtbDuel.Contracts.PreviewEffect;
using ContractPreviewEffectKind = AtbDuel.Contracts.PreviewEffectKind;
using KernelActionStepPreview = AtbDuel.Kernel.ActionStepPreview;
using KernelPlan = AtbDuel.Kernel.KernelPlan;
using KernelPlanPreview = AtbDuel.Kernel.PlanPreview;
using KernelPlanStep = AtbDuel.Kernel.PlanStep;
using KernelPreviewEffect = AtbDuel.Kernel.PreviewEffect;
using KernelPreviewEffectKind = AtbDuel.Kernel.PreviewEffectKind;

namespace AtbDuel.Authority;

public sealed partial class AuthoritySession
{
    /// <summary>
    /// Owner-private, pure pre-submission preview of the pending actor's plan. It runs the same
    /// kernel <c>ActionPipeline</c> on a clone as submission (so locks, sources, targets, ranges and
    /// effects are the single rule source), never mutates the match, domains, public revision,
    /// events or any open draft, and never emits events or advances RNG.
    /// </summary>
    public ContractPlanPreview PreviewActionPlan(PlayerSide seat, ActionPlan plan)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(plan);
        if (_status != AuthoritySessionStatus.Active)
        {
            return RejectPreview(ContractActionRejectCode.InvalidPhase);
        }

        if (_match.State.Battle.PendingUnitId is not UnitId pending
            || _sides[pending] != (KernelSide)(int)seat)
        {
            return RejectPreview(ContractActionRejectCode.NotActorsTurn);
        }

        if (plan.Steps is null)
        {
            return RejectPreview(ContractActionRejectCode.UnknownAction);
        }

        var steps = new KernelPlanStep[plan.Steps.Count];
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (step is null || string.IsNullOrWhiteSpace(step.ActionId))
            {
                return RejectPreview(ContractActionRejectCode.UnknownAction, i);
            }

            steps[i] = new KernelPlanStep(
                step.ActionId,
                step.TargetUnitId is int target ? new UnitId(target) : null,
                step.OptionId,
                step.OptionVersion,
                step.SkillInstanceId,
                step.SkillOrderInstanceId,
                step.TargetPositionId);
        }

        _orderBridge.BeginPreviewSimulation();
        try
        {
            var preview = _match.PreviewPlan(new KernelPlan(steps));
            return MapPlanPreview(preview);
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }
    }

    private static ContractPlanPreview RejectPreview(ContractActionRejectCode code, int stepIndex = -1)
        => new()
        {
            Accepted = false,
            Reject = new ContractActionReject { Code = code, StepIndex = stepIndex },
            Steps = [],
        };

    private static ContractPlanPreview MapPlanPreview(KernelPlanPreview preview)
        => new()
        {
            Accepted = preview.Accepted,
            Reject = MapPlanReject(preview.Reject),
            Steps = preview.Steps.Select(MapPlanStep).ToArray(),
        };

    private static ContractActionStepPreview MapPlanStep(KernelActionStepPreview step)
        => new()
        {
            StepIndex = step.StepIndex,
            ActionId = step.ActionId,
            LockSlot = step.LockSlot is { } lockSlot ? (ContractActionLockSlot)(int)lockSlot : null,
            Reject = MapPlanReject(step.Reject),
            Effects = step.Effects.Select(MapPreviewEffect).ToArray(),
        };

    private static ContractActionReject? MapPlanReject(AtbDuel.Kernel.ActionReject? reject)
        => reject is null
            ? null
            : new ContractActionReject
            {
                Code = (ContractActionRejectCode)(int)reject.Code,
                StepIndex = reject.StepIndex,
                TargetUnitId = reject.Target?.Value,
            };

    private static ContractPreviewEffect MapPreviewEffect(KernelPreviewEffect effect)
        => new()
        {
            Kind = (ContractPreviewEffectKind)(int)effect.Kind,
            UnitId = effect.Unit?.Value,
            OtherUnitId = effect.OtherUnit?.Value,
            Value = effect.Value,
            CandidateCount = effect.CandidateCount,
        };
}
