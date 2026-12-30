namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    /// <summary>
    /// 战斗开始后，以幂等方式锁定配置。与 <see cref="Freeze"/> 不同，
    /// 此操作仍允许世界 Tick 生产、订单执行和读数刷新继续运行。
    /// </summary>
    public void LockConfiguration()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _configurationLocked = true;
    }

    /// <summary>
    /// 单位死亡或离场时冻结资源域：停止生产、监视读数刷新、量表/行动
    /// 和装配变更，但不重写内嵌世界（ADR-0002/Q8 默认规则）。
    /// </summary>
    public bool Freeze(string reason, int? causeEventId = null)
    {
        if (_frozen)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Freeze reason is required.", nameof(reason));
        }

        _frozen = true;
        _frozenReason = reason;
        AddEvent(new DomainFrozenEvent(NextEventSequence(), reason), causeEventId);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _backend.Dispose();
    }
}
