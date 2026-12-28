using System.Diagnostics;
using System.Text.Json;
using AtbDuel.Characters;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Scale.Tests;

/// <summary>
/// R5.3 performance/scale baseline: deterministic multi-domain long games, tick-end monitor
/// refresh cost and assembly-change frequency under explicit, generous CI budgets. Measured
/// numbers are reported as evidence; they never feed back into rules or content values.
/// </summary>
public sealed class ScaleAndPerformanceTests(ITestOutputHelper output)
{
    private const int ProductionTicks = 1000;
    private const int OrderRefreshTicks = 240;
    private const int AssemblyPairs = 200;
    private const int LongPveMaxSteps = 3000;

    private static string Json(object? value) => JsonSerializer.Serialize(value);

    private static (int Ticks, long ElapsedMs, string Digest, string FinalView) RunProductionScale(ulong seed)
    {
        using var session = ScaleFixtures.CreateSixUnitSession(seed, withOrders: false);
        var intentCounter = 0;
        var start = Stopwatch.GetTimestamp();
        var ack = session.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, "scale-begin"));
        Assert.True(ack.Accepted, ack.Reject?.ToString());
        var ticks = ScaleFixtures.DriveTicks(session, ProductionTicks, ref intentCounter);
        var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return (ticks, elapsed, session.ExportReplayDigest(), Json(session.GetView(ViewerScope.Spectator)));
    }

    [Fact]
    public void Six_domain_long_production_is_deterministic_within_budget()
    {
        var first = RunProductionScale(seed: 61);
        var second = RunProductionScale(seed: 61);

        output.WriteLine(
            $"six-domain production: ticks={first.Ticks} elapsedMs={first.ElapsedMs} " +
            $"msPerTick={(double)first.ElapsedMs / Math.Max(1, first.Ticks):0.000}");

        Assert.Equal(ProductionTicks, first.Ticks);
        Assert.Equal(first.Ticks, second.Ticks);
        Assert.Equal(first.Digest, second.Digest);
        Assert.Equal(first.FinalView, second.FinalView);
        Assert.True(first.ElapsedMs < 15_000, $"production scale exceeded budget: {first.ElapsedMs}ms");
        Assert.True(second.ElapsedMs < 15_000, $"production scale exceeded budget: {second.ElapsedMs}ms");

        using var inspection = ScaleFixtures.CreateSixUnitSession(seed: 61, withOrders: false);
        var intentCounter = 0;
        Assert.True(inspection.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(inspection, PlayerSide.Player0, IntentKind.BeginBattle, "scale-begin")).Accepted);
        ScaleFixtures.DriveTicks(inspection, ProductionTicks, ref intentCounter);
        var ownUnits = inspection.GetView(ViewerScope.Player0).OwnUnits!;
        Assert.Equal(3, ownUnits.Count);
        Assert.All(ownUnits, u =>
        {
            Assert.True(u.Domain!.LastWorldTick == ProductionTicks);
            Assert.True(u.Domain!.JarCount >= 1);
            var module = Assert.Single(u.Domain!.Modules);
            Assert.Equal(ProjectedModuleKind.Producer, module.Kind);
            Assert.True(module.Installed && module.Enabled);
        });
    }

    private static (int Ticks, long ElapsedMs, string Digest, long Revision) RunOrderRefreshScale(ulong seed)
    {
        using var session = ScaleFixtures.CreateSixUnitSession(seed, withOrders: true);
        var intentCounter = 0;
        var start = Stopwatch.GetTimestamp();
        var ack = session.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, "scale-order-begin"));
        Assert.True(ack.Accepted, ack.Reject?.ToString());
        var ticks = ScaleFixtures.DriveTicks(session, OrderRefreshTicks, ref intentCounter);
        var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return (ticks, elapsed, session.ExportReplayDigest(), session.Revision);
    }

    [Fact]
    public void Tick_end_order_readout_refresh_for_six_domains_meets_budget()
    {
        var first = RunOrderRefreshScale(seed: 67);
        var second = RunOrderRefreshScale(seed: 67);

        output.WriteLine(
            $"six-domain order refresh: ticks={first.Ticks} elapsedMs={first.ElapsedMs} " +
            $"msPerTick={(double)first.ElapsedMs / Math.Max(1, first.Ticks):0.000}");

        Assert.Equal(OrderRefreshTicks, first.Ticks);
        Assert.Equal(first.Digest, second.Digest);
        Assert.Equal(first.Revision, second.Revision);
        Assert.True(first.ElapsedMs < 30_000, $"order refresh scale exceeded budget: {first.ElapsedMs}ms");
        Assert.True(second.ElapsedMs < 30_000, $"order refresh scale exceeded budget: {second.ElapsedMs}ms");
    }

    private static (long ElapsedMs, string Digest, long Revision, int AssemblyVersion, int Changes) RunAssemblyFrequency(ulong seed)
    {
        using var session = ScaleFixtures.CreateSixUnitSession(seed, withOrders: true);
        var producerId = session.GetView(ViewerScope.Player0).OwnUnits!
            .First(u => u.UnitId == 1)
            .Domain!.Modules.First(m => m.Kind == ProjectedModuleKind.Producer).ModuleId;
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < AssemblyPairs; i++)
        {
            var disabled = session.DisableModule(1, producerId);
            Assert.True(disabled.Accepted, disabled.RejectCode ?? "disable rejected");
            var enabled = session.EnableModule(1, producerId);
            Assert.True(enabled.Accepted, enabled.RejectCode ?? "enable rejected");
        }

        var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var domain = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain!;
        return (elapsed, session.ExportReplayDigest(), session.Revision, domain.AssemblyVersion, domain.Modules.Count);
    }

    [Fact]
    public void Repeated_assembly_changes_are_deterministic_and_bounded()
    {
        var first = RunAssemblyFrequency(seed: 71);
        var second = RunAssemblyFrequency(seed: 71);

        output.WriteLine(
            $"assembly changes: pairs={AssemblyPairs} elapsedMs={first.ElapsedMs} " +
            $"assemblyVersion={first.AssemblyVersion} publicRevision={first.Revision}");

        Assert.Equal(1 + 3 + AssemblyPairs * 2, first.AssemblyVersion);
        Assert.Equal(first.AssemblyVersion, second.AssemblyVersion);
        Assert.Equal(0, first.Revision);
        Assert.Equal(0, second.Revision);
        Assert.Equal(first.Digest, second.Digest);
        Assert.Equal(3, first.Changes);
        Assert.True(first.ElapsedMs < 20_000, $"assembly change scale exceeded budget: {first.ElapsedMs}ms");
        Assert.True(second.ElapsedMs < 20_000, $"assembly change scale exceeded budget: {second.ElapsedMs}ms");
    }

    private static (long ElapsedMs, string Digest, int Steps, int Rounds, string Outcome, AuthoritySessionStatus Status) RunLongPve(ulong seed)
    {
        var units = new List<AuthorityUnitSetup>();
        for (var i = 0; i < 3; i++)
        {
            units.Add(ScaleFixtures.Unit(i + 1, PlayerSide.Player0, i + 1, baseTick: 2, maxHp: 8, capacity: 6, damage: 2));
            units.Add(ScaleFixtures.Unit(i + 4, PlayerSide.Player1, i + 4, baseTick: 3, maxHp: 8, capacity: 6, damage: 2));
        }

        using var session = AuthoritySession.Create(new AuthoritySetup
        {
            BackendFactory = V3DomainBackendFactory.Default,
            Seed = seed,
            Units = units,
            Skills = new Dictionary<string, SkillDefinition> { [ScaleFixtures.OrderSkillId] = ScaleFixtures.OrderSkill },
            SkillInventory = new SkillLibrary(units.Select(unit =>
                ScaleFixtures.OrderSkillInstance(unit.UnitId, $"scale-order-{unit.UnitId}"))),
        });
        session.BindController(PlayerSide.Player0, new BaselineAiController("scale-ai-p0"));
        session.BindController(PlayerSide.Player1, new BaselineAiController("scale-ai-p1"));
        Assert.True(session.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, "scale-pve-begin")).Accepted);

        var start = Stopwatch.GetTimestamp();
        var steps = 0;
        for (; steps < LongPveMaxSteps && session.Status != AuthoritySessionStatus.Completed; steps++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            var invocation = spectator.Battle.PendingUnitId is int pending
                ? session.InvokeController(spectator.Battle.Units.First(u => u.UnitId == pending).Side)
                : session.InvokeController(PlayerSide.Player0);
            Assert.NotNull(invocation.Ack);
            Assert.True(invocation.Ack!.Accepted, $"{invocation.Seat}: {invocation.Ack.Reject}/{invocation.Ack.ActionReject?.Code}");
        }

        var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var finalView = session.GetView(ViewerScope.Spectator);
        return (elapsed, session.ExportReplayDigest(), steps, finalView.Battle.Round, finalView.Battle.Outcome.ToString(), session.Status);
    }

    [Fact]
    public void Long_pve_duel_completes_deterministically_within_budget()
    {
        var first = RunLongPve(seed: 73);
        var second = RunLongPve(seed: 73);

        output.WriteLine(
            $"long PvE: steps={first.Steps} rounds={first.Rounds} elapsedMs={first.ElapsedMs} outcome={first.Outcome} status={first.Status}");

        Assert.Equal(AuthoritySessionStatus.Completed, first.Status);
        Assert.NotEqual("Ongoing", first.Outcome);
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.Steps, second.Steps);
        Assert.Equal(first.Rounds, second.Rounds);
        Assert.Equal(first.Digest, second.Digest);
        Assert.True(first.ElapsedMs < 20_000, $"long PvE exceeded budget: {first.ElapsedMs}ms");
        Assert.True(second.ElapsedMs < 20_000, $"long PvE exceeded budget: {second.ElapsedMs}ms");
    }
}
