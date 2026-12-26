using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// Environment concept: visibility. The kernel asks the compiled visibility layout at
/// disclosure points (seed, weapon use, weapon switch) instead of hard-coding reveal flags;
/// replacing the concept changes what becomes public and replay verifies the configuration.
/// </summary>
public sealed class EnvironmentVisibilityTests
{
    private static UnitId Id(int value) => new(value);

    private static readonly WeaponProfile Blade = new("blade", "blade", 0, TargetMode.Single, 2, 2, 1);
    private static readonly WeaponProfile Backup = new("backup", "blade", 1, TargetMode.Single, 1, 1, 1);

    private static UnitSeed[] Duel(WeaponProfile? reserve = null) =>
    [
        UnitSeed.Battle(1, KernelSide.Player0, 3, 1, currentWeapon: Blade, reserveWeapon: reserve ?? Backup),
        UnitSeed.Battle(2, KernelSide.Player1, 4, 100),
    ];

    private static void ReachPendingPlayer0(KernelMatch match)
    {
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
    }

    [Fact]
    public void Standard_visibility_reveals_the_current_weapon_and_hides_the_reserve()
    {
        var match = KernelMatch.Create(5, Duel());
        var unit = match.State.Battle.Find(Id(1))!;

        Assert.True(unit.Current!.Revealed);
        Assert.False(unit.Reserve!.Revealed);

        Assert.True(match.BeginBattle());
        Assert.True(match.State.Registry.Find(StateSubjects.Weapon(Id(1), unit.Current.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: true });
        Assert.True(match.State.Registry.Find(StateSubjects.Weapon(Id(1), unit.Reserve.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: false });
    }

    [Fact]
    public void Hidden_start_reveals_the_current_weapon_only_when_it_is_used_to_attack()
    {
        var visibility = new VisibilityLayout("hidden", false, false, revealOnSwitch: true, revealOnUse: true);
        var match = KernelMatch.Create(7, Duel(), visibility: visibility);
        ReachPendingPlayer0(match);

        var actor = match.State.Battle.Find(Id(1))!;
        Assert.False(actor.Current!.Revealed);
        Assert.False(actor.Reserve!.Revealed);

        var attack = new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]);
        Assert.True(match.SubmitPlan(attack).Accepted, match.PreviewPlan(attack).Reject?.Code.ToString());

        actor = match.State.Battle.Find(Id(1))!;
        Assert.True(actor.Current!.Revealed);
        Assert.False(actor.Reserve!.Revealed);
        Assert.True(match.State.Registry.Find(StateSubjects.Weapon(Id(1), actor.Current.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: true });
        Assert.True(match.State.Registry.Find(StateSubjects.Weapon(Id(1), actor.Reserve.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: false });
    }

    [Fact]
    public void Disabling_use_disclosure_keeps_the_weapon_hidden_after_an_attack()
    {
        var visibility = new VisibilityLayout("silent-use", false, false, revealOnSwitch: true, revealOnUse: false);
        var match = KernelMatch.Create(9, Duel(), visibility: visibility);
        ReachPendingPlayer0(match);

        var attack = new KernelPlan([new PlanStep(BaselineActions.CombatAttack, Id(2))]);
        Assert.True(match.SubmitPlan(attack).Accepted);

        var actor = match.State.Battle.Find(Id(1))!;
        Assert.False(actor.Current!.Revealed);
        Assert.False(actor.Reserve!.Revealed);
    }

    [Fact]
    public void Switch_disclosure_is_gated_by_the_visibility_concept()
    {
        var silent = new VisibilityLayout("silent-switch", false, false, revealOnSwitch: false, revealOnUse: false);
        var hiddenMatch = KernelMatch.Create(11, Duel(), visibility: silent);
        ReachPendingPlayer0(hiddenMatch);
        Assert.True(hiddenMatch.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.PrepSwitch)])).Accepted);

        var hiddenActor = hiddenMatch.State.Battle.Find(Id(1))!;
        Assert.Equal("backup", hiddenActor.Current!.Profile.Id);
        Assert.False(hiddenActor.Current.Revealed);
        Assert.False(hiddenActor.Reserve!.Revealed);
        Assert.True(hiddenMatch.State.Registry.Find(StateSubjects.Weapon(Id(1), hiddenActor.Current.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: false });

        var loud = new VisibilityLayout("loud-switch", false, false, revealOnSwitch: true, revealOnUse: false);
        var revealedMatch = KernelMatch.Create(11, Duel(), visibility: loud);
        ReachPendingPlayer0(revealedMatch);
        Assert.True(revealedMatch.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.PrepSwitch)])).Accepted);

        var revealedActor = revealedMatch.State.Battle.Find(Id(1))!;
        Assert.Equal("backup", revealedActor.Current!.Profile.Id);
        Assert.True(revealedActor.Current.Revealed);
        Assert.True(revealedActor.Reserve!.Revealed);
        Assert.True(revealedMatch.State.Registry.Find(StateSubjects.Weapon(Id(1), revealedActor.Current.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: true });
        Assert.True(revealedMatch.State.Registry.Find(StateSubjects.Weapon(Id(1), revealedActor.Reserve.InstanceId))
            is { Kind: RegistryRecordKind.Weapon, Revealed: true });
    }

    [Fact]
    public void Replay_roundtrips_a_custom_visibility_concept_and_rejects_a_mismatched_one()
    {
        var visibility = new VisibilityLayout("hidden-switch", false, false, revealOnSwitch: true, revealOnUse: true);
        var match = KernelMatch.Create(13, Duel(), visibility: visibility);
        ReachPendingPlayer0(match);
        Assert.True(match.SubmitPlan(new KernelPlan([new PlanStep(BaselineActions.PrepSwitch)])).Accepted);
        var log = match.ExportReplay();
        Assert.Equal("hidden-switch", log.Visibility.Id);

        var same = KernelMatch.Replay(
            log,
            new KernelRuleset(
                KernelRuleset.BaselineId,
                TimingPolicySet.Default,
                ActionRegistry.Default,
                Visibility: visibility));
        Assert.True(same.Ok, same.Failure?.Code.ToString());
        Assert.True(same.Match!.State.Battle.Find(Id(1))!.Current!.Revealed);
        Assert.Equal(log.FinalDigest, same.Match.ExportReplay().FinalDigest);

        var mismatched = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.False(mismatched.Ok);
        Assert.Equal(ReplayFailureCode.ConfigurationMismatch, mismatched.Failure!.Code);
    }
}
