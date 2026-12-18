using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Runtime;

namespace AtbDuel.Web;

/// <summary>
/// Web 宿主唯一会话持有者：串行化所有 DuelSession 调用（DuelSession 自身不加锁），
/// 负责加载内容包、创建/替换对局与回放导入。浏览器只通过 Contracts DTO 与 HTTP 接口访问。
/// </summary>
public sealed class DuelHostService
{
    private static readonly JsonSerializerOptions ContentJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private readonly DuelContentPack _pack;
    private readonly string _contentHash;
    private DuelSession _session;
    private ulong _seed;

    public DuelHostService(IHostEnvironment environment, IConfiguration configuration)
    {
        var packPath = ResolveContentPath(environment, configuration);
        var json = File.ReadAllText(packPath);
        _pack = JsonSerializer.Deserialize<DuelContentPack>(json, ContentJsonOptions)
                ?? throw new InvalidOperationException($"内容包为空：{packPath}");
        _seed = GenerateSeed();
        if (!DuelSession.TryCreate(_pack, _seed, out var session, out var errors) || session is null)
        {
            throw new InvalidOperationException(
                "内容包无法创建对局：" +
                string.Join("; ", errors.Select(error => $"{error.Code}@{error.Path}: {error.Detail}")));
        }

        _session = session;
        _contentHash = _session.GetSnapshot(DuelSide.Player0).ContentHash;
    }

    public MetaResponse GetMeta()
    {
        lock (_gate)
        {
            return new MetaResponse(
                DuelApiVersion.Version,
                _pack.ContentVersion,
                _contentHash,
                _pack.Ruleset,
                _pack,
                new HostCapabilities(
                    HotSeat: true,
                    Preview: true,
                    TickHostDriven: true,
                    ReplayExport: true,
                    ReplayImport: true),
                _seed);
        }
    }

    public NewSessionResponse NewSession(ulong? requestedSeed)
    {
        lock (_gate)
        {
            var seed = requestedSeed ?? GenerateSeed();
            if (!DuelSession.TryCreate(_pack, seed, out var session, out var errors) || session is null)
            {
                throw new InvalidOperationException(
                    "无法创建新对局：" +
                    string.Join("; ", errors.Select(error => $"{error.Code}@{error.Path}: {error.Detail}")));
            }

            _session = session;
            _seed = seed;
            return new NewSessionResponse(seed);
        }
    }

    public DuelSnapshot GetSnapshot(DuelSide viewer)
    {
        lock (_gate)
        {
            return _session.GetSnapshot(viewer);
        }
    }

    public IReadOnlyList<DuelEvent> GetEvents(DuelSide viewer, long afterSequence)
    {
        lock (_gate)
        {
            return _session.GetEvents(viewer, afterSequence);
        }
    }

    public DuelCommandResult SubmitSetup(DuelSide side, DuelSetupSubmission submission)
    {
        lock (_gate)
        {
            return _session.SubmitSetup(side, submission);
        }
    }

    public DuelCommandResult BeginBattle()
    {
        lock (_gate)
        {
            return _session.BeginBattle();
        }
    }

    public DuelCommandResult AdvanceTick()
    {
        lock (_gate)
        {
            return _session.AdvanceTick();
        }
    }

    public DuelPreviewResult PreviewPlan(DuelSide side, DuelActionPlan plan)
    {
        lock (_gate)
        {
            return _session.PreviewPlan(side, plan);
        }
    }

    public DuelCommandResult SubmitPlan(DuelSide side, DuelActionPlan plan)
    {
        lock (_gate)
        {
            return _session.SubmitPlan(side, plan);
        }
    }

    public DuelReplay ExportReplay()
    {
        lock (_gate)
        {
            return _session.ExportReplay();
        }
    }

    public bool ImportReplay(DuelReplay replay, out IReadOnlyList<DuelError> errors)
    {
        lock (_gate)
        {
            if (!DuelSession.TryFromReplay(_pack, replay, out var session, out errors) || session is null)
                return false;

            _session = session;
            _seed = replay.Seed;
            return true;
        }
    }

    private static string ResolveContentPath(IHostEnvironment environment, IConfiguration configuration)
    {
        var configured = configuration["contentPath"] ?? Environment.GetEnvironmentVariable("ATBDUEL_CONTENT_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
                return Path.GetFullPath(configured);
            throw new FileNotFoundException($"配置的内容包不存在：{configured}");
        }

        var starts = new[]
        {
            environment.ContentRootPath,
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory(),
        };

        foreach (var start in starts)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "content", "base", "pack.json");
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        throw new FileNotFoundException("未能定位 content/base/pack.json。");
    }

    private static ulong GenerateSeed() => (ulong)RandomNumberGenerator.GetInt32(int.MaxValue);
}
