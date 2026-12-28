using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Pins the role-default resolution rule of the preparation loadout validator:
/// an unspecified selection inherits the role defaults, an explicitly empty
/// selection stays empty, absence stays legal, and the resolved set becomes part
/// of the saved composition.
/// </summary>
public sealed class PreparationLoadoutValidatorTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Unspecified_producers_inherit_the_role_default_producers()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-default-producers");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out var producers, out _),
            "An unspecified producer selection must resolve to the role defaults.");

        Assert.Equal(
            role.Defaults!.ProducerIds,
            producers.Select(producer => producer.Definition.DefinitionId));
        Assert.Equal(new[] { "p1", "p2" }, producers.Select(producer => producer.Key));
        Assert.All(producers, producer => Assert.True(producer.Enabled));
    }

    [Fact]
    public void Explicitly_empty_producers_stay_empty_and_are_accepted()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            Producers: [],
            CharacterInstanceId: "char-empty-producers");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out var producers, out _),
            "An explicitly empty producer selection is a legal absence.");

        Assert.Empty(producers);
    }

    [Fact]
    public void Unspecified_workbenches_inherit_the_role_default_workbench()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-default-workbenches");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out _, out var workbenches),
            "An unspecified workbench selection must resolve to the role default.");

        var workbench = Assert.Single(workbenches);
        Assert.Equal(role.Defaults!.WorkbenchId, workbench.Definition.DefinitionId);
        Assert.Equal("w1", workbench.Key);
        Assert.True(workbench.Enabled);
    }

    [Fact]
    public void Explicitly_empty_workbenches_stay_empty_and_are_accepted()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            Workbenches: [],
            CharacterInstanceId: "char-empty-workbenches");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out _, out var workbenches),
            "An explicitly empty workbench selection is a legal absence.");

        Assert.Empty(workbenches);
    }

    [Fact]
    public void A_role_without_a_resource_world_keeps_an_unspecified_selection_absent_and_legal()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c11");
        Assert.Null(role.World);
        Assert.Empty(role.Defaults!.ProducerIds);
        Assert.True(string.IsNullOrWhiteSpace(role.Defaults.WorkbenchId));

        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-worldless");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out var producers, out var workbenches),
            "A worldless role must accept an unspecified selection without modules.");

        Assert.Empty(producers);
        Assert.Empty(workbenches);
    }

    [Fact]
    public void Resolving_does_not_mutate_the_requested_selection()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-pure");

        Assert.True(
            PreparationLoadoutValidator.TryResolveLoadout(pack, role, selection, out _, out _));

        Assert.Null(selection.Producers);
        Assert.Null(selection.Workbenches);
    }

    [Fact]
    public void An_unresolvable_role_default_producer_rejects_the_save_even_for_an_explicit_selection()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var broken = role with
        {
            Defaults = role.Defaults! with { ProducerIds = ["prod.missing.default"] },
        };
        var selection = new PreparationSlotSelection(
            broken.Id,
            0,
            null,
            null,
            Producers: [],
            CharacterInstanceId: "char-broken-default");

        Assert.False(
            PreparationLoadoutValidator.TryResolveLoadout(pack, broken, selection, out _, out _),
            "A role default that cannot be resolved must reject the save.");
    }

    [Fact]
    public void Resolved_role_defaults_become_part_of_the_saved_composition()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 60601UL);
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            CharacterInstanceId: "char-inherited",
            ArmorIds: []);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);

        var saved = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal(
            role.Defaults!.ProducerIds,
            saved.Producers!.Select(producer => producer.Definition.DefinitionId));
        Assert.Equal(
            role.Defaults.WorkbenchId,
            Assert.Single(saved.Workbenches!).Definition.DefinitionId);
    }

    [Fact]
    public void Explicitly_empty_modules_do_not_leak_role_defaults_into_the_saved_composition()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 60602UL);
        var role = pack.Roles.First(candidate => candidate.Id == "c01");
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            null,
            null,
            Producers: [],
            Workbenches: [],
            CharacterInstanceId: "char-explicit-empty",
            ArmorIds: []);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);

        var saved = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Empty(saved.Producers!);
        Assert.Empty(saved.Workbenches!);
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
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(error => error.Code + ": " + error.Message)));
                return Assert.IsType<ContentPackV2>(parsed.Document);
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate content/base.v2.json from " + AppContext.BaseDirectory);
    }
}
