using System.Security.Cryptography;

namespace AtbDuel.Host;

internal sealed record HostAssetManifest(
    string IndexPath,
    string AppJsSha256,
    string StylesCssSha256)
{
    public static HostAssetManifest Load(string webRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webRoot);

        var indexPath = Path.Combine(webRoot, "index.html");
        var appJsPath = Path.Combine(webRoot, "app.js");
        var stylesCssPath = Path.Combine(webRoot, "styles.css");

        RequireFile(indexPath);
        RequireFile(appJsPath);
        RequireFile(stylesCssPath);
        ValidateEntryPage(indexPath);

        return new HostAssetManifest(
            indexPath,
            HashFile(appJsPath),
            HashFile(stylesCssPath));
    }

    private static void RequireFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Required Host asset is missing.", path);
        }
    }

    private static void ValidateEntryPage(string indexPath)
    {
        var html = File.ReadAllText(indexPath);
        if (!html.Contains("<script type=\"module\"", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Host entry page must load its browser application as a native ES module.");
        }

        foreach (var placeholder in new[] { "__ATBDUEL_APP_HASH__", "__ATBDUEL_CSS_HASH__" })
        {
            if (!html.Contains(placeholder, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Host entry page is missing the required asset placeholder '{placeholder}'.");
            }
        }
    }


    private static string HashFile(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}
