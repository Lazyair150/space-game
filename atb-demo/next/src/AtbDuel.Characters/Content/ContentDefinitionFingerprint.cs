using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtbDuel.Characters;

/// <summary>
/// 内容定义结构指纹与等价判断（INS-04）。内容定义多为含集合成员的 record，
/// 自动生成的相等性按集合引用比较；逐字段手写等价判断又容易在新字段加入时漏项。
/// 这里统一按稳定 JSON 结构序列化比较，任何新增字段自动纳入指纹，
/// 用于准备会话校验冻结内容副本与调用方定义是否一致。
/// </summary>
public static class ContentDefinitionFingerprint
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public static string Of<T>(T definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return JsonSerializer.Serialize(definition, Options);
    }

    public static bool StructurallyEqual<T>(T left, T right)
        => ReferenceEquals(left, right) || string.Equals(Of(left), Of(right), StringComparison.Ordinal);
}
