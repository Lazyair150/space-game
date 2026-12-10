using JarSystem.V3.Core.Domain;

namespace JarSystem.V3.Core.Solving;

/// <summary>Pure final delivery-vector acceptance rules.</summary>
internal static class ExecutionDeliveryPolicy
{
    public static bool MatchesDemand(IReadOnlyList<Jar> delivered, IReadOnlyDictionary<JarType, int> demand)
    {
        var actual = new Dictionary<JarType, int>();
        foreach (var jar in delivered)
        {
            actual[jar.Type] = actual.GetValueOrDefault(jar.Type) + 1;
        }

        if (actual.Count != demand.Count)
        {
            return false;
        }

        foreach (var pair in _order.Counts)
        {
            if (!actual.TryGetValue(pair.Key, out var count) || count != pair.Value)
            {
                return false;
            }
        }

        return true;
    }


}
