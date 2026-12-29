/// <summary>
/// 定位归档的 M0-M5 旧原型根目录（G1）。旧原型从 atb-demo 移到
/// archive/atb-prototype-m0-m5 后，黄金夹具仍以只读方式引用其
/// content/base/pack.json 与 Golden/base-duel.trace.txt。
/// </summary>
internal static class PrototypeArchiveLocator
{
    public static string FindPrototypeRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "archive", "atb-prototype-m0-m5");
            if (File.Exists(Path.Combine(candidate, "content", "base", "pack.json")) &&
                File.Exists(Path.Combine(candidate, "tests", "AtbDuel.Tests", "Golden", "base-duel.trace.txt")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Cannot locate archived prototype root from " + AppContext.BaseDirectory);
    }
}
