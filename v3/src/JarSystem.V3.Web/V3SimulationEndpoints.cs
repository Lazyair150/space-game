using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

namespace JarSystem.V3.Web;

internal static class V3SimulationEndpoints
{
    internal static void MapV3SimulationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/simulation/runner", (WorldSimulationRunner runner) => runner.Snapshot());
        
        app.MapPost("/api/simulation/runner/start", (SimulationRunnerStartRequest request, WorldSimulationRunner runner) =>
        {
            try { return Results.Ok(runner.Start(request.IntervalMilliseconds)); }
            catch (ArgumentOutOfRangeException exception) { return Results.BadRequest(new { error = exception.Message }); }
        });
        
        app.MapPost("/api/simulation/runner/stop", (WorldSimulationRunner runner) =>
            Results.Ok(runner.Stop()));
        
        app.MapPost("/api/simulation/cycle", (V3SessionDispatcher host) =>
            host.InvokeSupply((session, supply) =>
            {
                var supplyState = supply.AdvanceSimulationCycle(session);
                return new { supply = supplyState, world = session.CaptureSnapshot() };
            }));
        
        app.MapPost("/api/simulation/cycles/{count:int}", (int count, V3SessionDispatcher host) =>
        {
            if (!V3HostLimits.IsValidSimulationCycleCount(count))
                return Results.BadRequest(new { error = $"count 必须在 1 到 {V3HostLimits.MaxSimulationCycles} 之间。" });
        
            return Results.Ok(host.InvokeSupply((session, supply) =>
            {
                var completed = new List<object>(count);
                for (var index = 0; index < count; index++)
                {
                    var supplyState = supply.AdvanceSupplyCycle(session);
                    var tick = session.AdvanceTick();
                    completed.Add(new
                    {
                        cycle = supplyState.SimulationCycle,
                        tick,
                        worldVersion = session.CaptureSnapshot().Version
                    });
                }
        
                return new
                {
                    requestedCycles = count,
                    completedCycles = completed.Count,
                    cycles = completed,
                    supply = supply.Snapshot(),
                    world = session.CaptureSnapshot()
                };
            }));
        });
        

    }
}
