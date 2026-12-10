using System.Security.Cryptography;
using System.Text;
using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>
/// Owns the immutable character/loadout choice for one run and its frozen fingerprint.
/// It does not own Workbench instances or World resources.
/// </summary>
internal sealed class CharacterLoadout
{
    public ElementKind InnateElementKind { get; private set; } = ElementKind.Fire;
    public V3Liquid ActiveLiquidSlotType { get; private set; } = V3Liquid.Yang;
    public string CharacterId { get; private set; } = "ranger-01";
    public IReadOnlyList<string> SkillSlotAssignments { get; private set; } =
        Array.AsReadOnly(new[] { "pulse" });
    public LoadoutSnapshot? Snapshot { get; private set; }
    public string? Fingerprint => Snapshot?.Fingerprint;
    public bool IsLaunched { get; private set; }

    public void Reset()
    {
        InnateElementKind = ElementKind.Fire;
        ActiveLiquidSlotType = V3Liquid.Yang;
        CharacterId = "ranger-01";
        SkillSlotAssignments = Array.AsReadOnly(new[] { "pulse" });
        Snapshot = null;
        IsLaunched = false;
    }

    public LoadoutSnapshot Freeze(
        CharacterDefinition character,
        string mainInstanceId,
        string mainPresetId,
        string secondaryInstanceId,
        string secondaryPresetId,
        int unlockedSkillSlots,
        IReadOnlyList<string> ownedSkillIds,
        IReadOnlyList<string> skillSlotAssignments)
    {
        ArgumentNullException.ThrowIfNull(character);
        CharacterId = character.Id;
        InnateElementKind = character.Element;
        ActiveLiquidSlotType = character.LiquidSlotType;
        SkillSlotAssignments = Array.AsReadOnly(skillSlotAssignments.ToArray());

        var jarShape = ElementJarMapping.ShapeFor(InnateElementKind);
        var canonical = string.Join("|", 1, CharacterId, mainInstanceId, mainPresetId,
            secondaryInstanceId, secondaryPresetId, ActiveLiquidSlotType, InnateElementKind,
            jarShape, CharacterResourceGenerator.ElementJarPeriodTicks,
            CharacterResourceGenerator.LiquidSlotPeriodTicks, unlockedSkillSlots,
            string.Join(",", ownedSkillIds), string.Join(",", SkillSlotAssignments));
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

        Snapshot = new LoadoutSnapshot(
            1, CharacterId, mainInstanceId, mainPresetId,
            secondaryInstanceId, secondaryPresetId, ActiveLiquidSlotType.ToString(),
            ElementJarMapping.DisplayName(InnateElementKind), jarShape,
            CharacterResourceGenerator.ElementJarPeriodTicks,
            CharacterResourceGenerator.LiquidSlotPeriodTicks,
            unlockedSkillSlots, ownedSkillIds, SkillSlotAssignments, fingerprint);
        return Snapshot;
    }

    public void MarkLaunched()
    {
        if (Snapshot is null)
            throw new InvalidOperationException("Loadout must be frozen before launch.");
        IsLaunched = true;
    }
}
