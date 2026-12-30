using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    private static List<RoleCoreDefinition> ReadLibraryRoles(
        JsonElement root,
        IReadOnlyList<ProducerModuleDefinition> producers,
        IReadOnlyList<WorkbenchModuleDefinition> workbenches,
        IReadOnlyList<OrderModuleDefinition> orders,
        List<ContentError> errors)
    {
        var result = new List<RoleCoreDefinition>();
        var array = ReadNonEmptyArray(root, "roles", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }
        var producerIndex = producers.GroupBy(p => p.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var workbenchIndex = workbenches.GroupBy(w => w.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var orderIndex = orders.GroupBy(o => o.DefinitionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.roles[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Role definition must be an object."));
                index++;
                continue;
            }
            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var persona = ReadString(item, "persona", path, errors);
            var maxHp = ReadInt(item, "maxHp", path, errors);
            var baseTick = ReadInt(item, "baseTick", path, errors);
            var physicalAttack = item.TryGetProperty("physicalAttack", out _)
                ? ReadInt(item, "physicalAttack", path, errors)
                : 0;
            var magicAttack = item.TryGetProperty("magicAttack", out _)
                ? ReadInt(item, "magicAttack", path, errors)
                : 0;
            var physicalArmor = item.TryGetProperty("physicalArmor", out _)
                ? ReadInt(item, "physicalArmor", path, errors)
                : 0;
            var magicArmor = item.TryGetProperty("magicArmor", out _)
                ? ReadInt(item, "magicArmor", path, errors)
                : 0;
            var channelResistance = item.TryGetProperty("channelResistanceBasisPoints", out _)
                ? ReadIntArray(item, "channelResistanceBasisPoints", path, errors)
                : null;
            var categories = ReadStringArray(item, "weaponCategories", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            JsonElement? worldElement = null;
            if (item.TryGetProperty("world", out var worldProperty) && worldProperty.ValueKind != JsonValueKind.Null)
            {
                if (worldProperty.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new ContentError("content.field.type", path + ".world", "Property 'world' must be an object."));
                }
                else
                {
                    worldElement = worldProperty;
                }
            }
            var hasWorld = worldElement is not null;
            var shape = worldElement is JsonElement worldShape ? ReadString(worldShape, "shape", path + ".world", errors) : null;
            var liquidText = worldElement is JsonElement worldLiquid ? ReadString(worldLiquid, "liquid", path + ".world", errors) : null;
            var liquid = worldElement is JsonElement worldLiquidParse
                ? ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".world.liquid", errors)
                : null;
            var capacity = worldElement is JsonElement worldCapacity ? ReadInt(worldCapacity, "resourceZoneInitialCapacity", path + ".world", errors) : null;
            var defsElement = ReadObject(item, "defaults", path, errors);
            if (defsElement is not JsonElement defs || id is null || name is null || persona is null || maxHp is null
                || baseTick is null || categories is null
                || (hasWorld && (shape is null || liquid is null || capacity is null))
                || skillSlotCapacity is null || skillSlotCapacity < 0)
            {
                index++;
                continue;
            }
            var defsPath = path + ".defaults";
            var producerIds = hasWorld || defs.TryGetProperty("producerIds", out _)
                ? ReadDefaultProducerIds(defs, defsPath, errors)
                : [];
            var workbenchId = hasWorld || defs.TryGetProperty("workbenchId", out _)
                ? ReadString(defs, "workbenchId", defsPath, errors)
                : string.Empty;
            var currentWeapon = ReadString(defs, "currentWeaponId", defsPath, errors);
            var reserveWeapon = ReadString(defs, "reserveWeaponId", defsPath, errors);
            var armorIds = defs.TryGetProperty("armorIds", out _)
                ? ReadStringArray(defs, "armorIds", defsPath, errors)
                : null;
            if (producerIds is null || workbenchId is null || currentWeapon is null || reserveWeapon is null
                || physicalAttack is null || magicAttack is null
                || physicalArmor is null || magicArmor is null
                || (item.TryGetProperty("channelResistanceBasisPoints", out _) && channelResistance is null))
            {
                index++;
                continue;
            }
            RoleWorldConstructDefinition? construct = null;
            if (hasWorld)
            {
                if (producerIds.Count == 0)
                {
                    errors.Add(new ContentError("role.default.producer.missing", defsPath + ".producerIds", "At least one default producer is required."));
                    index++;
                    continue;
                }
                if (!producerIndex.TryGetValue(producerIds[0], out var producer))
                {
                    errors.Add(new ContentError("role.default.producer.unknown", defsPath + ".producerIds[0]", $"Unknown producer '{producerIds[0]}'."));
                    index++;
                    continue;
                }
                if (!workbenchIndex.TryGetValue(workbenchId, out var workbench))
                {
                    errors.Add(new ContentError("role.default.workbench.unknown", defsPath + ".workbenchId", $"Unknown workbench '{workbenchId}'."));
                    index++;
                    continue;
                }
                // 角色字段是共享工作台模板的工厂规范形态；模板能力范围可能更宽。
                var liquidValue = liquid!.Value;
                var normalizedWorkbench = workbench with
                {
                    AcceptedLiquids = [liquidValue],
                    StoredLiquidType = liquidValue,
                    StoredLiquidCount = 0,
                };
                construct = new RoleWorldConstructDefinition(new ShapeId(shape!), liquidValue, capacity!.Value, producer, normalizedWorkbench);
            }
            var defaults = new RoleConstructDefaults(producerIds, workbenchId, currentWeapon, reserveWeapon, armorIds);
            result.Add(new RoleCoreDefinition(
                id, name, maxHp.Value, baseTick.Value, categories, construct, persona, defaults,
                skillSlotCapacity.Value, physicalAttack.Value, magicAttack.Value,
                physicalArmor.Value, magicArmor.Value, channelResistance));
            index++;
        }
        return result;
    }

    private static List<ArmorDefinition>? ReadArmorLibrary(JsonElement root, List<ContentError> errors)
    {
        if (!root.TryGetProperty("armorLibrary", out var array))
        {
            return null;
        }
        if (array.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", "$.armorLibrary", "Property 'armorLibrary' must be an array."));
            return null;
        }

        var result = new List<ArmorDefinition>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = $"$.armorLibrary[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Armor definition must be an object."));
                index++;
                continue;
            }
            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var physicalArmor = ReadInt(item, "physicalArmor", path, errors);
            var magicArmor = ReadInt(item, "magicArmor", path, errors);
            var note = ReadNullableString(item, "note", path, errors);
            List<ChannelResistance>? resistances = null;
            if (item.TryGetProperty("channelResistances", out var resArray))
            {
                if (resArray.ValueKind != JsonValueKind.Array)
                {
                    errors.Add(new ContentError("content.field.type", path + ".channelResistances", "Property 'channelResistances' must be an array."));
                }
                else
                {
                    resistances = [];
                    var rIndex = 0;
                    foreach (var entry in resArray.EnumerateArray())
                    {
                        var entryPath = $"{path}.channelResistances[{rIndex}]";
                        if (entry.ValueKind != JsonValueKind.Object)
                        {
                            errors.Add(new ContentError("content.field.type", entryPath, "Channel resistance must be an object."));
                            rIndex++;
                            continue;
                        }
                        var channelText = ReadString(entry, "channel", entryPath, errors);
                        var bonus = ReadInt(entry, "bonusBasisPoints", entryPath, errors);
                        var channel = ParseEnum<DamageChannel>(channelText, "armor.channel.invalid", entryPath + ".channel", errors);
                        if (channel is DamageChannel c && bonus is int b)
                        {
                            resistances.Add(new ChannelResistance(c, b));
                        }
                        rIndex++;
                    }
                }
            }
            if (id is not null && name is not null && physicalArmor is int pa && magicArmor is int ma)
            {
                result.Add(new ArmorDefinition(id, name, pa, ma, resistances, note));
            }
            index++;
        }
        return result;
    }

    private static List<RoleCoreDefinition> ReadRoles(JsonElement root, List<ContentError> errors)
    {
        var result = new List<RoleCoreDefinition>();
        var array = ReadNonEmptyArray(root, "roles", "$", "content.section.empty", errors);
        if (array is not JsonElement items)
        {
            return result;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var path = $"$.roles[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new ContentError("content.field.type", path, "Role definition must be an object."));
                index++;
                continue;
            }

            var id = ReadString(item, "id", path, errors);
            var name = ReadString(item, "name", path, errors);
            var persona = ReadString(item, "persona", path, errors);
            var maxHp = ReadInt(item, "maxHp", path, errors);
            var baseTick = ReadInt(item, "baseTick", path, errors);
            var physicalAttack = item.TryGetProperty("physicalAttack", out _)
                ? ReadInt(item, "physicalAttack", path, errors)
                : 0;
            var magicAttack = item.TryGetProperty("magicAttack", out _)
                ? ReadInt(item, "magicAttack", path, errors)
                : 0;
            var physicalArmor = item.TryGetProperty("physicalArmor", out _)
                ? ReadInt(item, "physicalArmor", path, errors)
                : 0;
            var magicArmor = item.TryGetProperty("magicArmor", out _)
                ? ReadInt(item, "magicArmor", path, errors)
                : 0;
            var channelResistance = item.TryGetProperty("channelResistanceBasisPoints", out _)
                ? ReadIntArray(item, "channelResistanceBasisPoints", path, errors)
                : null;
            var categories = ReadStringArray(item, "weaponCategories", path, errors);
            var skillSlotCapacity = item.TryGetProperty("skillSlotCapacity", out _)
                ? ReadInt(item, "skillSlotCapacity", path, errors)
                : 1;
            var world = ReadRoleWorld(item, path, errors);
            if (id is null || name is null || persona is null || maxHp is null || baseTick is null || categories is null
                || skillSlotCapacity is null || skillSlotCapacity < 0
                || physicalAttack is null || magicAttack is null
                || physicalArmor is null || magicArmor is null
                || (item.TryGetProperty("channelResistanceBasisPoints", out _) && channelResistance is null))
            {
                index++;
                continue;
            }

            result.Add(new RoleCoreDefinition(
                id, name, maxHp.Value, baseTick.Value, categories, world, persona,
                SkillSlotCapacity: skillSlotCapacity.Value,
                PhysicalAttack: physicalAttack.Value,
                MagicAttack: magicAttack.Value,
                PhysicalArmor: physicalArmor.Value,
                MagicArmor: magicArmor.Value,
                ChannelResistanceBasisPoints: channelResistance));
            index++;
        }

        return result;
    }

    private static RoleWorldConstructDefinition? ReadRoleWorld(JsonElement roleItem, string rolePath, List<ContentError> errors)
    {
        if (!roleItem.TryGetProperty("world", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            // 不包含世界对象是合法角色形态：该角色只是没有资源系统。
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ContentError("content.field.type", rolePath + ".world", "Property 'world' must be an object."));
            return null;
        }

        var world = value;
        var path = rolePath + ".world";
        var shape = ReadString(world, "shape", path, errors);
        var liquidText = ReadString(world, "liquid", path, errors);
        var liquid = ParseEnum<LiquidKind>(liquidText, "role.liquid.invalid", path + ".liquid", errors);
        var capacity = ReadInt(world, "resourceZoneInitialCapacity", path, errors);
        var producer = ReadProducerModule(world, path, errors);
        var workbench = ReadWorkbenchModule(world, path, errors);
        if (shape is null || capacity is null || (liquidText is not null && liquid is null)
            || producer is null || workbench is null)
        {
            return null;
        }

        return new RoleWorldConstructDefinition(
            new ShapeId(shape),
            liquid ?? LiquidKind.Empty,
            capacity.Value,
            producer,
            workbench);
    }
}
