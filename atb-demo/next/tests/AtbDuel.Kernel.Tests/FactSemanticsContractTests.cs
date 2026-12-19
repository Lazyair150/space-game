using System.Reflection;
using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// G1 contract tests (ADR 18 / decision A, 15 §6.1): every kernel fact must carry its own
/// projection semantics — audience + kind + field sets — so the authority projector becomes a
/// generic distributor instead of a 20-case hardcoded switch. New facts declare semantics and
/// default to owner-private; the projector never needs a type-specific branch.
///
/// RED-BY-DESIGN: KernelEvent.Describe / FactDescription / FactAudience / FactFields do not
/// exist yet. Reflection keeps the suite COMPILING while assertions FAIL on the missing
/// contract, matching the G3 / V-line precedent. Implementation adds the kernel-only types and
/// these tests turn green. Projection behaviour equivalence is guarded by the existing
/// Authority ProjectionTests + full nine-assembly regression.
/// </summary>
public sealed class FactSemanticsContractTests
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Assembly KernelAsm = typeof(KernelEvent).Assembly;

    // A fact that declares no semantics at all: must fall back to the base default.
    private sealed record MinimalFact : KernelEvent;

    private static Type RequireType(string shortName, string why)
    {
        var t = KernelAsm.GetType("AtbDuel.Kernel." + shortName);
        Assert.True(t is not null, why);
        return t!;
    }

    private static MethodInfo DescribeMethod()
    {
        var m = typeof(KernelEvent).GetMethod("Describe", Flags);
        Assert.True(m is not null, "missing KernelEvent.Describe (G1 fact-semantics base)");
        return m!;
    }

    private static object Describe(KernelEvent fact) => DescribeMethod().Invoke(fact, null)!;

    private static object Prop(object obj, string name)
    {
        var p = obj.GetType().GetProperty(name, Flags);
        Assert.True(p is not null, $"missing projection-description property: {name}");
        return p!.GetValue(obj)!;
    }

    private static object? Field(object fields, string name)
    {
        var p = fields.GetType().GetProperty(name, Flags);
        Assert.True(p is not null, $"missing FactFields field: {name}");
        return p!.GetValue(fields);
    }

    // T-G1-1: Describe contract exists; representative facts return a description.
    [Fact]
    public void Every_fact_describes_its_own_projection()
    {
        var descType = RequireType("FactDescription", "missing FactDescription (G1)");
        var m = DescribeMethod();
        KernelEvent[] facts =
        [
            new RoundStarted(1, []),
            new TickAdvanced(2, []),
            new RandomResolved("pick", 2, 0, new UnitId(1)),
            new ReadySelected(new UnitId(1), [new UnitId(2)], false),
            new PendingCancelled(new UnitId(1), TimingChangeReason.PendingInvalidated),
            new ActionConsumed(new UnitId(1)),
            new ActionStepExecuted("prep.switch", ActionLockSlot.Prep, null),
            new ActionSkipped("prep.switch", ActionRejectCode.ReserveMissing),
            new DamageDealt(new UnitId(1), new UnitId(2), 4, 10, 6),
            new Healed(new UnitId(1), new UnitId(2), 2, 5, 7),
            new UnitDied(new UnitId(2)),
            new UnitsSwapped(new UnitId(1), new UnitId(2), 3, 4),
            new WeaponSwitched(new UnitId(1), new WeaponInstanceId(new UnitId(1), 0), new WeaponInstanceId(new UnitId(1), 1)),
            new WeaponConsumed(new UnitId(1), new WeaponInstanceId(new UnitId(1), 0), new WeaponInstanceId(new UnitId(1), 1)),
            new OrderActionResolved(new UnitId(1), 9, OrderActionOutcome.Delivered, 1, 1, 3, 2),
            new AssemblyChanged(new UnitId(1), 7, 1, 2, AssemblyChangeTrigger.ExternalCommand),
            new RoundEnded(1, 20),
            new UnitRemoved(new UnitId(2)),
            new UnitAdvanced(new UnitId(1), 3, 4),
            new GameEnded(KernelOutcome.Player0Win),
        ];
        foreach (var f in facts)
        {
            var d = m.Invoke(f, null);
            Assert.NotNull(d);
            Assert.True(descType.IsInstanceOfType(d), $"{f.GetType().Name} Describe must return FactDescription");
        }
    }

    // T-G1-2: a fact with no declared semantics defaults to owner-private.
    [Fact]
    public void Undeclared_fact_defaults_to_owner_private()
    {
        var d = Describe(new MinimalFact());
        Assert.Equal("Owner", Prop(d, "Audience").ToString());
    }

    // T-G1-3: visibility class is part of each fact's declaration.
    [Fact]
    public void Visibility_is_declared_by_each_fact()
    {
        Assert.Equal(
            "AuthorityOnly",
            Prop(Describe(new RandomResolved("pick", 2, 0, new UnitId(1))), "Audience").ToString());
        Assert.Equal("Public", Prop(Describe(new RoundStarted(1, [])), "Audience").ToString());
        Assert.Equal(
            "Owner",
            Prop(Describe(new AssemblyChanged(new UnitId(1), 7, 1, 2, AssemblyChangeTrigger.ExternalCommand)), "Audience").ToString());
        Assert.Equal(
            "Public",
            Prop(Describe(new WeaponSwitched(new UnitId(1), new WeaponInstanceId(new UnitId(1), 0), new WeaponInstanceId(new UnitId(1), 1))), "Audience").ToString());
    }

    // T-G1-4: the description is self-sufficient — a projector needs no type-specific branch.
    [Fact]
    public void Description_carries_all_projection_fields()
    {
        var d = Describe(new DamageDealt(new UnitId(1), new UnitId(2), 4, 10, 6));
        foreach (var name in new[] { "Kind", "Audience", "Owner", "Public", "OwnerExtra" })
        {
            Assert.NotNull(d.GetType().GetProperty(name, Flags));
        }

        RequireType("FactFields", "missing neutral FactFields");
    }

    // T-G1-5: owner-only extra fields are separate from the public field set.
    [Fact]
    public void Owner_extra_fields_are_separate_from_public()
    {
        var ws = Describe(new WeaponSwitched(
            new UnitId(1), new WeaponInstanceId(new UnitId(1), 0), new WeaponInstanceId(new UnitId(1), 1)));
        var wsPublic = Prop(ws, "Public");
        var wsExtra = Prop(ws, "OwnerExtra");
        Assert.NotNull(Field(wsPublic, "Weapon"));
        Assert.Null(Field(wsPublic, "OtherWeapon"));
        Assert.NotNull(Field(wsExtra, "OtherWeapon"));

        var ord = Describe(new OrderActionResolved(new UnitId(1), 9, OrderActionOutcome.Delivered, 1, 1, 3, 2));
        var ordPublic = Prop(ord, "Public");
        var ordExtra = Prop(ord, "OwnerExtra");
        Assert.Null(Field(ordPublic, "OrderId"));
        Assert.NotNull(Field(ordExtra, "OrderId"));
        Assert.NotNull(Field(ordExtra, "ActualCost"));
    }

    // T-G1-6: descriptions stay kernel-neutral — no Contracts type leaks into the kernel.
    [Fact]
    public void Description_stays_kernel_neutral()
    {
        var d = Describe(new RoundStarted(1, []));
        foreach (var p in d.GetType().GetProperties(Flags))
        {
            Assert.DoesNotContain("AtbDuel.Contracts", p.PropertyType.FullName ?? string.Empty);
        }

        var fieldsType = RequireType("FactFields", "missing FactFields");
        foreach (var p in fieldsType.GetProperties(Flags))
        {
            Assert.DoesNotContain("AtbDuel.Contracts", p.PropertyType.FullName ?? string.Empty);
        }
    }
}
