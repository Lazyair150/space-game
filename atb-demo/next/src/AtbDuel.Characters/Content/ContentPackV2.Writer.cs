using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    public static string Serialize(ContentPackV2 document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
               {
                   Indented = true,
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            writer.WriteString("contentVersion", document.ContentVersion);
            writer.WriteString("packId", document.PackId);
            writer.WriteString("version", document.Version);

            writer.WritePropertyName("weaponCategories");
            writer.WriteStartArray();
            foreach (var category in document.WeaponCategories.OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", category.Id);
                writer.WriteString("name", category.Name);
                if (category.Note is not null)
                {
                    writer.WriteString("note", category.Note);
                }
                if (category.DefaultHitCount is int defaultHitCount)
                    writer.WriteNumber("defaultHitCount", defaultHitCount);
                if (category.DefaultSegmentMultipliersBasisPoints is { } defaultMultipliers)
                {
                    writer.WritePropertyName("defaultSegmentMultipliersBasisPoints");
                    writer.WriteStartArray();
                    foreach (var multiplier in defaultMultipliers) writer.WriteNumberValue(multiplier);
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (document.AttackAttributeGrades.Count > 0)
            {
                writer.WritePropertyName("attackAttributeGrades");
                writer.WriteStartArray();
                foreach (var mapping in document.AttackAttributeGrades.OrderBy(item => item.Grade))
                {
                    writer.WriteStartObject();
                    writer.WriteString("grade", mapping.Grade.ToString());
                    writer.WriteNumber("attributeCoefficientBasisPoints", mapping.AttributeCoefficientBasisPoints);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            writer.WritePropertyName("weapons");
            writer.WriteStartArray();
            foreach (var weapon in document.Weapons.OrderBy(w => w.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", weapon.Id);
                writer.WriteString("name", weapon.Name);
                writer.WriteString("category", weapon.Category);
                if (!weapon.HitCountInheritedFromCategory)
                    writer.WriteNumber("hitCount", weapon.HitCount);
                writer.WriteNumber("range", weapon.Range);
                writer.WriteString("targetMode", weapon.TargetMode.ToString());
                if (weapon.PatternWidth != 1)
                    writer.WriteNumber("patternWidth", weapon.PatternWidth);
                if (weapon.Affected is { } weaponAffected)
                    writer.WriteString("affected", weaponAffected.ToString());
                if (!weapon.RequiresOccupant)
                    writer.WriteBoolean("requiresOccupant", false);
                if (weapon.CenterAnchored)
                    writer.WriteBoolean("centerAnchored", true);
                if (weapon.Blocker is { } weaponBlocker)
                    writer.WriteString("blocker", weaponBlocker.ToString());
                else if (!weapon.CenterAnchored || !weapon.CanSelectTargetsBehindUnits)
                    writer.WriteBoolean("canSelectTargetsBehindUnits", false);
                writer.WriteNumber("tickModifier", weapon.TickModifier);
                writer.WriteString("attackKind", weapon.AttackKind.ToString());
                if (weapon.AttributeGrade is AttackAttributeGrade weaponGrade)
                    writer.WriteString("attributeGrade", weaponGrade.ToString());
                else
                {
                    writer.WriteNumber("physicalCoefficientBasisPoints", weapon.PhysicalCoefficientBasisPoints);
                    writer.WriteNumber("magicCoefficientBasisPoints", weapon.MagicCoefficientBasisPoints);
                }
                writer.WritePropertyName("damagePanel");
                writer.WriteStartArray();
                foreach (var component in weapon.Panel)
                {
                    writer.WriteStartObject();
                    writer.WriteString("channel", component.Channel.ToString());
                    writer.WriteNumber("amount", component.Amount);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                if (!weapon.SegmentMultipliersInheritedFromCategory
                    && weapon.SegmentMultipliersBasisPoints is not null)
                {
                    writer.WritePropertyName("segmentMultipliersBasisPoints");
                    writer.WriteStartArray();
                    foreach (var multiplier in weapon.SegmentMultipliersBasisPoints)
                    {
                        writer.WriteNumberValue(multiplier);
                    }
                    writer.WriteEndArray();
                }
                if (weapon.Note is not null)
                {
                    writer.WriteString("note", weapon.Note);
                }
                writer.WriteNumber("skillSlotCapacity", weapon.SkillSlotCapacity);

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("skills");
            writer.WriteStartArray();
            foreach (var skill in document.Skills.OrderBy(s => s.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", skill.Id);
                writer.WriteString("name", skill.Name);
                writer.WriteString("category", skill.Category);
                writer.WriteString("kind", skill.Kind.ToString());
                if (skill.Note is not null)
                {
                    writer.WriteString("note", skill.Note);
                }
                if (skill.PowerTiers is not null)
                {
                    writer.WritePropertyName("powerTiers");
                    writer.WriteStartArray();
                    foreach (var tier in skill.PowerTiers.OrderBy(t => t.Level))
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("level", tier.Level);
                        writer.WriteNumber("minimumTotalJars", tier.MinimumTotalJars);
                        writer.WriteNumber("value", tier.Value);
                        writer.WriteNumber("maxTargets", tier.MaxTargets);
                        writer.WriteNumber("range", tier.Range);
                        writer.WriteString("effect", tier.Effect.ToString());
                        if (tier.Affected is null)
                            writer.WriteString("targetSide", tier.TargetSide.ToString());
                        writer.WriteString("targetMode", tier.TargetMode.ToString());
                        if (tier.PatternWidth != 1)
                            writer.WriteNumber("patternWidth", tier.PatternWidth);
                        if (tier.Affected is { } tierAffected)
                            writer.WriteString("affected", tierAffected.ToString());
                        if (!tier.RequiresOccupant)
                            writer.WriteBoolean("requiresOccupant", false);
                        if (tier.CenterAnchored)
                            writer.WriteBoolean("centerAnchored", true);
                        writer.WriteBoolean("allowSelf", tier.AllowSelf);
                        if (tier.Blocker is { } tierBlocker)
                            writer.WriteString("blocker", tierBlocker.ToString());
                        else if (!tier.CenterAnchored || !tier.CanSelectTargetsBehindUnits)
                            writer.WriteBoolean("canSelectTargetsBehindUnits", false);
                        if (tier.AttackKind is SkillAttackKind attackKind)
                            writer.WriteString("attackKind", attackKind.ToString());
                        if (tier.AttributeGrade is AttackAttributeGrade skillGrade)
                            writer.WriteString("attributeGrade", skillGrade.ToString());
                        else if (tier.AttributeCoefficientBasisPoints != 0)
                            writer.WriteNumber("attributeCoefficientBasisPoints", tier.AttributeCoefficientBasisPoints);
                        if (tier.HitCount != 1)
                            writer.WriteNumber("hitCount", tier.HitCount);
                        if (tier.SegmentMultipliersBasisPoints is { } segmentMultipliers)
                        {
                            writer.WritePropertyName("segmentMultipliersBasisPoints");
                            writer.WriteStartArray();
                            foreach (var multiplier in segmentMultipliers) writer.WriteNumberValue(multiplier);
                            writer.WriteEndArray();
                        }
                        writer.WritePropertyName("effects");
                        writer.WriteStartArray();
                        foreach (var component in tier.EffectiveEffects)
                        {
                            writer.WriteStartObject();
                            if (component.Channel is DamageChannel channel)
                            {
                                writer.WriteString("channel", channel.ToString());
                            }
                            else
                            {
                                writer.WriteNull("channel");
                            }
                            writer.WriteNumber("amount", component.Amount);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                if (skill.ExclusiveRoleIds is not null)
                {
                    WriteStringArray(writer, "exclusiveRoleIds", skill.ExclusiveRoleIds);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("shapeCatalog");
            writer.WriteStartObject();
            writer.WriteNumber("version", document.Shapes.Version);
            writer.WritePropertyName("shapes");
            writer.WriteStartArray();
            foreach (var shape in document.Shapes.Shapes)
            {
                writer.WriteStartObject();
                writer.WriteString("id", shape.Id.Value);
                writer.WriteString("name", shape.Name);
                writer.WriteString("symbol", shape.Symbol);
                writer.WriteString("color", shape.Color);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WritePropertyName("ruleset");
            writer.WriteStartObject();
            writer.WriteNumber("cellsPerSide", document.Ruleset.CellsPerSide);
            if (document.Pack.ProducerLibrary is null)
            {
            writer.WriteNumber("unitsPerSide", document.Ruleset.CellsPerSide);
            }
            writer.WriteNumber("weaponsPerUnit", document.Ruleset.WeaponsPerUnit);
            writer.WriteNumber("orderSchedulerBudget", document.Ruleset.OrderSchedulerBudget);
            writer.WriteEndObject();

            if (document.Pack.ProducerLibrary is not null && document.Pack.WorkbenchLibrary is not null
                && document.Pack.OrderLibrary is not null)
            {
                writer.WritePropertyName("producers");
                writer.WriteStartArray();
                foreach (var producer in document.ProducerLibrary.OrderBy(p => p.DefinitionId, StringComparer.Ordinal))
                {
                    WriteProducerModule(writer, producer);
                }
                writer.WriteEndArray();
                writer.WritePropertyName("workbenches");
                writer.WriteStartArray();
                foreach (var workbench in document.WorkbenchLibrary.OrderBy(w => w.DefinitionId, StringComparer.Ordinal))
                {
                    WriteWorkbenchModule(writer, workbench);
                }
                writer.WriteEndArray();
                writer.WritePropertyName("orders");
                writer.WriteStartArray();
                foreach (var order in document.OrderLibrary.OrderBy(o => o.DefinitionId, StringComparer.Ordinal))
                {
                    WriteOrderModule(writer, order);
                }
                writer.WriteEndArray();
            }

            if (document.Pack.ArmorLibrary is not null)
            {
                writer.WritePropertyName("armorLibrary");
                writer.WriteStartArray();
                foreach (var armor in document.ArmorLibrary.OrderBy(a => a.Id, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", armor.Id);
                    writer.WriteString("name", armor.Name);
                    writer.WriteNumber("physicalArmor", armor.PhysicalArmor);
                    writer.WriteNumber("magicArmor", armor.MagicArmor);
                    if (armor.ChannelResistances is not null)
                    {
                        writer.WritePropertyName("channelResistances");
                        writer.WriteStartArray();
                        foreach (var entry in armor.ChannelResistances.OrderBy(r => r.Channel))
                        {
                            writer.WriteStartObject();
                            writer.WriteString("channel", entry.Channel.ToString());
                            writer.WriteNumber("bonusBasisPoints", entry.BonusBasisPoints);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    if (armor.Note is not null)
                    {
                        writer.WriteString("note", armor.Note);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            writer.WritePropertyName("roles");
            writer.WriteStartArray();
            foreach (var role in document.Roles.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", role.Id);
                writer.WriteString("name", role.Name);
                writer.WriteString("persona", role.Persona);
                writer.WriteNumber("maxHp", role.MaxHp);
                writer.WriteNumber("baseTick", role.BaseTick);
                writer.WriteNumber("physicalAttack", role.PhysicalAttack);
                writer.WriteNumber("magicAttack", role.MagicAttack);
                if (role.PhysicalArmor != 0) writer.WriteNumber("physicalArmor", role.PhysicalArmor);
                if (role.MagicArmor != 0) writer.WriteNumber("magicArmor", role.MagicArmor);
                if (role.ChannelResistanceBasisPoints is { } roleResistance)
                {
                    writer.WritePropertyName("channelResistanceBasisPoints");
                    writer.WriteStartArray();
                    foreach (var value in roleResistance) writer.WriteNumberValue(value);
                    writer.WriteEndArray();
                }
                writer.WritePropertyName("weaponCategories");
                writer.WriteStartArray();
                foreach (var category in role.WeaponCategories)
                {
                    writer.WriteStringValue(category);
                }

                writer.WriteEndArray();
                writer.WriteNumber("skillSlotCapacity", role.SkillSlotCapacity);
                if (role.World is { } roleWorld)
                {
                    writer.WritePropertyName("world");
                    if (document.Pack.ProducerLibrary is not null)
                    {
                        WriteRoleIntrinsic(writer, roleWorld);
                    }
                    else
                    {
                        WriteRoleWorld(writer, roleWorld);
                    }
                }

                if (role.Defaults is not null && document.Pack.ProducerLibrary is not null)
                {
                    writer.WritePropertyName("defaults");
                    writer.WriteStartObject();
                    writer.WritePropertyName("producerIds");
                    writer.WriteStartArray();
                    foreach (var producerId in role.Defaults.ProducerIds)
                    {
                        writer.WriteStringValue(producerId);
                    }
                    writer.WriteEndArray();
                    writer.WriteString("workbenchId", role.Defaults.WorkbenchId);
                    writer.WriteString("currentWeaponId", role.Defaults.CurrentWeaponId);
                    writer.WriteString("reserveWeaponId", role.Defaults.ReserveWeaponId);
                    if (role.Defaults.ArmorIds is not null)
                    {
                        WriteStringArray(writer, "armorIds", role.Defaults.ArmorIds);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteRoleWorld(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteStartObject();
        WriteRoleIntrinsicFields(writer, world);
        writer.WritePropertyName("producer");
        WriteProducerModule(writer, world.Producer);
        writer.WritePropertyName("workbench");
        WriteWorkbenchModule(writer, world.Workbench);
        writer.WriteEndObject();
    }

    private static void WriteRoleIntrinsic(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteStartObject();
        WriteRoleIntrinsicFields(writer, world);
        writer.WriteEndObject();
    }

    private static void WriteRoleIntrinsicFields(Utf8JsonWriter writer, RoleWorldConstructDefinition world)
    {
        writer.WriteString("shape", world.Shape.Value);
        writer.WriteString("liquid", world.Liquid.ToString());
        writer.WriteNumber("resourceZoneInitialCapacity", world.ResourceZoneInitialCapacity);
    }

    private static void WriteProducerModule(Utf8JsonWriter writer, ProducerModuleDefinition producer)
    {
        writer.WriteStartObject();
        writer.WriteString("definitionId", producer.DefinitionId);
        writer.WriteNumber("intervalTicks", producer.IntervalTicks);
        writer.WriteString("outputKind", producer.OutputKind.ToString());
        writer.WriteNumber("amountPerCycle", producer.AmountPerCycle);
        writer.WriteNumber("bufferCapacity", producer.BufferCapacity);
        if (producer.Shape is ShapeId shape)
        {
            writer.WriteString("shape", shape.Value);
        }
        else
        {
            writer.WriteNull("shape");
        }

        writer.WriteString("liquid", producer.Liquid.ToString());
        writer.WriteEndObject();
    }

    private static void WriteWorkbenchModule(Utf8JsonWriter writer, WorkbenchModuleDefinition workbench)
    {
        writer.WriteStartObject();
        writer.WriteString("definitionId", workbench.DefinitionId);
        writer.WriteString("slot", workbench.Slot.ToString());
        writer.WriteNumber("jarCapacity", workbench.JarCapacity);
        writer.WriteNumber("liquidCapacity", workbench.LiquidCapacity);
        WriteStringArray(writer, "mainShapes", workbench.MainShapes.Select(s => s.Value));
        WriteStringArray(writer, "extraShapes", workbench.ExtraShapes.Select(s => s.Value));
        WriteStringArray(writer, "acceptedLiquids", workbench.AcceptedLiquids.Select(l => l.ToString()));
        writer.WriteString("storedLiquidType", workbench.StoredLiquidType.ToString());
        writer.WriteNumber("storedLiquidCount", workbench.StoredLiquidCount);
        writer.WriteEndObject();
    }

    private static void WriteOrderModule(Utf8JsonWriter writer, OrderModuleDefinition order)
    {
        writer.WriteStartObject();
        writer.WriteString("definitionId", order.DefinitionId);
        writer.WriteString("type", order.Type.ToString());
        writer.WritePropertyName("requirements");
        writer.WriteStartArray();
        foreach (var requirement in order.Requirements
                     .OrderBy(r => r.Shape.Value, StringComparer.Ordinal)
                     .ThenBy(r => r.Liquid))
        {
            writer.WriteStartObject();
            writer.WriteString("shape", requirement.Shape.Value);
            writer.WriteString("liquid", requirement.Liquid.ToString());
            writer.WriteNumber("count", requirement.Count);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

}
