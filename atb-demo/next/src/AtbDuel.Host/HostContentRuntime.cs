using AtbDuel.Characters;

namespace AtbDuel.Host;

/// <summary>Read-only identity of the one content pack admitted to the local Host at startup.</summary>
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
/// Startup admission for Host content. This first slice only loads, validates and identifies
/// the next ContentPackV2; it deliberately leaves the existing 3v3 fixture and its rules unchanged.
/// There is no embedded fallback pack: a missing, malformed or semantically invalid pack prevents
/// the Host from starting.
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
    /// Resolve from an explicit environment path when supplied, otherwise walk up from the
    /// content root (and process directory) to the first content/base.v2.json.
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
