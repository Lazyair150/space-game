namespace AtbDuel.Core.Rng;

/// <summary>
/// 确定性随机源（SplitMix64）。状态是唯一的，可按值克隆并随对局状态保存/回放。
/// </summary>
internal sealed class DeterministicRng
{
    public DeterministicRng(ulong seed)
    {
        State = seed;
    }

    public ulong State { get; private set; }

    public ulong NextUInt64()
    {
        unchecked
        {
            State += 0x9E3779B97F4A7C15UL;
            var z = State;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>返回 [0, exclusiveMax) 的等概率整数；用拒绝采样消除取模偏差。</summary>
    public int NextInt(int exclusiveMax)
    {
        if (exclusiveMax <= 0)
            throw new ArgumentOutOfRangeException(nameof(exclusiveMax));

        var range = (ulong)exclusiveMax;
        var threshold = (0UL - range) % range;
        while (true)
        {
            var value = NextUInt64();
            if (value >= threshold)
                return (int)(value % range);
        }
    }

    public DeterministicRng Clone()
    {
        var copy = new DeterministicRng(0);
        copy.State = State;
        return copy;
    }
}
