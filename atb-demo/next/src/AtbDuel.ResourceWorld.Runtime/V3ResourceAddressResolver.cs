using AtbDuel.ResourceWorld.Contracts;
using V3Domain = global::AtbDuel.ResourceWorld.Core.Domain;

namespace AtbDuel.ResourceWorld.Runtime;

/// <summary>
/// Resolves public resource addresses into Core Zone/ResourceRef values.
/// The resolver is read-only and never creates or mutates resources.
/// </summary>
internal sealed class V3ResourceAddressResolver
{
    private readonly V3Domain.World _world;
    private readonly V3SessionIdentityRegistry _identities;

    public V3ResourceAddressResolver(V3Domain.World world, V3SessionIdentityRegistry identities)
    {
        _world = world;
        _identities = identities;
    }

    public bool TryResolve(
        V3ResourceAddress address,
        out V3Domain.Zone zone,
        out V3Domain.ResourceRef resourceRef,
        out V3CommandResult error)
    {
        if (!address.IsValid)
        {
            zone = null!;
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "资源地址必须且只能指定 Zone 或 Workbench。");
            return false;
        }

        if (address.Zone is { } zoneId)
        {
            try
            {
                zone = GetCoreZone(zoneId);
                if (zone.IsWorkbenchSlot && zone.Workbench is null)
                {
                    resourceRef = default;
                    error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"工作台槽位 {zoneId} 当前为空。");
                    return false;
                }
                resourceRef = V3Domain.ResourceRef.FromZone(zone);
                error = default;
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                zone = null!;
                resourceRef = default;
                error = V3CommandResult.Reject(V3ErrorCode.InvalidArgument, "未知 Zone。");
                return false;
            }
        }

        var workbenchId = address.Workbench!.Value;
        if (!_identities.TryGetWorkbench(workbenchId, out var workbench))
        {
            zone = null!;
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.NotFound, $"找不到 Workbench：{workbenchId}。");
            return false;
        }
        if (!_world.TryGetWorkbenchZone(workbench.Id, out var installed) || installed is null)
        {
            zone = null!;
            resourceRef = default;
            error = V3CommandResult.Reject(V3ErrorCode.NotInstalled, $"Workbench {workbenchId} 当前未装配。");
            return false;
        }

        zone = installed;
        resourceRef = V3Domain.ResourceRef.FromWorkbench(workbench.Id);
        error = default;
        return true;
    }

    public V3Domain.Zone GetCoreZone(V3Zone zone) => zone switch
    {
        V3Zone.Resource => _world.Resource,
        V3Zone.Main => _world.Main,
        V3Zone.Secondary => _world.Secondary,
        V3Zone.Order => _world.Order,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };
}
