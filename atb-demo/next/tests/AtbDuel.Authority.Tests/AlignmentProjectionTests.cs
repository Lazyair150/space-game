using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>Black-box checks for ADR-0026: terminal fault quarantine and owner-full replay.</summary>
public sealed class AlignmentProjectionTests
{
    private sealed class FaultSwitch
    {
        public bool Faulted;
    }

    private sealed class FaultingBackend : IForkableCharacterDomainBackend
    {
        private readonly IForkableCharacterDomainBackend _inner;
        private readonly FaultSwitch _faults;
        private readonly int _unitId;
        public FaultingBackend(IForkableCharacterDomainBackend inner, FaultSwitch faults, int unitId)
        {
            _inner = inner;
            _faults = faults;
            _unitId = unitId;
        }
        public string BackendId => _inner.BackendId;
        public ResourceView CaptureResource()
        {
            var resource = _inner.CaptureResource();
            return _faults.Faulted && _unitId == 1 ? resource with { Faulted = true } : resource;
        }
        public bool AddLiquid(LiquidKind liquid, int count) => _inner.AddLiquid(liquid, count);
        public bool AddJar(ShapeId shape, LiquidKind liquid) => _inner.AddJar(shape, liquid);
        public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
            => _inner.InstallWorkbench(definition);
        public bool RemoveWorkbench(BackendModuleHandle handle) => _inner.RemoveWorkbench(handle);
        public OrderPreviewView PreviewOrder(OrderModuleDefinition definition) => _inner.PreviewOrder(definition);
        public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
            => _inner.ExecuteOrder(definition, maxSchedulerTicks);
        public ICharacterDomainBackend CreateFork()
            => new FaultingBackend((IForkableCharacterDomainBackend)_inner.CreateFork(), _faults, _unitId);
        public bool RetainAfterFork(ICharacterDomainBackend adoptedFork)
            => adoptedFork is FaultingBackend other && _inner.RetainAfterFork(other._inner);
        public void Dispose() => _inner.Dispose();
    }

    private sealed class FaultingBackendFactory(FaultSwitch faults) : ICharacterDomainBackendFactory
    {
        public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
            => new FaultingBackend(new V3DomainBackend(spec), faults, spec.Setup.Id.Value);
    }

