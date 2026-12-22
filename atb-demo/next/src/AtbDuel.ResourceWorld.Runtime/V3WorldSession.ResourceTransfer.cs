using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Runtime;

internal enum V3ResourceTransferOutcome
{
    Failed = 0,
    Completed = 1,
}

public sealed partial class V3WorldSession
{
    internal V3Domain.JarType ToCoreJarType(V3JarType type) => _mapper.ToCore(type);

    /// <summary>
    /// Applies the already-planned source half inside this session. A rejected script after the
    /// event has started is a commit fault, never an ordinary no-op (ADR-0029).
    /// </summary>
    internal bool ApplyResourceTransferSourcePlan(V3Domain.ResourceTransferSourceScript script)
    {
        var guard = CheckWritable();
        if (guard is not null)
        {
            return false;
        }

        try
        {
            var result = _world.ApplyResourceTransferSource(script);
            if (!result.Accepted)
            {
                MarkResourceTransferFaulted();
                return false;
            }
        }
        catch (Exception)
        {
            // ADR-0029: once the swap has started, an exception is a pair-level fault.
            // Never let it escape as if the resource transfer had been a rejected ordinary action.
            MarkResourceTransferFaulted();
            return false;
        }

        NotifyStateChanged("resource-transfer-outbound");
        return true;
    }

    /// <summary>Applies the already-planned target half inside this session (ADR-0029).</summary>
    internal bool ApplyResourceTransferTargetPlan(V3Domain.ResourceTransferTargetScript script)
    {
        var guard = CheckWritable();
        if (guard is not null)
        {
            return false;
        }

        try
        {
            var result = _world.ApplyResourceTransferTarget(script);
            if (!result.Accepted)
            {
                MarkResourceTransferFaulted();
                return false;
            }
        }
        catch (Exception)
        {
            MarkResourceTransferFaulted();
            return false;
        }

        NotifyStateChanged("resource-transfer-inbound");
        return true;
    }

    /// <summary>Freezes this session after the paired world failed mid resource transfer.</summary>
    internal void MarkResourceTransferFaulted()
    {
        if (_faulted || _disposed)
        {
            return;
        }

        _faulted = true;
        NotifyStateChanged("resource-transfer-faulted");
    }
}
