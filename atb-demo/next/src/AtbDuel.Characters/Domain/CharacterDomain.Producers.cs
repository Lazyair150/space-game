namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    /// <summary>
    /// 根据全局唯一的 ATB 世界 Tick，在 Tick 结束时执行生产并刷新常规监视读数。
    /// 资源域不会自行推进 Tick；Authority 每个世界 Tick 按稳定顺序调用一次。
    /// </summary>
    public void OnWorldTickEnd(int worldTick, int? causeEventId = null)
    {
        if (_frozen)
        {
            return;
        }

        if (worldTick <= _lastWorldTick)
        {
            throw new ArgumentOutOfRangeException(nameof(worldTick), "World tick must advance monotonically.");
        }

        _lastWorldTick = worldTick;

        foreach (var module in _modules)
        {
            if (module is not ProducerModuleInstance producer || !producer.Installed || !producer.Enabled)
            {
                continue;
            }

            AdvanceProducer(producer, causeEventId);
        }

        RefreshMonitors(MonitorRefreshReason.WorldTickEnd, causeEventId);
    }
    private void AdvanceProducer(ProducerModuleInstance producer, int? causeEventId = null)
    {
        var definition = producer.Definition;
        var permanentBlock = definition.AmountPerCycle <= 0
            ? "ProductionAmountZero"
            : definition.BufferCapacity <= 0
                ? "BufferCapacityZero"
                : null;
        if (permanentBlock is not null)
        {
            ReportProducerBlocked(producer, permanentBlock, causeEventId);
            return;
        }

        producer.ElapsedTicks++;
        if (producer.ElapsedTicks >= definition.IntervalTicks)
        {
            producer.ElapsedTicks = 0;
            var room = definition.BufferCapacity - producer.Buffered;
            var added = room <= 0 ? 0 : Math.Min(definition.AmountPerCycle, room);
            if (added > 0)
            {
                producer.Buffered += added;
                AddEvent(new ProducerProducedEvent(NextEventSequence(), producer.Id, added, producer.Buffered), causeEventId);
            }
        }

        var delivered = 0;
        var blocked = false;
        while (producer.Buffered > 0)
        {
            var accepted = definition.OutputKind switch
            {
                ProducerOutputKind.Liquid => _backend.AddLiquid(definition.Liquid, 1),
                ProducerOutputKind.Jar => _backend.AddJar(definition.Shape!.Value, definition.Liquid),
                ProducerOutputKind.EmptyJar => _backend.AddJar(definition.Shape!.Value, LiquidKind.Empty),
                _ => false,
            };
            if (!accepted)
            {
                blocked = true;
                break;
            }

            producer.Buffered--;
            delivered++;
        }

        if (delivered > 0)
        {
            AddEvent(
                new ResourceDeliveredEvent(
                    NextEventSequence(),
                    producer.Id,
                    definition.OutputKind,
                    definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar ? definition.Shape : null,
                    definition.Liquid,
                    delivered),
                causeEventId);
        }

        if (blocked)
        {
            ReportProducerBlocked(producer, "ResourceDomainRejectedOutput", causeEventId, suppressRepeated: false);
        }
        else if (delivered > 0)
        {
            producer.RuntimeBlockReason = null;
        }
    }

    private void ReportProducerBlocked(
        ProducerModuleInstance producer,
        string reason,
        int? causeEventId,
        bool suppressRepeated = true)
    {
        if (suppressRepeated && string.Equals(producer.RuntimeBlockReason, reason, StringComparison.Ordinal))
        {
            return;
        }

        producer.RuntimeBlockReason = reason;
        AddEvent(
            new ProducerDeliveryBlockedEvent(NextEventSequence(), producer.Id, producer.Buffered, reason),
            causeEventId);
    }
}
