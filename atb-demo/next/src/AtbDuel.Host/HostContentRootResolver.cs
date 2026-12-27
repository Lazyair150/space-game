namespace AtbDuel.Host;

/// <summary>
/// 解析 Host 内容根目录。以发布产物中的 wwwroot/index.html 为判据，
/// 不依赖 .csproj、源码目录结构或当前工作目录必须位于仓库内。
/// </summary>
internal static class HostContentRootResolver
{
    public static string Resolve(params string[] startDirectories)
    {
        ArgumentNullException.ThrowIfNull(startDirectories);

        foreach (var start in startDirectories)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            var directory = new DirectoryInfo(Path.GetFullPath(start));
            for (var depth = 0; depth < 12 && directory is not null; depth++, directory = directory.Parent)
            {
                var entryPage = Path.Combine(directory.FullName, "wwwroot", "index.html");
                if (File.Exists(entryPage))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException(
            "无法定位 ATB Host 内容根目录：从当前目录和程序集目录向上均未找到 wwwroot/index.html。");
    }
}
