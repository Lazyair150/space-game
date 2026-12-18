using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3WorldEndpoints
{
    internal static void MapV3WorldEndpoints(this WebApplication app)
    {
        app.MapGet("/api/meta", () => new
        {
            apiVersion = V3WorldSession.ApiVersion,
            host = "JarSystem.V3.Web",
            runtimeBoundary = "Contracts + Runtime",
            schedulerMode = "explicit",
            hostLimits = V3HostLimits.Snapshot(),
            capabilities = new[]
            {
                "world.snapshot", "world.recreate", "resource.zone.bootstrapOptions", "workbench.create", "workbench.attach", "workbench.detach",
                "resource.jar.add", "resource.jar.remove", "resource.jar.transfer",
                "resource.liquid.add", "resource.liquid.remove", "resource.liquid.removeByType", "resource.liquid.transfer",
                "order.preview", "order.previewBatch", "order.start", "execution.abort", "execution.inspect",
                "scheduler.advanceTick", "scheduler.advanceTicks", "scheduler.runUntilIdle",
                "supply.advanceCycle", "supply.pause", "supply.rate", "supply.producer.create", "supply.producer.update", "supply.producer.delete", "simulation.runner.status", "simulation.runner.start", "simulation.runner.stop", "observer.commits", "observer.executionEvents", "observer.diagnostics"
            },
            unavailable = new[]
            {
                "inventory-independent full RuleSpace enumeration",
                "standalone continuous Monitor API",
                "World rollback / event-sourced restore"
            }
        });
        
        app.MapGet("/api/world", (V3SessionDispatcher host) =>
            host.Invoke(session => session.CaptureSnapshot()));
        
        app.MapGet("/api/state", (V3SessionDispatcher host) =>
            host.InvokeState((session, supply, worldOptions) =>
            {
                var snapshot = session.CaptureSnapshot();
                return new
                {
                    world = snapshot,
                    supply = supply.Snapshot(),
                    sourceLedger = supply.GetSourceLedger(snapshot),
                    worldOptions
                };
            }));
        
        app.MapPost("/api/world/recreate", (V3WorldOptions options, V3SessionDispatcher host) =>
        {
            try
            {
                return Results.Ok(new { snapshot = host.RecreateWorld(options) });
            }
            catch (ArgumentException exception)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
        });
        
        app.MapGet("/api/diagnostics", (V3SessionDispatcher host) =>
            host.Invoke(session => new
            {
                apiVersion = V3WorldSession.ApiVersion,
                lastCommitId = session.LastCommitId,
                observerErrors = session.ObserverErrors,
                snapshot = session.CaptureSnapshot()
            }));
        
        app.MapGet("/api/commits", (long? afterCommitId, int? maxCount, V3SessionDispatcher host) =>
            host.Invoke(session => new
            {
                lastCommitId = session.LastCommitId,
                records = session.GetCommits(afterCommitId ?? 0, Math.Clamp(maxCount ?? 128, 1, 256))
            }));
    }
}