    [Fact]
    public void Commit_fault_is_quarantined_terminally_and_only_a_new_session_can_play()
    {
        var faults = new FaultSwitch();
        var factory = new FaultingBackendFactory(faults);
        using var session = AuthorityFixtures.NewSession(
            91,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6) with { BackendFactory = factory },
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6) with { BackendFactory = factory });
        AuthorityFixtures.BindBoth(session);

        faults.Faulted = true;
        var begin = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, "fault-begin"));
        Assert.True(begin.Accepted);
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);
        Assert.Equal(AuthoritySessionStatus.Faulted, session.GetView(ViewerScope.Player0).Status);

        var rejected = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick));
        Assert.False(rejected.Accepted);
        Assert.Equal(AuthorityRejectCode.SessionFaulted, rejected.Reject);
        Assert.Throws<InvalidOperationException>(() => session.Pause());
        Assert.Throws<InvalidOperationException>(() => session.Resume());
        Assert.Equal(AuthoritySessionStatus.Faulted, session.Status);

        var replay = session.ExportProjectedReplay(ViewerScope.Player0);
        Assert.Equal(AuthoritySessionStatus.Faulted, replay.FinalView.Status);
        Assert.NotNull(replay.InitialView);
    }

    [Fact]
    public void Owner_full_projection_is_private_and_immutable_in_replay_export()
    {
        var weaponSkill = new SkillInstance(
            new SkillInstanceId("test-owner-weapon-skill"),
            AuthorityFixtures.TestSkillId,
            SkillKind.Weapon,
            [new SkillOrderInstance("test-order", [new OrderRequirement(AuthorityFixtures.Wood, LiquidKind.Yin, 2)])]);
        var ownerUnit = AuthorityFixtures.Unit(
            1,
            PlayerSide.Player0,
            3,
            baseTick: 2,
            maxHp: 4) with
        {
            Weapons = WeaponComposition.Of(
                AuthorityFixtures.Weapon("owner-weapon", "w-owner-current"),
                AuthorityFixtures.Weapon("owner-reserve", "w-owner-reserve")),
            CurrentWeaponSkillInstanceIds = [weaponSkill.Id],
        };
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 7,
            Units = [ownerUnit, AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 4)],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
            SkillInventory = new SkillLibrary([weaponSkill]),
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session);

        var p0 = session.GetView(ViewerScope.Player0);
        var owner = Assert.Single(p0.OwnUnits!);
        Assert.NotNull(owner.Domain!.World);
        Assert.NotEmpty(owner.Domain!.World!.Zones);
        Assert.NotEmpty(owner.Domain!.World.Zones[0].LiquidStocks);
        Assert.NotNull(owner.CurrentWeapon);
        Assert.Equal(2, owner.CurrentWeapon!.DamagePerHit);
        Assert.NotNull(owner.ReserveWeapon);
        Assert.Contains(owner.Domain!.StateFacts, fact =>
            fact.Subject == "unit:1"
            && fact.Kind == ProjectedStateFactKind.Exists
            && fact.Value
            && fact.Reason == "registered");
        // Facts are sparse: an absent Dead row means the unit is alive; only true facts are recorded.
        Assert.DoesNotContain(owner.Domain!.StateFacts, fact =>
            fact.Subject == "unit:1" && fact.Kind == ProjectedStateFactKind.Dead && fact.Value);
        Assert.DoesNotContain(owner.Domain!.StateFacts, fact => fact.Subject.StartsWith("unit:2", StringComparison.Ordinal));
        Assert.Contains(owner.Domain!.RegisteredSlots, slot =>
            slot.Kind == ProjectedRegistryRecordKind.ActionSlot && slot.ActionSlot == "Combat");
        Assert.Contains(owner.Domain!.RegisteredSlots, slot =>
            slot.Kind == ProjectedRegistryRecordKind.AbilitySource
            && slot.SourceKind == ProjectedAbilitySourceKind.WeaponSkill);

        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.True(spectator.OwnUnits is null || spectator.OwnUnits.Count == 0);
        var spectatorJson = AuthorityFixtures.Json(spectator);
        Assert.DoesNotContain("\"World\":", spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"StateFacts\":", spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"RegisteredSlots\":", spectatorJson, StringComparison.Ordinal);
        var p1 = session.GetView(ViewerScope.Player1);
        Assert.NotNull(Assert.Single(p1.OwnUnits!).Domain!.World);
        // Role identity is derived from the single role template and is public; private weapon
        // individual identities never leak into the spectator read model.
        Assert.Contains("\"RoleId\":\"role-r4\"", spectatorJson, StringComparison.Ordinal);
        Assert.DoesNotContain("weapon-p0-1-current", spectatorJson, StringComparison.Ordinal);

        var first = session.ExportProjectedReplay(ViewerScope.Player0);
        var firstJson = AuthorityFixtures.Json(first);
        Assert.Contains("\"World\":", firstJson, StringComparison.Ordinal);
        Assert.Contains("\"CurrentWeapon\":", firstJson, StringComparison.Ordinal);
        Assert.Contains("\"StateFacts\":", firstJson, StringComparison.Ordinal);
        Assert.Contains("\"RegisteredSlots\":", firstJson, StringComparison.Ordinal);
        var tickBefore = first.FinalView.Battle.WorldTick;
        AuthorityFixtures.Advance(session);
        Assert.Equal(tickBefore, first.FinalView.Battle.WorldTick);
        var second = session.ExportProjectedReplay(ViewerScope.Player0);
        Assert.True(second.FinalView.Battle.WorldTick > first.FinalView.Battle.WorldTick);
        Assert.NotEqual(firstJson, AuthorityFixtures.Json(second));
    }
}
