using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class RosterLoadoutTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    [InlineData(3, 3)]
    public void Any_seat_count_derives_identity_from_capacity_and_builds_one_independent_domain_per_unit(int n0, int n1)
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 99001UL);
        var p0 = ChooseRoster(pack, PlayerSide.Player0, n0, cells: 3);
        var p1 = n0 >= n1
            ? p0.Take(n1).Select(s => s with { Cell = s.Cell + 3 }).ToList()
            : ChooseRoster(pack, PlayerSide.Player1, n1, cells: 3);
        ApplyRoster(session, PlayerSide.Player0, p0);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplyRoster(session, PlayerSide.Player1, p1);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var revealed = session.GetCurrentView();
        Assert.Equal(PreparationStage.Revealed, revealed.Stage);
        Assert.Equal(Enumerable.Range(1, n0).ToArray(), revealed.RevealedSlots.Where(s => s.Seat == PlayerSide.Player0).Select(s => s.UnitId).Order().ToArray());
        Assert.Equal(Enumerable.Range(0, n1).Select(i => 4 + i).ToArray(), revealed.RevealedSlots.Where(s => s.Seat == PlayerSide.Player1).Select(s => s.UnitId).Order().ToArray());
        Assert.Equal(n0 + n1, revealed.RevealedSlots.Count);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        var spectator = authority.GetView(ViewerScope.Spectator);
        Assert.Equal(n0 + n1, spectator.Battle.Units.Count);
        Assert.Equal(Enumerable.Range(0, n0).Select(i => 1 + i).Order().ToArray(), authority.GetView(ViewerScope.Player0).OwnUnits!.Select(u => u.UnitId).Order().ToArray());
        Assert.Equal(Enumerable.Range(0, n1).Select(i => 4 + i).Order().ToArray(), authority.GetView(ViewerScope.Player1).OwnUnits!.Select(u => u.UnitId).Order().ToArray());

        var ownUnits = authority.GetView(ViewerScope.Player0).OwnUnits!.Concat(authority.GetView(ViewerScope.Player1).OwnUnits!).ToList();
        Assert.Equal(ownUnits.Count, ownUnits.Select(u => u.Domain.DomainId).Distinct().Count());
        Assert.Equal(ownUnits.Count, ownUnits.Select(u => (u.Domain.DomainId, u.Domain.Modules[0].ModuleId)).Distinct().Count());
        Assert.All(ownUnits, unit => Assert.Equal(4, unit.Domain.Modules.Count));
        Assert.All(authority.GetView(ViewerScope.Player0).OwnUnits!, unit => Assert.Contains(unit.Domain.Modules, m => m.Kind == ProjectedModuleKind.Producer));
        Assert.All(authority.GetView(ViewerScope.Player1).OwnUnits!, unit => Assert.Contains(unit.Domain.Modules, m => m.Kind == ProjectedModuleKind.Workbench));

        var begin = authority.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(authority, PlayerSide.Player0, IntentKind.BeginBattle, $"begin-{n0}-{n1}"));
        Assert.True(begin.Accepted, $"{begin.Reject}/{begin.ActionReject?.Code}");
        Assert.Equal(AuthoritySessionStatus.Active, authority.Status);
    }

    [Fact]
    public void CellsPerSide_alone_sets_roster_capacity_and_legacy_unitsPerSide_is_only_an_alias()
    {
        var pack = Pack.Value with { Ruleset = Pack.Value.Ruleset with { CellsPerSide = 4, UnitsPerSide = 2 } };
        var session = PreparationSession.Create(pack, 99002UL);
        var view = session.GetCurrentView();
        Assert.Equal(4, view.CellsPerSide);
        Assert.Equal(4, view.MaxUnitsPerSide);
        Assert.Equal(4, view.DraftSlots.Count);

        var p0 = ChooseRoster(pack, PlayerSide.Player0, 2, cells: 4);
        var p1 = ChooseRoster(pack, PlayerSide.Player1, 3, cells: 4);
        ApplyRoster(session, PlayerSide.Player0, p0);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplyRoster(session, PlayerSide.Player1, p1);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        Assert.Equal([1, 2], session.GetCurrentView().RevealedSlots.Where(s => s.Seat == PlayerSide.Player0).Select(s => s.UnitId).Order().ToArray());
        Assert.Equal([5, 6, 7], session.GetCurrentView().RevealedSlots.Where(s => s.Seat == PlayerSide.Player1).Select(s => s.UnitId).Order().ToArray());
        Assert.All(session.GetCurrentView().RevealedSlots.Where(s => s.Seat == PlayerSide.Player1), s => Assert.InRange(s.Cell, 5, 8));

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        Assert.Equal(5, authority.GetView(ViewerScope.Spectator).Battle.Units.Count);
        Assert.All(authority.GetView(ViewerScope.Player1).OwnUnits!, u => Assert.InRange(u.Domain.DomainId, 5, 7));
    }

    [Fact]
    public void Defaults_prefill_each_part_can_be_cleared_and_defaults_can_be_restored_atomically()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 99003UL);
        var role = pack.Roles.Single(r => r.Id == "c01");
        var valid = Slot(role, 1);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, valid).Accepted);
        var defaults = session.GetCurrentView().DraftSlots[0];
        Assert.Equal(2, defaults.Producers!.Count);
        Assert.Single(defaults.Workbenches!);
        Assert.Single(defaults.Orders!);
        Assert.Equal(role.Defaults!.ProducerIds, defaults.Producers!.Select(p => p.Definition.DefinitionId).ToArray());
        Assert.Equal(role.Defaults.WorkbenchId, defaults.Workbenches![0].Definition.DefinitionId);
        Assert.Equal(role.Defaults.OrderId, defaults.Orders![0].Definition.DefinitionId);

        var cleared = valid with { Producers = [], Workbenches = [], Orders = [] };
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, cleared).Accepted);
        var empty = session.GetCurrentView().DraftSlots[0];
        Assert.Empty(empty.Producers!);
        Assert.Empty(empty.Workbenches!);
        Assert.Empty(empty.Orders!);

        var restore = valid with { Producers = null, Workbenches = null, Orders = null };
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, restore).Accepted);
        var restored = session.GetCurrentView().DraftSlots[0];
        Assert.Equal(role.Defaults.ProducerIds, restored.Producers!.Select(p => p.Definition.DefinitionId).ToArray());
        Assert.Equal(role.Defaults.WorkbenchId, restored.Workbenches!.Single().Definition.DefinitionId);
        Assert.Equal(role.Defaults.OrderId, restored.Orders!.Single().Definition.DefinitionId);

        // Clear again and compile: the configured empty lists must remain empty (not fall back to defaults).
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, cleared).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        var p1Role = pack.Roles.Single(r => r.Id == "c02");
        // Use only slot 0 on P0 so the all-empty roster has exactly one unit; P1 is a normal default.
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplyRoster(session, PlayerSide.Player1, [Slot(p1Role, 4)]);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        var own0 = authority.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Empty(own0.Domain.Modules);
        Assert.NotEmpty(authority.GetView(ViewerScope.Player1).OwnUnits!.Single().Domain.Modules);
    }

    [Fact]
    public void Invalid_configured_loadouts_are_structured_rejections_with_zero_side_effects()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 99004UL);
        var role = pack.Roles.Single(r => r.Id == "c01");
        var valid = Slot(role, 1);
        var producer = pack.ProducerLibrary!.Single(p => p.DefinitionId == "prod.wood.jar.yin");
        var producer2 = pack.ProducerLibrary!.Single(p => p.DefinitionId == "prod.water.jar.yin");
        var workbench = pack.WorkbenchLibrary!.Single(w => w.DefinitionId == "wb.main.wood");
        var workbench2 = pack.WorkbenchLibrary!.Single(w => w.DefinitionId == "wb.main.fire");
        var order = pack.OrderLibrary!.Single(o => o.DefinitionId == "order.01");
        var order2 = pack.OrderLibrary!.Single(o => o.DefinitionId == "order.07");

        var producerA = new PreparationProducerSelection("p1", producer);
        var producerB = new PreparationProducerSelection("p2", producer2);
        var workbenchA = new PreparationWorkbenchSelection("w1", workbench);
        var workbenchB = new PreparationWorkbenchSelection("w2", workbench2);
        var orderA = new PreparationOrderSelection("o1", order);
        var orderB = new PreparationOrderSelection("o2", order2);

        var attempts = new (string Name, PreparationSlotSelection Selection)[]
        {
            ("producer duplicate key", valid with { Producers = [producerA, producerA with { Definition = producer2 }] }),
            ("producer duplicate template", valid with { Producers = [producerA, producerA with { Key = "p2", Definition = producerA.Definition with { IntervalTicks = 2 } }] }),
            ("producer wrong liquid", valid with { Producers = [producerA with { Definition = producer with { Liquid = LiquidKind.Yang } }] }),
            ("producer bad interval", valid with { Producers = [producerA with { Definition = producer with { IntervalTicks = 0 } }] }),
            ("producer missing shape", valid with { Producers = [producerA with { Definition = producer with { Shape = null } }] }),
            ("workbench duplicate key", valid with { Workbenches = [workbenchA, new PreparationWorkbenchSelection("w1", workbench2)] }),
            ("workbench duplicate template", valid with { Workbenches = [workbenchA, workbenchA with { Key = "w2", Definition = workbenchA.Definition with { Slot = WorkbenchSlot.Secondary } }] }),
            ("workbench duplicate slot", valid with { Workbenches = [workbenchA, workbenchB with { Definition = workbenchB.Definition with { Slot = WorkbenchSlot.Main } }] }),
            ("workbench unsupported shape", valid with { Workbenches = [workbenchA with { Definition = pack.WorkbenchLibrary!.Single(w => w.DefinitionId == "wb.main.earth") }] }),
            ("workbench zero capacity", valid with { Workbenches = [workbenchA with { Definition = workbench with { JarCapacity = 0 } }] }),
            ("order duplicate key", valid with { Orders = [orderA, new PreparationOrderSelection("o1", order2)] }),
            ("order duplicate template", valid with { Orders = [orderA, orderA with { Key = "o2", Definition = orderA.Definition with { Type = OrderType.B } }] }),
            ("order difficulty not derived", valid with { Orders = [orderA with { Definition = order with { Difficulty = order.Difficulty + 1 } }] }),
            ("order wrong requirement liquid", valid with { Orders = [orderA with { Definition = order with { Requirements = [new OrderRequirement(role.World.Shape, LiquidKind.Yang, 1)] } }] }),
            ("order unknown skill", valid with { Orders = [orderA with { Definition = order with { SkillId = "missing-skill" } }] }),
            ("order empty requirements", valid with { Orders = [orderA with { Definition = order with { Requirements = [] } }] }),
        };

        foreach (var (name, attempt) in attempts)
        {
            var result = session.SetSlot(PlayerSide.Player0, 0, 0, attempt);
            Assert.False(result.Accepted, name);
            Assert.Equal(PreparationRejectCode.InvalidLoadout, result.Reject);
            Assert.Equal(0, result.Revision);
            Assert.Equal(0, session.Revision);
            Assert.Null(session.GetCurrentView().DraftSlots[0].RoleId);
        }

        // Shared-skill configured orders are legal: order identity, not skill identity, is unique.
        var shared = valid with
        {
            Producers = [new PreparationProducerSelection("p1", producer)],
            Workbenches = [new PreparationWorkbenchSelection("w1", workbench)],
            Orders = [new PreparationOrderSelection("o1", order), new PreparationOrderSelection("o2", order2 with { Requirements = [new OrderRequirement(role.World.Shape, LiquidKind.Yin, 2)] })],
        };
        Assert.True(session.SetSlot(PlayerSide.Player0, 0, 0, shared).Accepted);
        Assert.Equal(2, session.GetCurrentView().DraftSlots[0].Orders!.Count);
    }

    [Fact]
    public void Configured_modules_compile_with_fixed_order_and_real_values_affect_runtime_and_shared_skill_delivery()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 99005UL);
        var role = pack.Roles.Single(r => r.Id == "c01");
        var producer = pack.ProducerLibrary!.Single(p => p.DefinitionId == "prod.fire.jar.yin") with
        {
            IntervalTicks = 1,
            AmountPerCycle = 3,
            BufferCapacity = 6,
            OutputKind = ProducerOutputKind.Jar,
            Shape = new ShapeId("fire"),
            Liquid = LiquidKind.Yin,
        };
        var paused = pack.ProducerLibrary!.Single(p => p.DefinitionId == "prod.wood.jar.yin");
        var wb = pack.WorkbenchLibrary!.Single(w => w.DefinitionId == "wb.main.wood") with
        {
            Slot = WorkbenchSlot.Secondary,
            JarCapacity = 4,
            LiquidCapacity = 4,
            MainShapes = [new ShapeId("wood"), new ShapeId("water")],
            ExtraShapes = [new ShapeId("earth")],
            StoredLiquidCount = 0,
        };
        var wbMain = pack.WorkbenchLibrary!.Single(w => w.DefinitionId == "wb.main.fire") with
        {
            Slot = WorkbenchSlot.Main,
            JarCapacity = 5,
            LiquidCapacity = 5,
            MainShapes = [new ShapeId("fire"), new ShapeId("metal")],
            ExtraShapes = [new ShapeId("wood")],
            StoredLiquidCount = 0,
        };
        var order1 = pack.OrderLibrary!.Single(o => o.DefinitionId == "order.01") with
        {
            Requirements = [new OrderRequirement(new ShapeId("fire"), LiquidKind.Yin, 2)],
            SkillId = "sk_axe",
            Difficulty = 5,
        };
        var order2 = pack.OrderLibrary!.Single(o => o.DefinitionId == "order.07") with
        {
            Requirements = [new OrderRequirement(new ShapeId("fire"), LiquidKind.Yin, 3)],
            SkillId = "sk_axe",
            Difficulty = 5,
        };
        var custom = new PreparationSlotSelection(
            role.Id, 3, role.Defaults!.CurrentWeaponId, role.Defaults.ReserveWeaponId,
            [new("p1", producer), new("p2", paused, Enabled: false)],
            [new("w1", wb), new("w2", wbMain)],
            [new("o1", order1), new("o2", order2)]);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, custom).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 3).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        var p1 = pack.Roles.Single(r => r.Id == "c02");
        ApplyRoster(session, PlayerSide.Player1, [Slot(p1, 4)]);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        var own = authority.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var modules = own.Domain.Modules;
        Assert.Equal(6, modules.Count);
        Assert.All(modules, m => Assert.True(m.Installed));
        Assert.Equal(5, modules.Count(m => m.Enabled));
        var producers = modules.Where(m => m.Kind == ProjectedModuleKind.Producer).OrderBy(m => m.DefinitionId, StringComparer.Ordinal).ToList();
        Assert.Equal(["prod.fire.jar.yin", "prod.wood.jar.yin"], producers.Select(m => m.DefinitionId).ToArray());
        Assert.True(producers[0].Enabled);
        Assert.False(producers[1].Enabled);
        var workbenches = modules.Where(m => m.Kind == ProjectedModuleKind.Workbench).ToList();
        Assert.Equal(["wb.main.fire", "wb.main.wood"], workbenches.Select(m => m.DefinitionId).Order(StringComparer.Ordinal).ToArray());
        var orders = modules.Where(m => m.Kind == ProjectedModuleKind.Order).ToList();
        Assert.Equal(["order.01", "order.07"], orders.Select(m => m.DefinitionId).Order(StringComparer.Ordinal).ToArray());
        Assert.All(orders, m => Assert.True(m.Enabled));

        AuthorityFixtures.Begin(authority, "configured-runtime");
        ReadoutProjection? readout = null;
        for (var step = 0; step < 100; step++)
        {
            var spectator = authority.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                var candidate = authority.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts.FirstOrDefault(r => r.Feasible);
                if (candidate is not null)
                {
                    readout = candidate;
                    break;
                }
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var pass = authority.SubmitIntent(seat, AuthorityFixtures.PlanIntent(authority, seat, [], id: $"cfg-pass-{step}"));
                Assert.True(pass.Accepted, $"{seat}: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                var advance = authority.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(authority, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"cfg-tick-{step}"));
                Assert.True(advance.Accepted, $"advance: {advance.Reject}");
            }
        }

        Assert.True(readout is not null,
            $"pending={authority.GetView(ViewerScope.Spectator).Battle.PendingUnitId}; "
            + $"round={authority.GetView(ViewerScope.Spectator).Battle.Round}; tick={authority.GetView(ViewerScope.Spectator).Battle.WorldTick}; "
            + "readouts=" + string.Join(",", authority.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Readouts.Select(r => $"{r.ModuleId}:{r.Feasible}:{r.ErrorCode}:{r.PlannerCost}:{r.TotalJars}"))
            + "; events=" + string.Join(" | ", authority.GetEventsAfter(ViewerScope.Spectator, 0).TakeLast(25).Select(e => $"{e.Kind}:{e.UnitId}:{e.TargetUnitId}:{e.Outcome}:{e.Amount}")));
        Assert.True(authority.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.JarCount > 0);
        Assert.NotNull(readout!.Skill);
        Assert.Equal("sk_axe", readout.Skill!.SkillId);
        var targetId = authority.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.Side == PlayerSide.Player1).UnitId;
        var hpBefore = authority.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == targetId).Hp;
        var submitted = authority.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(authority, PlayerSide.Player0,
            [
                new ActionPlanStep
                {
                    ActionId = "combat.order",
                    TargetUnitId = targetId,
                    OptionId = readout.ModuleId,
                    OptionVersion = readout.Token,
                },
            ], id: "cfg-deliver"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");
        var after = authority.GetView(ViewerScope.Spectator);
        Assert.Equal(hpBefore - 5, after.Battle.Units.Single(u => u.UnitId == targetId).Hp);
        var events = authority.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Single(events, e => e.Kind == ProjectedEventKind.OrderActionResolved && e.UnitId == 1 && e.Outcome == "Delivered");
        Assert.Single(events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1 && e.TargetUnitId == targetId && e.Amount == 5);
        // Delivering one order resolves only that action. The sibling order sharing sk_axe remains installed and enabled.
        var remainingOrders = authority.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.Modules.Where(m => m.Kind == ProjectedModuleKind.Order).ToList();
        Assert.Equal(2, remainingOrders.Count);
        Assert.All(remainingOrders, m => Assert.True(m.Enabled && m.Installed));
    }

    private static PreparationSlotSelection Slot(RoleCoreDefinition role, int cell)
        => new(role.Id, cell, role.Defaults!.CurrentWeaponId, role.Defaults.ReserveWeaponId);

    private static void ApplyRoster(PreparationSession session, PlayerSide seat, IReadOnlyList<PreparationSlotSelection> roster)
    {
        for (var i = 0; i < roster.Count; i++)
        {
            var result = session.SetSlot(seat, session.Revision, i, roster[i]);
            Assert.True(result.Accepted, $"slot {i}: {result.Reject}");
            Assert.Null(session.GetCurrentView().DraftSlots[i].Cell);
            var placed = session.SetPosition(seat, session.Revision, i, roster[i].Cell);
            Assert.True(placed.Accepted, $"formation slot {i}: {placed.Reject}");
        }
    }

    private static List<PreparationSlotSelection> ChooseRoster(ContentPackV2 pack, PlayerSide seat, int count, int cells)
    {
        var usedRoles = new HashSet<string>(StringComparer.Ordinal);
        var usedWeapons = new HashSet<string>(StringComparer.Ordinal);
        var roster = new List<PreparationSlotSelection>(count);
        var firstCell = seat == PlayerSide.Player0 ? 1 : cells + 1;
        for (var slot = 0; slot < count; slot++)
        {
            var chosen = pack.Roles
                .Where(role => !usedRoles.Contains(role.Id))
                .Select(role => new
                {
                    Role = role,
                    Weapons = pack.Weapons
                        .Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)
                                    && !usedWeapons.Contains(w.Id))
                        .Take(2)
                        .ToList(),
                })
                .FirstOrDefault(candidate => candidate.Weapons.Count == 2);
            Assert.NotNull(chosen);
            usedRoles.Add(chosen!.Role.Id);
            usedWeapons.Add(chosen.Weapons[0].Id);
            usedWeapons.Add(chosen.Weapons[1].Id);
            roster.Add(new PreparationSlotSelection(chosen.Role.Id, firstCell + slot, chosen.Weapons[0].Id, chosen.Weapons[1].Id));
        }

        return roster;
    }

    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => $"{e.Code} {e.Path}")));
                return parsed.Document!;
            }
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Could not locate next/content/base.v2.json from " + AppContext.BaseDirectory);
    }
}
