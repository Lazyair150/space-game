using System.Collections.ObjectModel;
using System.Text;
using AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Core.Solving.Model;

/// <summary>
/// 有界模型的标记：四个区各自的多重集（jar 类型 + 是否已操作）与散装液，
/// 加一个阶段号。阶段号只表示执行路线走到哪一步，不是世界状态。
/// </summary>
internal sealed class ModelState
{
    public const int Resource = 0;
    public const int Main = 1;
    public const int Secondary = 2;
    public const int Order = 3;
    public const int ZoneCount = 4;

    private readonly Dictionary<ModelJar, int>[] _jars;
    private readonly ReadOnlyDictionary<ModelJar, int>[] _jarsViews;
    private readonly Dictionary<LiquidMark, int>[] _liquids;
    private readonly LiquidMark[] _liquidTypes;

    // 物理占位：被其他执行锁定的 Jar 与预留的散装液仍占容量，但本执行不可调用。
    // 它们在规划过程中不变，因此不进入搜索键 Key()，只参与容量计算。
    private readonly int[] _blockedJars;
    private readonly Dictionary<LiquidMark, int>[] _blockedLiquids;

    public ModelState()
    {
        _jars = [new(), new(), new(), new()];
        _jarsViews = _jars.Select(static zone => new ReadOnlyDictionary<ModelJar, int>(zone)).ToArray();
        _liquids = [new(), new(), new(), new()];
        _liquidTypes = [LiquidMark.Empty, LiquidMark.Empty, LiquidMark.Empty, LiquidMark.Empty];
        _blockedJars = new int[ZoneCount];
        _blockedLiquids = [new(), new(), new(), new()];
    }

    private ModelState(ModelState other)
    {
        _jars = other._jars.Select(static zone => new Dictionary<ModelJar, int>(zone)).ToArray();
        _jarsViews = _jars.Select(static zone => new ReadOnlyDictionary<ModelJar, int>(zone)).ToArray();
        _liquids = other._liquids.Select(static zone => new Dictionary<LiquidMark, int>(zone)).ToArray();
        _liquidTypes = [.. other._liquidTypes];
        _blockedJars = [.. other._blockedJars];
        _blockedLiquids = other._blockedLiquids
            .Select(static zone => new Dictionary<LiquidMark, int>(zone)).ToArray();
        Phase = other.Phase;
    }

    public int Phase { get; private set; }

    public ModelState Clone() => new(this);

    public IReadOnlyDictionary<ModelJar, int> JarsOf(int zone) => _jarsViews[zone];

    public int CountOf(int zone, ModelJar jar) =>
        _jars[zone].TryGetValue(jar, out var count) ? count : 0;

    public int JarCountOf(int zone) => _jars[zone].Values.Sum();

    /// <summary>区内物理占用的 Jar 数：本执行可用的加上被其他执行锁定的。</summary>
    public int JarOccupancyOf(int zone) => JarCountOf(zone) + _blockedJars[zone];

    public void AddBlockedJar(int zone, int count)
    {
        if (count <= 0) return;
        _blockedJars[zone] += count;
    }

    /// <summary>区内物理占用的散装液总量：可用量加预留量。</summary>
    public int LiquidOccupancyOf(int zone) =>
        LiquidCountOf(zone) + _blockedLiquids[zone].Values.Sum();

    public int LiquidOccupancyOf(int zone, LiquidMark type) =>
        LiquidCountOf(zone, type) + _blockedLiquids[zone].GetValueOrDefault(type);

    public void AddBlockedLiquid(int zone, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (type == LiquidMark.Empty) throw new ArgumentException("预留液体不能是空液性。", nameof(type));
        _blockedLiquids[zone][type] = _blockedLiquids[zone].GetValueOrDefault(type) + count;
    }

    public LiquidMark LiquidTypeOf(int zone) => _liquids[zone].Count switch
    {
        0 => _liquidTypes[zone],
        1 => _liquids[zone].Keys.Single(),
        _ => LiquidMark.Empty
    };

