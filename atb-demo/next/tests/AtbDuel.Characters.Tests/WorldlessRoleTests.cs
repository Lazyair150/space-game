using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// I3 absence legality at the concept layer: a role may have no resource world construct at all,
/// and that absence is a legal shape that validates, round-trips and cannot be mistaken for a domain.
/// </summary>
public sealed class WorldlessRoleTests
{
    private static ContentPackV2 LoadPack()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "content", "base.v2.json"));
        var result = ContentPackV2Codec.Parse(File.ReadAllText(path));
        Assert.True(result.Ok, string.Join("; ", result.Errors.Select(e => e.Code + "@" + e.Path)));
        return result.Document!;
    }

    private static RoleCoreDefinition Worldless(RoleCoreDefinition role)
        => role with
        {
            World = null,
            Defaults = new RoleConstructDefaults(
                [],
                string.Empty,
                role.Defaults!.CurrentWeaponId,
                role.Defaults.ReserveWeaponId,
                role.Defaults.ArmorIds ?? []),
        };

    [Fact]
    public void Role_without_world_validates_cleanly_and_exposes_no_world_attributes()
    {
        var pack = LoadPack();
        var original = pack.Roles[0];
        var worldless = Worldless(original);

        Assert.Empty(ContentValidation.Validate(worldless, pack.Shapes));
        Assert.Null(worldless.World);
        Assert.Null(worldless.Shape);
        Assert.Null(worldless.Liquid);
        Assert.Null(worldless.ResourceZoneInitialCapacity);
    }

    [Fact]
    public void Role_without_world_roundtrips_through_the_content_codec()
    {
        var pack = LoadPack();
        var role = pack.Roles[0];
        var worldless = Worldless(role);
        var modified = pack with
        {
            Pack = pack.Pack with
            {
                Roles = pack.Roles.Select(item => item.Id == role.Id ? worldless : item).ToArray(),
            },
        };

        var parsed = ContentPackV2Codec.Parse(ContentPackV2Codec.Serialize(modified));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + "@" + e.Path + ":" + e.Message)));
        var restored = parsed.Document!.Roles.Single(item => item.Id == role.Id);
        Assert.Null(restored.World);
        Assert.Equal([], restored.Defaults!.ProducerIds);
        Assert.Equal(string.Empty, restored.Defaults.WorkbenchId);
        Assert.Equal(role.Defaults!.CurrentWeaponId, restored.Defaults.CurrentWeaponId);
        // Every other role keeps its resource world intact.
        Assert.All(parsed.Document.Roles.Where(item => item.Id != role.Id), item =>
        {
            var original = pack.Roles.Single(candidate => candidate.Id == item.Id);
            Assert.Equal(original.World is not null, item.World is not null);
        });
    }

    [Fact]
    public void Role_without_world_cannot_own_a_character_domain()
    {
        var pack = LoadPack();
        var worldless = Worldless(pack.Roles[0]);

        var error = Assert.Throws<InvalidOperationException>(() =>
            CharacterDomainSetup.ForRole(new CharacterDomainId(1), worldless, ShapeCatalog.Default));
        Assert.Contains("no resource world construct", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Character_individual_can_exist_without_a_resource_system()
    {
        var pack = LoadPack();
        var worldless = Worldless(pack.Roles[0]);
        var role = new RoleInstance(
            new RoleInstanceId("char-worldless"),
            worldless,
            resourceSystem: null,
            currentWeapon: null,
            reserveWeapon: null,
            new SkillInstallationRegistry());

        Assert.Null(role.ResourceSystem);
        Assert.Equal(worldless.SkillSlotCapacity, role.Skills.Capacity);
        Assert.Null(role.CurrentWeapon);
        Assert.Null(role.ReserveWeapon);
    }
}
