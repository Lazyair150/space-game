using JarSystem.V3.Contracts;

namespace FpsWorld;

/// <summary>
/// Immutable input for projecting host-owned game state and one V3 snapshot
/// into the public FPS HTTP/UI DTO. This component owns no runtime state.
/// </summary>
internal sealed record GameStateProjectionData(
    int Tick,
    V3WorldSnapshot Snapshot,
    ElementKind InnateElementKind,
    V3Liquid ActiveLiquidSlotType,
    string CharacterId,
    IReadOnlyList<string> SkillSlotAssignments,
    string? LoadoutFingerprint,
    bool IsLaunched,
    IReadOnlyList<SkillStateDto> Skills,
    IReadOnlyList<GameEventDto> Events,
    IReadOnlyList<FlowFrameDto> FlowFrames,
    IReadOnlyList<string> Log,
    SchedulerStateDto? LastScheduler,
    IReadOnlyList<OwnedWorkbenchProjection> OwnedWorkbenches,
    IReadOnlyList<ActiveSkillEffectDto> ActiveEffects,
    MissionStateDto Mission);

internal sealed record OwnedWorkbenchProjection(
    V3WorkbenchId Id,
    WorkbenchPresetDefinition Definition);

/// <summary>
/// Pure read-model projection. V3 remains the sole authority for world facts;
/// this class only maps one captured snapshot into the host-facing DTO.
/// </summary>
internal static class GameStateProjector
{
    public static GameStateDto Project(GameStateProjectionData data)
    {
        var snapshot = data.Snapshot;
        var resource = ZoneOf(snapshot, V3Zone.Resource);
        var main = ZoneOf(snapshot, V3Zone.Main);
        var secondary = ZoneOf(snapshot, V3Zone.Secondary);

        var workbenchSlots = new[]
        {
            new WorkbenchSlotStateDto("main", ZoneName(V3Zone.Main), SlotStateOf(main),
                main.SlotGeneration, main.WorkbenchId?.ToString()),
            new WorkbenchSlotStateDto("secondary", ZoneName(V3Zone.Secondary), SlotStateOf(secondary),
                secondary.SlotGeneration, secondary.WorkbenchId?.ToString())
        };

        var workbenches = data.OwnedWorkbenches.Select(item =>
        {
            var definition = item.Definition;
            var state = snapshot.Workbenches.FirstOrDefault(candidate => candidate.Id == item.Id);
            var slotId = state?.InstalledAt switch
            {
                V3Zone.Main => "main",
                V3Zone.Secondary => "secondary",
                _ => null,
            };
            return new WorkbenchStateDto(
                item.Id.ToString(),
                definition.Id,
                definition.Name,
                definition.Description,
                slotId,
                definition.MainShapes.ToArray(),
                definition.ExtraShapes.ToArray(),
                definition.AcceptedLiquids.Select(liquid => liquid.ToString()).ToArray(),
                definition.JarCapacity,
                definition.LiquidCapacity,
                (state?.StoredLiquidType ?? definition.StoredLiquidType).ToString(),
                state?.StoredLiquidCount ?? definition.StoredLiquidCount,
                state?.ReservedLiquidCount ?? 0,
                state?.JarCount ?? 0,
                state?.QueueCount ?? 0);
        }).ToArray();

        return new GameStateDto(
            data.Tick,
            new[] { data.ActiveLiquidSlotType.ToString(), ElementJarMapping.DisplayName(data.InnateElementKind) },
            snapshot.Version,
            resource.Jars.Count(jar => !jar.IsLocked),
            resource.Jars.Count(jar => jar.IsLocked),
            main.StoredLiquidCount,
            main.AvailableLiquidCount,
            ResourceLiquidTypeSummary(resource),
            resource.StoredLiquidCount,
            resource.AvailableLiquidCount,
            resource.Jars.Select((jar, index) => new ResourceJarStateDto(
                index, jar.Id.ToString(), TypeCode(jar.Type), jar.IsLocked,
                ElementJarMapping.DisplayNameFor(jar.Type.Shape),
                jar.Type.Shape, jar.Type.Liquid.ToString())).ToArray(),
            data.Skills,
            data.Events,
            data.FlowFrames,
            data.Log,
            data.LastScheduler,
            workbenchSlots,
            workbenches,
            data.ActiveEffects,
            data.Mission,
            ResourceLiquidStates(resource),
            data.IsLaunched,
            data.CharacterId,
            data.ActiveLiquidSlotType.ToString(),
            data.SkillSlotAssignments,
            data.LoadoutFingerprint);
    }

    private static string ResourceLiquidTypeSummary(V3ZoneSnapshot zone)
    {
        var stocks = (zone.LiquidStocks ?? []).Where(stock => stock.Count > 0).ToArray();
        return stocks.Length switch
        {
            0 => V3Liquid.Empty.ToString(),
            1 => stocks[0].Type.ToString(),
            _ => "Mixed"
        };
    }

    private static IReadOnlyList<ResourceLiquidStateDto> ResourceLiquidStates(V3ZoneSnapshot zone) =>
        (zone.LiquidStocks ?? []).OrderBy(stock => stock.Type).Select(stock => new ResourceLiquidStateDto(
            stock.Type.ToString(), stock.Count,
            stock.ReservedCount,
            stock.AvailableCount)).ToArray();

    private static string TypeCode(V3JarType type) => $"{type.Shape}/{type.Liquid}";

    private static string SlotStateOf(V3ZoneSnapshot zone) => zone.WorkbenchId is null ? "Empty" : "Occupied";

    private static string ZoneName(V3Zone zone) => zone switch
    {
        V3Zone.Resource => "资源区",
        V3Zone.Main => "主工作台区",
        V3Zone.Secondary => "从工作台区",
        _ => "订单区",
    };

    private static V3ZoneSnapshot ZoneOf(V3WorldSnapshot snapshot, V3Zone zone) =>
        snapshot.Zones.Single(item => item.Zone == zone);
}
