using System.Text.Json;

namespace JarSystem.V3.Web;

/// <summary>把自定义场景存成 presets/*.json，用于反复测试。</summary>
public sealed class PresetStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _directory;

    public PresetStore(IWebHostEnvironment environment)
        : this(Path.Combine(environment.ContentRootPath, "presets"))
    {
    }

    public PresetStore(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(_directory);
    }

    public IReadOnlyList<string> List() =>
        Directory.EnumerateFiles(_directory, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

    public void Save(string name, ScenarioDto scenario)
    {
        var path = PathFor(name);
        File.WriteAllText(path, JsonSerializer.Serialize(scenario, Options));
    }

    public ScenarioDto Load(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"预设不存在：{name}");
        }

        return JsonSerializer.Deserialize<ScenarioDto>(File.ReadAllText(path), Options)
               ?? throw new InvalidOperationException("预设文件格式无效。");
    }

    public void Delete(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(string name)
    {
        var safe = string.Concat(name.Trim().Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (safe.Length == 0)
        {
            throw new ArgumentException("预设名不能为空。");
        }

        return Path.Combine(_directory, safe + ".json");
    }
}
