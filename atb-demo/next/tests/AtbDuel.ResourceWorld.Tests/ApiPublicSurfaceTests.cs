using System.Reflection;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

/// <summary>
/// API-003 公开面快照测试：锁定 Contracts 与 Runtime 的公开类型清单。
/// 任何新增/删除公开类型都会使本测试失败，提醒开发者保持向后兼容并遵循语义化版本治理。
/// </summary>
public sealed class ApiPublicSurfaceTests
{
    private static string[] PublicTypes(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);
        return assembly.GetExportedTypes()
            .Select(type => type.FullName ?? type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }


    private static string TypeName(Type type)
    {
        if (type.IsByRef)
            type = type.GetElementType()!;

        if (!type.IsGenericType)
            return type.Name;

        var genericName = type.GetGenericTypeDefinition().Name.Split('`')[0];
        return $"{genericName}<{string.Join(",", type.GetGenericArguments().Select(TypeName))}>";
    }

    private static string[] PublicMethodSignatures(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method =>
                $"{method.Name}({string.Join(",", method.GetParameters().Select(parameter => $"{(parameter.IsOut ? "out " : "")}{TypeName(parameter.ParameterType)}"))}):{TypeName(method.ReturnType)}")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

    private static string[] PublicPropertySignatures(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(property => $"{property.Name}:{TypeName(property.PropertyType)}")
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void RuntimePublicMembersAreStable()
    {
        var runtime = Assembly.Load("AtbDuel.ResourceWorld.Runtime")
            .GetType("AtbDuel.ResourceWorld.Runtime.V3WorldSession", throwOnError: true)!;

        Assert.Equal(
            new[]
            {
                "AbortExecution(V3ExecutionHandle,String):V3CommandResult",
                "AddJar(V3ResourceAddress,V3JarType,Nullable<Guid>,out V3JarId):V3CommandResult",
                "AddJar(V3ResourceAddress,V3JarType,out V3JarId):V3CommandResult",
                "AddLiquid(V3ResourceAddress,V3Liquid,Int32):V3CommandResult",
                "AdvanceTick():V3SchedulerTick",
                "AdvanceTicks(Int32):IReadOnlyList<V3SchedulerTick>",
                "AttachWorkbench(V3Zone,V3WorkbenchId):V3CommandResult",
                "CaptureSnapshot():V3WorldSnapshot",
                "Create(V3WorldOptions):V3WorldSession",
                "CreateWorkbench(V3WorkbenchDefinition):V3WorkbenchId",
                "DetachWorkbench(V3Zone):V3CommandResult",
                "Dispose():Void",
                "GetCommits(Int64,Int32):IReadOnlyList<V3CommitRecord>",
                "GetExecutionEvents(V3ExecutionHandle):IReadOnlyList<V3ExecutionEvent>",
                "PreviewOrder(V3OrderRequest):V3OrderPreview",
                "RemoveJar(V3ResourceAddress,V3JarId):V3CommandResult",
                "RemoveLiquid(V3ResourceAddress,Int32):V3CommandResult",
                "RemoveLiquid(V3ResourceAddress,V3Liquid,Int32):V3CommandResult",
                "RunUntilIdle(Int32):V3SchedulerRun",
                "StartOrder(V3OrderRequest,out V3ExecutionHandle):V3CommandResult",
                "TransferJar(V3ResourceAddress,V3ResourceAddress,V3JarId):V3CommandResult",
                "TransferLiquid(V3ResourceAddress,V3ResourceAddress,V3Liquid):V3CommandResult",
                "TryGetExecution(V3ExecutionHandle,out V3ExecutionSnapshot):Boolean",
            },
            PublicMethodSignatures(runtime));

        Assert.Equal(
            new[]
            {
                "ApiVersion:String",
                "Id:V3WorldId",
                "IsDisposed:Boolean",
                "LastCommitId:Int64",
                "ObserverErrors:IReadOnlyList<String>",
            },
            PublicPropertySignatures(runtime));
    }

    [Fact]
    public void CoreContractDtoPropertiesAndEnumValuesAreStable()
    {
        var contracts = Assembly.Load("AtbDuel.ResourceWorld.Contracts");
        var expectedProperties = new Dictionary<string, string[]>
        {
            ["V3CommandResult"] = ["Accepted:Boolean", "DetailCode:String", "EntityId:Nullable<Guid>", "ErrorCode:V3ErrorCode", "Message:String", "MovementChannelPosition:Nullable<Int32>", "MovementRegistrationId:Nullable<Int64>"],
            ["V3MovementRegistration"] = ["Boundary:String", "ExecutionId:Nullable<Int32>", "JarCount:Int32", "LiquidCount:Int32", "LiquidType:V3Liquid", "Origin:String", "Position:Int32", "RegistrationId:Int64"],
            ["V3ShapeDefinition"] = ["Color:String", "Id:Int32", "Name:String", "Symbol:String"],
            ["V3ExecutionSnapshot"] = ["ActualCost:Int32", "DeliveredJars:Int32", "EventCount:Int32", "ExecutionId:Nullable<Int32>", "Handle:V3ExecutionHandle", "StageIndex:Int32", "StageName:String", "StageOk:Boolean", "State:V3ExecutionState", "StepCount:Int32", "TotalJars:Int32"],
            ["V3JarSnapshot"] = ["Id:V3JarId", "IsLocked:Boolean", "LockedBy:Nullable<V3ExecutionHandle>", "LockedExecutionId:Nullable<Int32>", "Type:V3JarType"],
            ["V3OrderActionPreview"] = ["Description:String", "FromPhase:Int32", "FromZone:Nullable<V3Zone>", "JarPayload:IReadOnlyList<V3OrderJarRequirement>", "Kind:V3OrderActionKind", "LiquidCost:Int32", "LiquidCount:Int32", "LiquidType:V3Liquid", "Operation:String", "PlannerCost:Int32", "SourceJar:Nullable<V3JarType>", "TargetJar:Nullable<V3JarType>", "ToPhase:Int32", "ToZone:Nullable<V3Zone>", "WorkbenchZone:Nullable<V3Zone>"],
            ["V3OrderJarRequirement"] = ["Count:Int32", "Operated:Boolean", "Type:V3JarType", "Zone:V3Zone"],
            ["V3OrderLiquidRequirement"] = ["Count:Int32", "Type:V3Liquid", "Zone:V3Zone"],
            ["V3OrderPreview"] = ["Actions:IReadOnlyList<V3OrderActionPreview>", "DetailCode:String", "ErrorCode:V3ErrorCode", "Feasible:Boolean", "JarRequirements:IReadOnlyList<V3OrderJarRequirement>", "LiquidConsumed:Int32", "LiquidRecovered:Int32", "LiquidRequirements:IReadOnlyList<V3OrderLiquidRequirement>", "LiquidTransferred:Int32", "Message:String", "PlannerCost:Int32", "Route:IReadOnlyList<V3Zone>", "SessionRevision:Int64", "TotalJars:Int32", "WorldVersion:Int32"],
            ["V3ResourceAddress"] = ["IsValid:Boolean", "Workbench:Nullable<V3WorkbenchId>", "Zone:Nullable<V3Zone>"],
            ["V3SchedulerRun"] = ["Blocked:Boolean", "Events:Int32", "Ticks:Int32"],
            ["V3SchedulerTick"] = ["Blocked:Boolean", "BlockReasons:IReadOnlyList<String>", "Events:Int32", "Pumped:Int32", "Waiting:Int32"],
            ["V3StateChangedEventArgs"] = ["Reason:String", "SchedulerTick:Int32", "SessionRevision:Int64", "WorldId:V3WorldId", "WorldVersion:Int32"],
            ["V3WorkbenchSnapshot"] = ["AcceptedLiquids:IReadOnlyList<V3Liquid>", "AvailableLiquidCount:Int32", "ExtraShapes:IReadOnlyList<String>", "Generation:Int32", "Id:V3WorkbenchId", "InstalledAt:Nullable<V3Zone>", "JarCapacity:Int32", "JarCount:Int32", "LiquidCapacity:Int32", "MainShapes:IReadOnlyList<String>", "PendingResultCount:Int32", "Queue:IReadOnlyList<V3WorkbenchQueueEntry>", "QueueCount:Int32", "ReservedLiquidCount:Int32", "StoredLiquidCount:Int32", "StoredLiquidType:V3Liquid"],
            ["V3WorldSnapshot"] = ["Executions:IReadOnlyList<V3ExecutionSnapshot>", "Id:V3WorldId", "IsFaulted:Boolean", "IsSealed:Boolean", "SchedulerTick:Int32", "SessionRevision:Int64", "Version:Int32", "Workbenches:IReadOnlyList<V3WorkbenchSnapshot>", "Zones:IReadOnlyList<V3ZoneSnapshot>", "ShapeCatalog:IReadOnlyList<V3ShapeDefinition>"],
            ["V3ZoneSnapshot"] = ["AcceptedLiquids:IReadOnlyList<V3Liquid>", "AvailableLiquidCount:Int32", "JarCapacity:Int32", "Jars:IReadOnlyList<V3JarSnapshot>", "LiquidCapacity:Int32", "LiquidStocks:IReadOnlyList<V3LiquidStock>", "Reservations:IReadOnlyList<V3Reservation>", "ReservedLiquidCount:Int32", "SlotGeneration:Int32", "StoredLiquidCount:Int32", "StoredLiquidType:V3Liquid", "Version:Int32", "WorkbenchId:Nullable<V3WorkbenchId>", "Zone:V3Zone"],
            ["V3CommitRecord"] = ["CommitId:Int64", "ExecutionId:Nullable<Int32>", "Facts:IReadOnlyList<String>", "MovementRegistrations:IReadOnlyList<V3MovementRegistration>", "SnapshotCaptureFailed:Boolean", "Transition:String", "Workbenches:IReadOnlyList<V3WorkbenchSnapshot>", "WorldId:V3WorldId", "WorldVersion:Int32", "Zones:IReadOnlyList<V3ZoneSnapshot>"],
            ["V3DeliveredJar"] = ["Id:V3JarId", "Liquid:V3Liquid", "Shape:String"],
            ["V3ExecutionJar"] = ["Id:V3JarId", "Liquid:V3Liquid", "Shape:String"],
            ["V3ExecutionJarMove"] = ["FromZone:String", "Id:V3JarId", "Liquid:V3Liquid", "Shape:String", "SourceIndex:Int32", "TargetIndex:Int32", "ToZone:String"],
            ["V3ExecutionJarChange"] = ["Id:V3JarId", "LiquidAfter:V3Liquid", "LiquidBefore:V3Liquid", "ShapeAfter:String", "ShapeBefore:String", "SlotIndex:Int32", "Zone:String"],
            ["V3ExecutionEvent"] = ["ActionCount:Int32", "ActionDescription:String", "ActionIndex:Int32", "CanRetry:Boolean", "Cost:Int32", "DeliveredJars:IReadOnlyList<V3DeliveredJar>", "Description:String", "ExecutionId:Nullable<Int32>", "FromZone:String", "Handle:V3ExecutionHandle", "JarChanges:IReadOnlyList<V3ExecutionJarChange>", "JarCount:Int32", "JarLockChanges:IReadOnlyList<V3ExecutionJarLockChange>", "JarMoves:IReadOnlyList<V3ExecutionJarMove>", "JarTransfer:V3ExecutionJarTransfer", "Jars:IReadOnlyList<V3ExecutionJar>", "Kind:String", "LiquidCount:Int32", "LiquidMove:V3ExecutionLiquidMove", "LiquidReservationChanges:IReadOnlyList<V3ExecutionLiquidReservationChange>", "QueueCancellationChanges:IReadOnlyList<V3ExecutionQueueCancellationChange>", "QueueResultConsumed:V3ExecutionQueueResultConsumption", "QueueResultProduced:V3ExecutionQueueResultProduction", "QueueEntryEnqueued:V3ExecutionQueueEntryEnqueue", "CommitId:Nullable<Int64>", "Sequence:Int32", "StageIndex:Int32", "StepChecks:IReadOnlyList<V3ExecutionStepCheck>", "StepStatus:String", "ToZone:String", "WorldId:Nullable<V3WorldId>"],
            ["V3ExecutionStepCheck"] = ["Actual:String", "Code:String", "Expected:String", "FailureReason:String", "Passed:Boolean", "Phase:String"],
            ["V3ExecutionJarTransfer"] = ["Moved:Int32", "Remaining:Int32", "Requested:Int32"],
            ["V3ExecutionLiquidMove"] = ["Moved:Int32", "Remaining:Int32", "Type:V3Liquid"],
            ["V3ExecutionLiquidReservationChange"] = ["Consumed:Int32", "Released:Int32", "Remaining:Int32", "Reserved:Int32", "Type:V3Liquid", "Zone:V3Zone"],
            ["V3ExecutionJarLockChange"] = ["ExecutionId:Nullable<Int32>", "Id:V3JarId", "PreviousExecutionId:Nullable<Int32>", "Zone:String"],
            ["V3ExecutionQueueCancellationChange"] = ["CancelledEntries:Int32", "CancelledItems:IReadOnlyList<V3ExecutionQueueEntryCancellation>", "DiscardedResults:Int32", "DiscardedResultItems:IReadOnlyList<V3ExecutionPendingResultDiscard>", "Zone:String"],
            ["V3ExecutionQueueEntryCancellation"] = ["ExecutionId:Int32", "JarId:V3JarId", "Operation:String"],
            ["V3ExecutionQueueEntryEnqueue"] = ["ExecutionId:Int32", "JarId:V3JarId", "Operation:String", "Position:Int32"],
            ["V3ExecutionPendingResultDiscard"] = ["Executed:Boolean", "ExecutionId:Int32", "FailureReason:String", "JarId:V3JarId", "Operation:String", "ProducedCommitId:Nullable<Int64>"],
            ["V3ExecutionQueueResultConsumption"] = ["CommitId:Nullable<Int64>", "ExecutionId:Int32", "JarId:V3JarId", "Operation:String"],
            ["V3ExecutionQueueResultProduction"] = ["AfterType:String", "BeforeType:String", "CommitId:Nullable<Int64>", "Executed:Boolean", "ExecutionId:Int32", "FailureReason:String", "JarId:V3JarId", "Operation:String", "ReservedLiquidConsumed:Int32"],
            ["V3LiquidStock"] = ["AvailableCount:Int32", "Count:Int32", "ReservedCount:Int32", "Type:V3Liquid"],
            ["V3Reservation"] = ["Count:Int32", "ExecutionId:Int32"],
            ["V3WorkbenchQueueEntry"] = ["ExecutionId:Int32", "JarExecutionId:Nullable<Int32>", "JarLiquid:V3Liquid", "JarShape:String", "Operation:String"],
        };

        foreach (var (typeName, expected) in expectedProperties)
        {
            var type = contracts.GetType($"AtbDuel.ResourceWorld.Contracts.{typeName}", throwOnError: true)!;
            Assert.Equal(expected.OrderBy(signature => signature, StringComparer.Ordinal), PublicPropertySignatures(type));
        }

        Assert.Equal(
            new[] { "None", "InvalidArgument", "NotFound", "NotInstalled", "NotFeasible", "RuleRejected", "Capacity", "WorldSealed", "ReentrantMutation", "WrongThread", "Disposed", "WorldFaulted", "InternalError" },
            Enum.GetNames(contracts.GetType("AtbDuel.ResourceWorld.Contracts.V3ErrorCode", throwOnError: true)!));
        Assert.Equal(
            new[] { "Created", "Locked", "Ready", "WaitingBench", "Operating", "Gate", "Delivered", "Aborted", "Failed", "Faulted" },
            Enum.GetNames(contracts.GetType("AtbDuel.ResourceWorld.Contracts.V3ExecutionState", throwOnError: true)!));
        Assert.Equal(
            new[] { "Gate", "WorkbenchOperation", "PhaseAdvance" },
            Enum.GetNames(contracts.GetType("AtbDuel.ResourceWorld.Contracts.V3OrderActionKind", throwOnError: true)!));
        Assert.Equal("1.0.0-preview.25",
            contracts.GetType("AtbDuel.ResourceWorld.Contracts.V3ApiVersion", throwOnError: true)!
                .GetField("Version", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue());
    }

    [Fact]
    public void ContractsPublicSurfaceIsStable()
    {
        Assert.Equal(
            new[]
            {
                "AtbDuel.ResourceWorld.Contracts.V3ApiVersion",
                "AtbDuel.ResourceWorld.Contracts.V3CommandResult",
                "AtbDuel.ResourceWorld.Contracts.V3CommitRecord",
                "AtbDuel.ResourceWorld.Contracts.V3DeliveredJar",
                "AtbDuel.ResourceWorld.Contracts.V3ErrorCode",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionEvent",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionHandle",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionJar",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionJarChange",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionJarLockChange",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionJarMove",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionJarTransfer",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionLiquidMove",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionLiquidReservationChange",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionPendingResultDiscard",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionQueueCancellationChange",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionQueueEntryCancellation",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionQueueEntryEnqueue",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionQueueResultConsumption",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionQueueResultProduction",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionSnapshot",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionState",
                "AtbDuel.ResourceWorld.Contracts.V3ExecutionStepCheck",
                "AtbDuel.ResourceWorld.Contracts.V3InitialJar",
                "AtbDuel.ResourceWorld.Contracts.V3JarId",
                "AtbDuel.ResourceWorld.Contracts.V3JarSnapshot",
                "AtbDuel.ResourceWorld.Contracts.V3JarType",
                "AtbDuel.ResourceWorld.Contracts.V3Liquid",
                "AtbDuel.ResourceWorld.Contracts.V3LiquidStock",
                "AtbDuel.ResourceWorld.Contracts.V3MovementRegistration",
                "AtbDuel.ResourceWorld.Contracts.V3OrderActionKind",
                "AtbDuel.ResourceWorld.Contracts.V3OrderActionPreview",
                "AtbDuel.ResourceWorld.Contracts.V3OrderJarRequirement",
                "AtbDuel.ResourceWorld.Contracts.V3OrderLiquidRequirement",
                "AtbDuel.ResourceWorld.Contracts.V3OrderPreview",
                "AtbDuel.ResourceWorld.Contracts.V3OrderRequest",
                "AtbDuel.ResourceWorld.Contracts.V3OrderType",
                "AtbDuel.ResourceWorld.Contracts.V3Reservation",
                "AtbDuel.ResourceWorld.Contracts.V3ResourceAddress",
                "AtbDuel.ResourceWorld.Contracts.V3SchedulerRun",
                "AtbDuel.ResourceWorld.Contracts.V3SchedulerTick",
                "AtbDuel.ResourceWorld.Contracts.V3ShapeDefinition",
                "AtbDuel.ResourceWorld.Contracts.V3StateChangedEventArgs",
                "AtbDuel.ResourceWorld.Contracts.V3WorkbenchDefinition",
                "AtbDuel.ResourceWorld.Contracts.V3WorkbenchId",
                "AtbDuel.ResourceWorld.Contracts.V3WorkbenchQueueEntry",
                "AtbDuel.ResourceWorld.Contracts.V3WorkbenchSnapshot",
                "AtbDuel.ResourceWorld.Contracts.V3WorldId",
                "AtbDuel.ResourceWorld.Contracts.V3WorldOptions",
                "AtbDuel.ResourceWorld.Contracts.V3WorldSnapshot",
                "AtbDuel.ResourceWorld.Contracts.V3Zone",
                "AtbDuel.ResourceWorld.Contracts.V3ZoneSnapshot",
            },
            PublicTypes("AtbDuel.ResourceWorld.Contracts"));
    }

    [Fact]
    public void RuntimePublicSurfaceIsStable()
    {
        Assert.Equal(
            new[] { "AtbDuel.ResourceWorld.Runtime.V3WorldSession" },
            PublicTypes("AtbDuel.ResourceWorld.Runtime"));
    }
}
