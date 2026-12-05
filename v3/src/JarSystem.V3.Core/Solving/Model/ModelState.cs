using System.Collections.ObjectModel;
using System.Text;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving.Model;

/// <summary>
/// 有界模型的标记：四个区各自的多重集（jar 类型 + 是否已操作）与散装液，
/// 加一个阶段号。阶段号只表示执行路线走到哪一步，不是世界状态。
/// </summary>
public sealed class ModelState
{
    public const int Resource = 0;
    public const int Main = 1;
    public const int Secondary = 2;
    public const int Order = 3;
    public const int ZoneCount = 4;

    private readonly Dictionary<ModelJar, int>[] _jars;
    private readonly ReadOnlyDictionary<ModelJar, int>[] _jarsViews;
    private readonly LiquidMark[] _liquidTypes;
    private readonly int[] _liquidCounts;

    public ModelState()
    {
        _jars = [new(), new(), new(), new()];
        _jarsViews = _jars.Select(static zone => new ReadOnlyDictionary<ModelJar, int>(zone)).ToArray();
        _liquidTypes = [LiquidMark.Empty, LiquidMark.Empty, LiquidMark.Empty, LiquidMark.Empty];
        _liquidCounts = [0, 0, 0, 0];
    }

    private ModelState(ModelState other)
    {
        _jars = other._jars.Select(static zone => new Dictionary<ModelJar, int>(zone)).ToArray();
        _jarsViews = _jars.Select(static zone => new ReadOnlyDictionary<ModelJar, int>(zone)).ToArray();
        _liquidTypes = [.. other._liquidTypes];
        _liquidCounts = [.. other._liquidCounts];
        Phase = other.Phase;
    }

    public int Phase { get; private set; }

    public ModelState Clone() => new(this);

    public IReadOnlyDictionary<ModelJar, int> JarsOf(int zone) => _jarsViews[zone];

    public int CountOf(int zone, ModelJar jar) =>
        _jars[zone].TryGetValue(jar, out var count) ? count : 0;

    public int JarCountOf(int zone) => _jars[zone].Values.Sum();

    public LiquidMark LiquidTypeOf(int zone) => _liquidTypes[zone];

    public int LiquidCountOf(int zone) => _liquidCounts[zone];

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

        _liquidTypes[zone] = type;
        _liquidCounts[zone] = count;
    }

    public void AddLiquid(int zone, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (_liquidCounts[zone] > 0 && _liquidTypes[zone] != type)
        {
            throw new InvalidOperationException("模型状态中液体类型冲突。");
        }

        if (_liquidCounts[zone] == 0) _liquidTypes[zone] = type;
        _liquidCounts[zone] += count;
    }

    public void RemoveLiquid(int zone, LiquidMark type, int count)
    {
        if (count <= 0) return;
        if (_liquidTypes[zone] != type) throw new InvalidOperationException("模型状态中液体类型不符。");
        if (_liquidCounts[zone] < count) throw new InvalidOperationException("模型状态中液体不足。");

        _liquidCounts[zone] -= count;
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
                .OrderBy(static pair => pair.Key.Type.Shape.Value, StringComparer.Ordinal)
                .ThenBy(static pair => pair.Key.Type.Liquid)
                .ThenBy(static pair => pair.Key.Operated);
            foreach (var pair in entries)
            {
                builder.Append(pair.Key).Append('=').Append(pair.Value).Append(';');
            }

            builder.Append('L').Append(_liquidTypes[zone]).Append('=').Append(_liquidCounts[zone]);
        }

        return builder.ToString();
    }
}
