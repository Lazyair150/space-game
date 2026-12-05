using System.Collections.ObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>订单需求：订单类型 + 类型计数向量。数量是 jar 数，装液 jar 也算一只。</summary>
public sealed class OrderDemand
{
    public OrderDemand(OrderType type, IReadOnlyDictionary<JarType, int> counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (counts.Count == 0) throw new ArgumentException("订单至少要一种 jar。", nameof(counts));

        var copy = new Dictionary<JarType, int>();
        foreach (var pair in counts)
        {
            if (pair.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(counts), "订单数量必须为正。");
            }

            copy[pair.Key] = pair.Value;
        }

        Type = type;
        Counts = new ReadOnlyDictionary<JarType, int>(copy);
        TotalJars = copy.Values.Sum();
    }

    public OrderType Type { get; }

    public IReadOnlyDictionary<JarType, int> Counts { get; }

    public int TotalJars { get; }
}
