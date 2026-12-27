using AtbDuel.Characters;

namespace AtbDuel.Host;

/// <summary>本地 Host 启动时准入的唯一内容包只读身份信息。</summary>
public sealed record HostContentMetaDto(
    string ContentVersion,
    string PackId,
    string Version,
    string ContentHash,
    int RoleCount,
    int ProducerCount,
    int WorkbenchCount,
    int OrderCount,
    int WeaponCount,
    int SkillCount);

/// <summary>
/// Host 内容启动准入入口。当前阶段只负责加载、校验并标识
/// Next ContentPackV2；刻意保持现有 3v3 固定阵容及其规则不变。
/// 不提供内嵌备用内容包：内容包缺失、格式错误或语义无效时，
/// Host 必须停止启动。
/// </summary>
public sealed class HostContentRuntime
{
    public const string ContentPathEnvironmentVariable = "ATBDUEL_CONTENT_PATH";
    private const string RelativeContentPath = "content/base.v2.json";

    private HostContentRuntime(ContentPackV2 document, string contentHash)
    {
        Document = document;
        ContentHash = contentHash;
    }

    public ContentPackV2 Document { get; }

    public string ContentHash { get; }

    public HostContentMetaDto ToMeta() => new(
        Document.ContentVersion,
        Document.PackId,
        Document.Version,
        ContentHash,
        Document.Roles.Count,
        ContentBalanceAnalyzer.DistinctProducers(Document.Pack).Count,
        ContentBalanceAnalyzer.DistinctWorkbenches(Document.Pack).Count,
        ContentBalanceAnalyzer.DistinctOrders(Document.Pack).Count,
        Document.Weapons.Count,
        Document.Skills.Count);

    /// <summary>
    /// 如果配置了显式环境路径，则优先使用；否则从
    /// 内容根目录（以及进程工作目录）逐级向上查找第一个 content/base.v2.json。
    /// </summary>
    public static string ResolvePath(string contentRoot, string? configuredPath = null)
    {
        configuredPath ??= Environment.GetEnvironmentVariable(ContentPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return Path.GetFullPath(configuredPath);
        }

        foreach (var start in new[] { contentRoot, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            for (var depth = 0; depth < 10 && directory is not null; depth++, directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new InvalidOperationException(
            $"Host content pack was not found. Expected next/{RelativeContentPath} above '{contentRoot}', " +
            $"or set {ContentPathEnvironmentVariable} to a validated ContentPackV2 file. No embedded fallback exists.");
    }

    public static HostContentRuntime Load(string contentRoot, string? configuredPath = null)
    {
        var path = ResolvePath(contentRoot, configuredPath);
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Host content pack could not be read at '{path}': {exception.Message}. No embedded fallback exists.",
                exception);
        }

        var parsed = ContentPackV2Codec.Parse(text);
        if (!parsed.Ok || parsed.Document is null)
        {
            var details = string.Join("; ", parsed.Errors.Select(error => $"{error.Code}@{error.Path}: {error.Message}"));
            throw new InvalidOperationException($"Host content pack is invalid at '{path}': {details}");
        }

        return new HostContentRuntime(parsed.Document, ContentPackV2Codec.ComputeHash(parsed.Document));
    }
}
