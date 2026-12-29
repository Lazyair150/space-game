using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Host;

/// <summary>
/// 角色库存档案的持久化文档结构。只表达 schema，不包含库存规则或迁移行为。
/// </summary>
internal sealed record PersistedDocument(
    int SchemaVersion,
    List<PlayerOwnedCharacterProfile> Characters,
    List<PersistedCharacterSkillLibrary>? CharacterSkillLibraries = null,
    List<PersistedSeatSkillInventory>? SeatSkillInventories = null,
    List<PersistedCharacterComposition>? Compositions = null,
    List<PersistedSeatWeaponInventory>? SeatWeaponInventories = null,
    List<PersistedSeatArmorInventory>? SeatArmorInventories = null,
    // Schema 3 used a top-level skillInventories field before seatSkillInventories was introduced.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<PersistedSeatSkillInventory>? SkillInventories = null);

internal sealed record PersistedCharacterSkillLibrary(string CharacterInstanceId, List<SkillInstance> Instances);
internal sealed record PersistedSeatSkillInventory(PlayerSide Owner, List<SkillInstance> Instances);
internal sealed record PersistedCharacterComposition(string CharacterInstanceId, PreparationSlotSelection Selection);
internal sealed record PersistedWeaponInstance(
    string InstanceId,
    string DefinitionId,
    List<string?>? SkillSlotInstanceIds = null,
    WeaponInstanceProfile? Profile = null);
internal sealed record PersistedSeatWeaponInventory(PlayerSide Owner, List<PersistedWeaponInstance> Instances);
internal sealed record PersistedArmorInstance(string InstanceId, string DefinitionId, ArmorInstanceProfile? Profile = null);
internal sealed record PersistedSeatArmorInventory(PlayerSide Owner, List<PersistedArmorInstance> Instances);

/// <summary>
/// JSON 文件适配器：只负责档案字节的读写和原子替换。
/// Schema 兼容、数据校验和业务修复仍由 PlayerCharacterCollectionStore 执行。
/// </summary>
internal static class PlayerCharacterCollectionFileAdapter
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static PersistedDocument? Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return JsonSerializer.Deserialize<PersistedDocument>(File.ReadAllText(path), SerializerOptions);
    }

    public static void WriteAtomic(string path, PersistedDocument document, string? temporarySuffix = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(document);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = path + "." + (temporarySuffix ?? Guid.NewGuid().ToString("N")) + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(document, SerializerOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
