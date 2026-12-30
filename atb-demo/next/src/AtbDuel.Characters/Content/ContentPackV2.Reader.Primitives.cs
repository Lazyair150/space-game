using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AtbDuel.Characters;

public static partial class ContentPackV2Codec
{
    private static JsonElement? ReadObject(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an object."));
            return null;
        }

        return value;
    }

    private static JsonElement? ReadArray(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an array."));
            return null;
        }

        return value;
    }

    private static JsonElement? ReadNonEmptyArray(JsonElement obj, string name, string parentPath, string emptyCode, List<ContentError> errors)
    {
        var array = ReadArray(obj, name, parentPath, errors);
        if (array is not JsonElement value)
        {
            return null;
        }

        if (value.GetArrayLength() == 0)
        {
            errors.Add(new ContentError(emptyCode, $"{parentPath}.{name}", $"Section '{name}' must contain at least one definition."));
            return null;
        }

        return value;
    }

    private static string? ReadString(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a string."));
            return null;
        }

        return value.GetString() ?? string.Empty;
    }

    private static IReadOnlyList<string>? ReadDefaultProducerIds(JsonElement defs, string path, List<ContentError> errors)
    {
        if (defs.TryGetProperty("producerIds", out _))
        {
            var ids = ReadStringArray(defs, "producerIds", path, errors);
            var legacy = ReadNullableString(defs, "producerId", path, errors);
            if (ids is null)
            {
                return null;
            }
            if (legacy is not null && (ids.Length == 0 || !string.Equals(ids[0], legacy, StringComparison.Ordinal)))
            {
                errors.Add(new ContentError(
                    "role.default.producer.mismatch",
                    path + ".producerId",
                    "Legacy producerId must be omitted or match the first producerIds entry."));
                return null;
            }
            return ids;
        }

        // 2.6 之前的内容包只携带一个默认生产器；将其读取为单元素有序列表可保持旧内容包兼容。
        var producerId = ReadString(defs, "producerId", path, errors);
        return producerId is null ? null : [producerId];
    }

    private static string? ReadNullableString(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a string or null."));
            return null;
        }

        return value.GetString() ?? string.Empty;
    }

    private static int? ReadInt(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be an integer."));
            return null;
        }

        return parsed;
    }

    private static bool? ReadBool(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            errors.Add(new ContentError("content.field.missing", $"{parentPath}.{name}", $"Required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}", $"Property '{name}' must be a boolean."));
            return null;
        }

        return value.GetBoolean();
    }

    private static int? RequirePositive(JsonElement obj, string name, string parentPath, string code, List<ContentError> errors)
    {
        var value = ReadInt(obj, name, parentPath, errors);
        if (value is int parsed && parsed <= 0)
        {
            errors.Add(new ContentError(code, $"{parentPath}.{name}", $"Property '{name}' must be positive."));
            return null;
        }

        return value;
    }

    private static string[]? ReadStringArray(JsonElement obj, string name, string parentPath, List<ContentError> errors)
    {
        var array = ReadArray(obj, name, parentPath, errors);
        if (array is not JsonElement value)
        {
            return null;
        }

        var items = new List<string>();
        var index = 0;
        var ok = true;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                errors.Add(new ContentError("content.field.type", $"{parentPath}.{name}[{index}]", $"Items of '{name}' must be strings."));
                ok = false;
            }
            else
            {
                items.Add(item.GetString() ?? string.Empty);
            }

            index++;
        }

        return ok ? items.ToArray() : null;
    }

    private static TEnum? ParseEnum<TEnum>(string? text, string code, string path, List<ContentError> errors)
        where TEnum : struct, Enum
    {
        if (text is null)
        {
            return null;
        }

        if (!Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
        {
            errors.Add(new ContentError(code, path, $"Unsupported value '{text}'."));
            return null;
        }

        return parsed;
    }

    private static TEnum[]? ParseEnumArray<TEnum>(string[]? texts, string code, string path, List<ContentError> errors)
        where TEnum : struct, Enum
    {
        if (texts is null)
        {
            return null;
        }

        var result = new TEnum[texts.Length];
        var ok = true;
        for (var i = 0; i < texts.Length; i++)
        {
            var parsed = ParseEnum<TEnum>(texts[i], code, $"{path}[{i}]", errors);
            if (parsed is TEnum value)
            {
                result[i] = value;
            }
            else
            {
                ok = false;
            }
        }

        return ok ? result : null;
    }
}
