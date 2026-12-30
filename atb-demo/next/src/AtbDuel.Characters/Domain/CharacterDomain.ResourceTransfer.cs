namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    /// <summary>
    /// 执行从当前资源域（X）向 <paramref name="target"/>（Y）转移资源的宏事件。
    /// 业务契约（ADR-0029）：这是一个由多个子步骤组成、允许部分提交的宏事件，而非原子交换。
    /// - NotEligible：转移条件不成立，双方状态不变；prep.swap 仍然合法，只是没有附带资源转移。
    /// - Completed：全部子步骤完成，发布两侧 ResourceTransferredDomainEvent 并刷新订单读数。
    /// - Faulted：已完成的子步骤保留，未完成部分不再执行；不发布完成事件，
    ///   双方资源域以 "resource-transfer-faulted" 冻结进入不可恢复终态，阻止继续使用不确定状态。
    /// </summary>
    public ResourceTransferAttempt TransferResourcesTo(CharacterDomain target, int? causeEventId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(this, target)
            || _frozen || target._frozen
            || IsWorldFaulted || target.IsWorldFaulted
            || _backend is not ICharacterDomainResourceTransferBackend transfer)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        var beforeSourceResource = _backend.CaptureResource();
        var beforeTargetResource = target._backend.CaptureResource();
        HashSet<string>? beforeSourceJars = null;
        HashSet<string>? beforeTargetJars = null;
        if (_backend is ICharacterDomainDetailSource sourceDetails
            && target._backend is ICharacterDomainDetailSource targetDetails)
        {
            beforeSourceJars = sourceDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            beforeTargetJars = targetDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
        }

        var outcome = transfer.ExecuteResourceTransfer(target._backend);
        if (outcome == ResourceTransferAttempt.Completed && beforeSourceJars is not null
            && beforeTargetJars is not null
            && _backend is ICharacterDomainDetailSource sourceSnapshot
            && target._backend is ICharacterDomainDetailSource targetSnapshot)
        {
            var afterSourceJars = sourceSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var afterTargetJars = targetSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var leftSource = beforeSourceJars.Count(jarId => !afterSourceJars.Contains(jarId));
            var arrivedAtTarget = afterTargetJars.Count(jarId => !beforeTargetJars.Contains(jarId));
            // 转移边界两侧统计的是同一批实际跨域 JAR；若自定义
            // 明细来源给出的数量不一致，则省略汇总值，不发布猜测结果。
            int? movedJars = leftSource == arrivedAtTarget ? leftSource : null;
            AddEvent(
                new ResourceTransferredDomainEvent(
                    NextEventSequence(),
                    target.Id,
                    ResourceTransferDirection.Outgoing,
                    movedJars),
                causeEventId);
            target.AddEvent(
                new ResourceTransferredDomainEvent(
                    target.NextEventSequence(),
                    Id,
                    ResourceTransferDirection.Incoming,
                    movedJars),
                causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Completed)
        {
            // 资源转移会改变两个内嵌世界的 BackendVersion。派生订单读数
            // 必须立即刷新，确保同一草稿/计划中的后续订单步骤读取
            // 转移后的状态，而不是因读数令牌过期而失败。
            RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
            target.RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Faulted)
        {
            var afterSourceResource = _backend.CaptureResource();
            var afterTargetResource = target._backend.CaptureResource();
            var transferredJars = Array.Empty<string>();
            int? untransferredSourceJarCount = null;
            if (beforeSourceJars is not null && beforeTargetJars is not null
                && _backend is ICharacterDomainDetailSource faultSourceSnapshot
                && target._backend is ICharacterDomainDetailSource faultTargetSnapshot)
            {
                var afterTargetJars = faultTargetSnapshot.CaptureResourceDetails()
                    .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id)
                    .ToHashSet(StringComparer.Ordinal);
                transferredJars = beforeSourceJars
                    .Where(jarId => afterTargetJars.Contains(jarId))
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray();
                untransferredSourceJarCount = Math.Max(0, beforeSourceJars.Count - transferredJars.Length);
            }

            var sourceFault = new ResourceTransferFaultedDomainEvent(
                NextEventSequence(),
                target.Id,
                "resource-transfer-faulted",
                beforeSourceResource.BackendVersion,
                afterSourceResource.BackendVersion,
                beforeTargetResource.BackendVersion,
                afterTargetResource.BackendVersion,
                beforeSourceResource.JarCount,
                afterSourceResource.JarCount,
                beforeTargetResource.JarCount,
                afterTargetResource.JarCount,
                transferredJars,
                untransferredSourceJarCount);
            AddEvent(sourceFault, causeEventId);
            target.AddEvent(sourceFault with { Sequence = target.NextEventSequence(), Counterpart = Id }, causeEventId);
            if (!_frozen) Freeze("resource-transfer-faulted", causeEventId);
            if (!target._frozen) target.Freeze("resource-transfer-faulted", causeEventId);
        }

        return outcome;
    }
}