    public void SetLiquidType(int zone, LiquidMark type)
    {
        if (type == LiquidMark.Empty && _liquids[zone].Count > 0)
            throw new ArgumentException("有库存时不能把工作台液性设为空。", nameof(type));
        _liquidTypes[zone] = type;
    }

    public int LiquidCountOf(int zone) => _liquids[zone].Values.Sum();

    public int LiquidCountOf(int zone, LiquidMark type) => _liquids[zone].GetValueOrDefault(type);

    public IReadOnlyDictionary<LiquidMark, int> LiquidsOf(int zone) =>
        new ReadOnlyDictionary<LiquidMark, int>(new Dictionary<LiquidMark, int>(_liquids[zone]));

    public void SetPhase(int phase)
    {
        if (phase < 0) throw new ArgumentOutOfRangeException(nameof(phase));
        Phase = phase;
    }

    public void AddJar(int zone, ModelJar jar, int count)
    {
        if (count <= 0) return;
        _jars[zone][jar] = CountOf(zone, jar) + count;
    }

    public void RemoveJar(int zone, ModelJar jar, int count)
    {
        if (count <= 0) return;

        var remaining = CountOf(zone, jar) - count;
        if (remaining < 0) throw new InvalidOperationException("模型状态中 jar 不足。");

        if (remaining == 0)
        {
            _jars[zone].Remove(jar);
        }
        else
        {
            _jars[zone][jar] = remaining;
        }
    }

    public void SetLiquid(int zone, LiquidMark type, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > 0 && type == LiquidMark.Empty) throw new ArgumentException("非零液体不能是空。", nameof(type));
        _liquids[zone].Clear();
        _liquidTypes[zone] = type;
        if (count > 0) _liquids[zone][type] = count;
    }

    public void SetLiquids(int zone, IReadOnlyDictionary<LiquidMark, int> stocks)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        if (stocks.Any(pair => pair.Key == LiquidMark.Empty || pair.Value < 0))
            throw new ArgumentException("液体库存必须使用非空液性且数量不能为负。", nameof(stocks));
        _liquids[zone].Clear();
        foreach (var (type, count) in stocks.Where(static pair => pair.Value > 0))
            _liquids[zone][type] = count;
        _liquidTypes[zone] = _liquids[zone].Count == 1 ? _liquids[zone].Keys.Single() : LiquidMark.Empty;
    }

    public void AddLiquid(int zone, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (type == LiquidMark.Empty) throw new ArgumentException("非零液体不能是空。", nameof(type));
        _liquids[zone][type] = _liquids[zone].GetValueOrDefault(type) + count;
    }

    public void RemoveLiquid(int zone, LiquidMark type, int count)
    {
        if (count <= 0) return;
        var current = _liquids[zone].GetValueOrDefault(type);
        if (current < count) throw new InvalidOperationException("模型状态中指定液体不足。");
        var remaining = current - count;
        if (remaining == 0) _liquids[zone].Remove(type);
        else _liquids[zone][type] = remaining;
    }

    public string Key()
    {
        var builder = new StringBuilder();
        builder.Append('p').Append(Phase);
        for (var zone = 0; zone < ZoneCount; zone++)
        {
            builder.Append('|').Append(zone).Append(':');
            var entries = _jars[zone]
                .Where(static pair => pair.Value > 0)
                .OrderBy(static pair => pair.Key.Type.TypeId.Value.ToString("D10"), StringComparer.Ordinal)
                .ThenBy(static pair => pair.Key.Type.Liquid)
                .ThenBy(static pair => pair.Key.Operated);
            foreach (var pair in entries)
            {
                builder.Append(pair.Key).Append('=').Append(pair.Value).Append(';');
            }

            builder.Append('D').Append(_liquidTypes[zone]).Append(';');
            foreach (var liquid in _liquids[zone].OrderBy(static pair => pair.Key))
                builder.Append('L').Append(liquid.Key).Append('=').Append(liquid.Value).Append(';');
        }

        return builder.ToString();
    }
}
