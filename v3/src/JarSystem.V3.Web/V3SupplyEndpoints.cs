using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3SupplyEndpoints
{
    internal static void MapV3SupplyEndpoints(this WebApplication app)
    {
        app.MapGet("/api/supply", (V3SessionDispatcher host) =>
            host.InvokeSupply((_, supply) => supply.Snapshot()));
        
        app.MapGet("/api/resources/source-ledger", (V3SessionDispatcher host) =>
            host.InvokeSupply((session, supply) => supply.GetSourceLedger(session.CaptureSnapshot())));
        
        app.MapPost("/api/supply/cycle", (V3SessionDispatcher host) =>
            host.InvokeSupply((session, supply) => supply.AdvanceSupplyCycle(session)));
    }
}
