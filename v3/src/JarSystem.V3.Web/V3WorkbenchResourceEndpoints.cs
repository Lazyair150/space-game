using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

using Microsoft.AspNetCore.Mvc;
internal static class V3WorkbenchResourceEndpoints
{
    internal static void MapV3WorkbenchResourceEndpoints(this WebApplication app)
    {
        app.MapPost("/api/workbenches", (CreateWorkbenchRequest request, V3SessionDispatcher host) =>
        {
            try
            {
                return host.Invoke<IResult>(session =>
                {
                    var definition = new V3WorkbenchDefinition(
                        request.JarCapacity, request.LiquidCapacity,
                        request.MainShapes, request.ExtraShapes, request.AcceptedLiquids,
                        request.StoredLiquidType, request.StoredLiquidCount, request.Identity);
                    var id = session.CreateWorkbench(definition);
                    return Results.Ok(new { workbenchId = id, snapshot = session.CaptureSnapshot() });
                });
            }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        });
        
        app.MapPost("/api/workbenches/attach", (AttachWorkbenchRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => session.AttachWorkbench(request.Slot, request.WorkbenchId)));
        
        app.MapPost("/api/workbenches/{slot}/detach", (string slot, V3SessionDispatcher host) =>
        {
            if (!Enum.TryParse<V3Zone>(slot, true, out var zone))
                return Results.BadRequest(new { error = "未知区域。" });
            return V3EndpointResults.Command(host, session => session.DetachWorkbench(zone));
        });
        
        app.MapPost("/api/resources/jars", (AddJarRequest request, V3SessionDispatcher host) =>
            host.InvokeSupply<IResult>((session, supply) =>
            {
                var address = V3ResourceAddress.InZone(request.Zone);
                V3CommandResult result;
                V3JarId id;
                if (request.Identity is { } identity)
                    result = session.AddJar(address, request.Type, identity, out id);
                else
                    result = session.AddJar(address, request.Type, out id);
        
                if (!result.Accepted) return V3EndpointResults.CommandFailure(result);
                if (request.Zone == V3Zone.Resource)
                    supply.RecordManualJarInjection(request.Type);
                return Results.Ok(new { result, jarId = id, snapshot = session.CaptureSnapshot() });
            }));
        
        app.MapDelete("/api/resources/jars", ([FromBody] RemoveJarRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => session.RemoveJar(V3ResourceAddress.InZone(request.Zone), request.JarId)));
        
        app.MapPost("/api/resources/jars/transfer", (TransferJarRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => session.TransferJar(request.Source, request.Target, request.JarId)));
        
        app.MapPost("/api/resources/liquids", (AddLiquidRequest request, V3SessionDispatcher host) =>
            host.InvokeSupply<IResult>((session, supply) =>
            {
                var result = session.AddLiquid(V3ResourceAddress.InZone(request.Zone), request.Type, request.Count);
                if (!result.Accepted) return V3EndpointResults.CommandFailure(result);
                if (request.Zone == V3Zone.Resource)
                    supply.RecordManualLiquidInjection(request.Type, request.Count);
                return Results.Ok(new { result, snapshot = session.CaptureSnapshot() });
            }));
        
        app.MapDelete("/api/resources/liquids", ([FromBody] RemoveLiquidRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => request.Type is { } type
                ? session.RemoveLiquid(V3ResourceAddress.InZone(request.Zone), type, request.Count)
                : session.RemoveLiquid(V3ResourceAddress.InZone(request.Zone), request.Count)));
        
        app.MapPost("/api/resources/liquids/transfer", (TransferLiquidRequest request, V3SessionDispatcher host) =>
            V3EndpointResults.Command(host, session => session.TransferLiquid(request.Source, request.Target, request.Type)));
    }
}
