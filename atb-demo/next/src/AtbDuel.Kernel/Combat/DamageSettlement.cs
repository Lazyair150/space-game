namespace AtbDuel.Kernel;

internal static class DamageSettlement
{
    private const long Scale = CombatChannelRules.Scale;

    public static DamageSettlementResult Resolve(DamagePacket packet, TargetDefenseState defense)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(defense);

        var outcomes = new List<ChannelSettlementOutcome>(packet.Components.Count);
        var channelConsumeFixed = BuildChannelConsumptionAllocations(packet, defense);
        var physicalRemaining = (long)Math.Max(0, defense.PhysicalArmor) * Scale;
        var magicRemaining = (long)Math.Max(0, defense.MagicArmor) * Scale;
        long physicalSpent = 0;
        long magicSpent = 0;
        long hpLoss = 0;

        // 多通道结算规则：相同通道先合并计算一次抗性舍入，再按最大余数法把舍入结果
        // 分配回原始组件；护甲仍按内容作者声明的面板组件顺序依次消耗，事件与回放
        // 保留原始面板顺序。同层通道共享护甲池，逐通道归属依赖顺序，但总溢出不变。
        for (var componentIndex = 0; componentIndex < packet.Components.Count; componentIndex++)
        {
            var component = packet.Components[componentIndex];
            var rawFixed = component.RawDamageFixed;
            if (rawFixed <= 0)
            {
                continue;
            }

            if (component.Channel is null)
            {
                // Direct true damage: no armor, no k_c, always counts as broke.
                hpLoss = checked(hpLoss + rawFixed);
                outcomes.Add(new ChannelSettlementOutcome(
                    null, null, rawFixed, rawFixed, 0, rawFixed, true, true));
                continue;
            }

            var channel = component.Channel.Value;
            var layer = CombatChannelRules.LayerOf(channel);
            var consumeFixed = channelConsumeFixed[componentIndex];
            long spent;
            if (layer == ArmorLayerKind.Physical)
            {
                spent = Math.Min(consumeFixed, physicalRemaining);
                physicalRemaining -= spent;
                physicalSpent = checked(physicalSpent + spent);
            }
            else
            {
                spent = Math.Min(consumeFixed, magicRemaining);
                magicRemaining -= spent;
                magicSpent = checked(magicSpent + spent);
            }

            var overflow = checked(consumeFixed - spent);
            hpLoss = checked(hpLoss + overflow);
            outcomes.Add(new ChannelSettlementOutcome(
                channel, layer, rawFixed, consumeFixed, spent, overflow, overflow > 0, false));
        }

        return new DamageSettlementResult(outcomes, physicalSpent, magicSpent, hpLoss, packet.Healing);
    }

    /// <summary>
    /// Resolve a packet as direct HP damage. Channel identity is retained for reporting, but
    /// neither channel resistance nor armor pools participate in this settlement strategy.
    /// </summary>
    public static DamageSettlementResult ResolveDirectHp(DamagePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        var outcomes = new List<ChannelSettlementOutcome>(packet.Components.Count);
        long hpLoss = 0;
        foreach (var component in packet.Components)
        {
            if (component.RawDamageFixed <= 0)
            {
                continue;
            }

            var layer = component.Channel is CombatChannel channel
                ? CombatChannelRules.LayerOf(channel)
                : (ArmorLayerKind?)null;
            hpLoss = checked(hpLoss + component.RawDamageFixed);
            outcomes.Add(new ChannelSettlementOutcome(
                component.Channel,
                layer,
                component.RawDamageFixed,
                component.RawDamageFixed,
                0,
                component.RawDamageFixed,
                true,
                true));
        }

        return new DamageSettlementResult(outcomes, 0, 0, hpLoss, packet.Healing);
    }

    /// <summary>
    /// Converts each channel's raw fixed-point total through its resistance once. If a packet
    /// contains repeated components for the same channel, distribute that rounded total back
    /// to the original components by largest remainder so per-component outcomes still sum
    /// exactly to the channel-level result.
    /// </summary>
    private static long[] BuildChannelConsumptionAllocations(
        DamagePacket packet,
        TargetDefenseState defense)
    {
        var allocations = new long[packet.Components.Count];
        var groups = new Dictionary<CombatChannel, List<int>>();
        for (var index = 0; index < packet.Components.Count; index++)
        {
            var component = packet.Components[index];
            if (component.RawDamageFixed <= 0 || component.Channel is not CombatChannel channel)
            {
                continue;
            }

            if (!groups.TryGetValue(channel, out var indices))
            {
                indices = [];
                groups.Add(channel, indices);
            }

            indices.Add(index);
        }

        foreach (var (channel, indices) in groups)
        {
            var factorBasisPoints = ResistanceAt(defense, channel);
            var remainders = new long[indices.Count];
            long wholeTotal = 0;
            long remainderTotal = 0;
            for (var localIndex = 0; localIndex < indices.Count; localIndex++)
            {
                var componentIndex = indices[localIndex];
                var rawNumerator = checked(packet.Components[componentIndex].RawDamageFixed * Scale);
                var whole = rawNumerator / factorBasisPoints;
                allocations[componentIndex] = whole;
                wholeTotal = checked(wholeTotal + whole);
                remainders[localIndex] = rawNumerator % factorBasisPoints;
                remainderTotal = checked(remainderTotal + remainders[localIndex]);
            }

            // Sum the fractional remainders before rounding. This avoids both repeated
            // per-component rounding and an overflowing aggregate numerator.
            var remainingUnits = FixedRound.Div(remainderTotal, factorBasisPoints);
            foreach (var localIndex in Enumerable.Range(0, indices.Count)
                .OrderByDescending(index => remainders[index])
                .ThenBy(index => index)
                .Take(checked((int)remainingUnits)))
            {
                var componentIndex = indices[localIndex];
                allocations[componentIndex] = checked(allocations[componentIndex] + 1);
            }

            // The per-component allocations must add to the once-rounded channel total.
            // Checked summation also rejects packets whose aggregate consume cannot be represented.
            var allocatedTotal = indices.Aggregate(
                0L,
                (total, index) => checked(total + allocations[index]));
            _ = checked(wholeTotal + remainingUnits);
            if (allocatedTotal != checked(wholeTotal + remainingUnits))
            {
                throw new InvalidOperationException("Channel consumption allocation did not preserve its rounded total.");
            }
        }

        return allocations;
    }

    private static int ResistanceAt(TargetDefenseState defense, CombatChannel channel)
    {
        if (defense.ResistanceBasisPoints is { } values
            && (int)channel < values.Count
            && values[(int)channel] > 0)
        {
            return values[(int)channel];
        }

        return (int)Scale;
    }

    public static DamageSettlementResult Empty()
        => new([], 0, 0, 0, 0);
}
