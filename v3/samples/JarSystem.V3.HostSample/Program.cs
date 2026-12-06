using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

// This sample intentionally references Runtime only; it never imports Core types.
var workbench = new V3WorkbenchDefinition(
    JarCapacity: 8,
    LiquidCapacity: 8,
    MainShapes: ["圆"],
    ExtraShapes: [],
    AcceptedLiquids: [V3Liquid.Yin, V3Liquid.Yang],
    StoredLiquidType: V3Liquid.Yin,
    StoredLiquidCount: 0);

using var world = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: workbench));
var hostIds = new HostIdentityRegistry();
world.StateChanged += (_, change) =>
    Console.WriteLine($"V3 changed: {change.Reason}, version={change.WorldVersion}");

const string mainWorkbenchHostKey = "player-001/main-workbench";
var mainWorkbenchId = world.CaptureSnapshot().Workbenches.Single().Id;
hostIds.RegisterWorkbench(mainWorkbenchHostKey, mainWorkbenchId);

var staged = world.AddJar(
    V3ResourceAddress.InZone(V3Zone.Resource),
    new V3JarType("圆", V3Liquid.Empty),
    out var stagedJarId);
Ensure(staged, "Create resource Jar");
hostIds.RegisterJar("mission-001/staged-jar", stagedJarId);

var transfer = world.TransferJar(
    V3ResourceAddress.InZone(V3Zone.Resource),
    V3ResourceAddress.InWorkbench(hostIds.ResolveWorkbench(mainWorkbenchHostKey)),
    hostIds.ResolveJar("mission-001/staged-jar"));
Ensure(transfer, "Transfer Jar to Workbench");

// A second Jar remains in Resource and is used by the order execution.
var input = world.AddJar(
    V3ResourceAddress.InZone(V3Zone.Resource),
    new V3JarType("圆", V3Liquid.Empty),
    out var inputJarId);
hostIds.RegisterJar("mission-001/order-input", inputJarId);
Ensure(input, "Create order input");

var order = world.StartOrder(
    new V3OrderRequest(
        V3OrderType.A,
        new Dictionary<V3JarType, int>
        {
            [new V3JarType("圆", V3Liquid.Empty)] = 1,
        }),
    out var executionHandle);
Ensure(order, "Start order");
hostIds.RegisterExecution("mission-001/order-a", executionHandle);

var run = world.RunUntilIdle(32);
if (run.Blocked)
    throw new InvalidOperationException("V3 scheduler became blocked.");

if (!world.TryGetExecution(hostIds.ResolveExecution("mission-001/order-a"), out var execution) || execution is null)
    throw new InvalidOperationException("Execution handle was not found.");

Console.WriteLine(
    $"Execution={execution.Handle}, State={execution.State}, Delivered={execution.DeliveredJars}/{execution.TotalJars}");

var snapshot = world.CaptureSnapshot();
Console.WriteLine($"World={snapshot.Id}, Version={snapshot.Version}, Zones={snapshot.Zones.Count}");
Console.WriteLine($"Host keys mapped: {mainWorkbenchHostKey}, mission-001/staged-jar, mission-001/order-input, mission-001/order-a");

static void Ensure(V3CommandResult result, string operation)
{
    if (!result.Accepted)
        throw new InvalidOperationException($"{operation} rejected: {result.ErrorCode}: {result.Message}");
}
