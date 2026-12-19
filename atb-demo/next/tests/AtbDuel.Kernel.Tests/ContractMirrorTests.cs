using AtbDuel.Contracts;
using Xunit;
using ContractLockSlot = AtbDuel.Contracts.ActionLockSlot;
using ContractRejectCode = AtbDuel.Contracts.ActionRejectCode;
using ContractPreviewKind = AtbDuel.Contracts.PreviewEffectKind;
using ContractReplayFailureCode = AtbDuel.Contracts.ReplayFailureCode;
using ContractCapabilityAvailability = AtbDuel.Contracts.CapabilityAvailability;
using ContractModuleAvailability = AtbDuel.Contracts.ModuleAvailability;
using KernelLockSlot = AtbDuel.Kernel.ActionLockSlot;
using KernelPreviewKind = AtbDuel.Kernel.PreviewEffectKind;
using KernelRejectCode = AtbDuel.Kernel.ActionRejectCode;
using KernelReplayFailureCode = AtbDuel.Kernel.ReplayFailureCode;
using KernelCapabilityAvailability = AtbDuel.Kernel.CapabilityAvailability;
using KernelModuleAvailability = AtbDuel.Kernel.ModuleAvailability;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// Until the mapping layer exists, keep the public contract enums and stable ids
/// name-for-name and value-for-value aligned with the internal kernel.
/// </summary>
public sealed class ContractMirrorTests
{
    private static (string Name, int Value)[] Pairs<T>() where T : struct, Enum
        => Enum.GetValues<T>().Select(v => (v.ToString(), Convert.ToInt32(v))).ToArray();

    [Fact]
    public void Action_contract_enums_mirror_kernel_enums()
    {
        Assert.Equal(Pairs<ContractLockSlot>(), Pairs<KernelLockSlot>());
        Assert.Equal(Pairs<ContractRejectCode>(), Pairs<KernelRejectCode>());
        Assert.Equal(Pairs<ContractPreviewKind>(), Pairs<KernelPreviewKind>());
        Assert.Equal(Pairs<ContractReplayFailureCode>(), Pairs<KernelReplayFailureCode>());
        Assert.Equal(Pairs<ContractCapabilityAvailability>(), Pairs<KernelCapabilityAvailability>());
        Assert.Equal(Pairs<ContractModuleAvailability>(), Pairs<KernelModuleAvailability>());
    }

    [Fact]
    public void Capability_ids_mirror_kernel_ids()
    {
        Assert.Equal(AtbDuel.Contracts.CoreCapabilityIds.PrepSwap, KernelCapabilities.PrepSwap);
        Assert.Equal(AtbDuel.Contracts.CoreCapabilityIds.PrepSwitch, KernelCapabilities.PrepSwitch);
        Assert.Equal(AtbDuel.Contracts.CoreCapabilityIds.CombatAttack, KernelCapabilities.CombatAttack);
        Assert.Equal(AtbDuel.Contracts.CoreCapabilityIds.CombatSkill, KernelCapabilities.CombatSkill);
        Assert.Equal(AtbDuel.Contracts.CoreCapabilityIds.CombatOrder, KernelCapabilities.CombatOrder);
    }

    [Fact]
    public void Replay_command_ids_mirror_kernel_ids()
    {
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.BeginBattle, KernelCommandIds.BeginBattle);
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.AdvanceTick, KernelCommandIds.AdvanceTick);
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.SubmitPlan, KernelCommandIds.SubmitPlan);
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.Kill, KernelCommandIds.Kill);
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.RescheduleTarget, KernelCommandIds.RescheduleTarget);
        Assert.Equal(AtbDuel.Contracts.ReplayCommandIds.CommitAssemblyChange, KernelCommandIds.CommitAssemblyChange);
    }

    [Fact]
    public void Api_version_matches_preview_start_and_contract_types_exist()
    {
        Assert.Equal("0.1.0-preview.4", AtbDuelApi.Version);
        Assert.Equal(1, ReplayLog.CurrentFormatVersion);
        Assert.NotNull(typeof(ActionPlan));
        Assert.NotNull(typeof(PlanPreview));
        Assert.NotNull(typeof(ActionReject));
        Assert.NotNull(typeof(AtbDuel.Contracts.ReplayHeader));
        Assert.NotNull(typeof(AtbDuel.Contracts.ReplayCommand));
        Assert.NotNull(typeof(AtbDuel.Contracts.ReplayValidation));
        Assert.NotNull(typeof(AtbDuel.Contracts.CapabilityState));
        Assert.NotNull(typeof(AtbDuel.Contracts.ModuleKindState));
    }
}
