using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

/// <summary>
/// INS-04：新增内容字段必须自动进入结构等价判断，不再依赖逐字段手写比较。
/// </summary>
public sealed class ContentDefinitionFingerprintTests
{
    [Fact]
    public void Weapon_fingerprint_covers_collection_members_and_target_pattern_fields()
    {
        var content = LoadPack();
        var original = content.Weapons.First(weapon => weapon.Panel.Count > 0);
        var cloned = original with
        {
            DamagePanel = original.Panel.ToArray(),
            SegmentMultipliersBasisPoints = original.SegmentMultipliersBasisPoints?.ToArray(),
        };

        Assert.NotSame(original, cloned);
        Assert.True(ContentDefinitionFingerprint.StructurallyEqual(original, cloned));
        Assert.Equal(ContentDefinitionFingerprint.Of(original), ContentDefinitionFingerprint.Of(cloned));

        var changedTarget = cloned with { CenterAnchored = !cloned.CenterAnchored };
        var changedPanel = cloned with
        {
            DamagePanel = cloned.Panel.Select(component => component with { Amount = component.Amount + 1 }).ToArray(),
        };

        Assert.False(ContentDefinitionFingerprint.StructurallyEqual(original, changedTarget));
        Assert.False(ContentDefinitionFingerprint.StructurallyEqual(original, changedPanel));
    }

    [Fact]
    public void Armor_fingerprint_covers_resistance_collections()
    {
        var content = LoadPack();
        var original = content.ArmorLibrary.First(armor => armor.ChannelResistances is { Count: > 0 });
        var cloned = original with { ChannelResistances = original.ChannelResistances!.ToArray() };
        var changed = cloned with
        {
            ChannelResistances = cloned.ChannelResistances!
                .Select(resistance => resistance with { BonusBasisPoints = resistance.BonusBasisPoints + 1 }).ToArray(),
        };

        Assert.True(ContentDefinitionFingerprint.StructurallyEqual(original, cloned));
        Assert.False(ContentDefinitionFingerprint.StructurallyEqual(original, changed));
    }
    private static ContentPackV2 LoadPack()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "content", "base.v2.json"));
        var result = ContentPackV2Codec.Parse(File.ReadAllText(path));
        Assert.True(result.Ok, string.Join("; ", result.Errors.Select(e => e.Code + "@" + e.Path)));
        return result.Document!;
    }
}
