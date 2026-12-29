using AtbDuel.Characters;

namespace AtbDuel.Characters.Tests;

internal static class DomainFixtures
{
    public static readonly ShapeCatalog Shapes = ShapeCatalog.Default;

    public static ShapeId Wood => new("wood");
    public static ShapeId Fire => new("fire");
    public static ShapeId Earth => new("earth");
    public static ShapeId Metal => new("metal");
    public static ShapeId Water => new("water");

    public static RoleCoreDefinition Role(
        string id = "role-wood",
        ShapeId? shape = null,
        LiquidKind liquid = LiquidKind.Yin,
        int capacity = 3,
        int baseTick = 2,
        int maxHp = 10)
        => new(id, "角色-" + id, maxHp, baseTick, ["blade"], RoleWorld(shape ?? Wood, liquid, capacity), "角色牌-" + id);

    public static RoleWorldConstructDefinition RoleWorld(ShapeId shape, LiquidKind liquid, int capacity)
        => new(
            shape,
            liquid,
            capacity,
            Producer(shape.Value, liquid),
            Workbench());

    public static CharacterDomainSetup Setup(
        CharacterDomainId? id = null,
        RoleCoreDefinition? role = null,
        ShapeCatalog? shapes = null,
        IReadOnlyList<LiquidKind>? accepted = null,
        int? jarCapacity = null,
        int? liquidCapacity = null,
        LiquidKind initialLiquid = LiquidKind.Empty,
        int initialCount = 0,
        IReadOnlyList<CharacterInitialJar>? initialJars = null)
        => CharacterDomainSetup.ForRole(
            id ?? new CharacterDomainId(1),
            role ?? Role(),
            shapes ?? Shapes,
            accepted,
            jarCapacity,
            liquidCapacity,
            initialLiquid,
            initialCount,
            initialJars);

    public static ProducerModuleDefinition Producer(
        string shape = "wood",
        LiquidKind liquid = LiquidKind.Yin,
        int interval = 2,
        int amount = 2,
        int buffer = 3,
        string id = "prod")
        => new(id, interval, ProducerOutputKind.Jar, amount, buffer, new ShapeId(shape), liquid);

    public static ProducerModuleDefinition LiquidProducer(
        LiquidKind liquid = LiquidKind.Yang,
        int interval = 1,
        int amount = 1,
        int buffer = 2,
        string id = "prod-liquid")
        => new(id, interval, ProducerOutputKind.Liquid, amount, buffer, null, liquid);

    public static WorkbenchModuleDefinition Workbench(
        WorkbenchSlot slot = WorkbenchSlot.Main,
        string id = "wb",
        params ShapeId[] shapes)
        => new(
            id,
            slot,
            6,
            6,
            shapes.Length == 0 ? [Wood] : shapes,
            [],
            [LiquidKind.Yin, LiquidKind.Yang],
            LiquidKind.Yin,
            0);

    public static OrderModuleDefinition Order(
        string id = "order",
        params (string Shape, LiquidKind Liquid, int Count)[] requirements)
    {
        IReadOnlyList<OrderRequirement> list = requirements.Length == 0
            ? [new OrderRequirement(Wood, LiquidKind.Yin, 1)]
            : requirements.Select(r => new OrderRequirement(new ShapeId(r.Shape), r.Liquid, r.Count)).ToArray();
        return new OrderModuleDefinition(id, OrderType.A, list);
    }
}

internal sealed class FakeDomainBackend : ICharacterDomainBackend, ICharacterDomainResourceTransferBackend
{
    private readonly CharacterDomainSetup _setup;
    private readonly HashSet<LiquidKind> _acceptedLiquids;
    private readonly HashSet<ShapeId> _shapes;
    private readonly Dictionary<(ShapeId Shape, LiquidKind Liquid), int> _jars = [];
    private readonly Dictionary<LiquidKind, int> _liquids = [];
    private readonly Dictionary<BackendModuleHandle, WorkbenchSlot> _workbenches = [];
    private readonly HashSet<WorkbenchSlot> _occupiedSlots = [];
    private int _version;

    public FakeDomainBackend(CharacterDomainBackendSpec spec)
    {
        _setup = spec.Setup;
        _acceptedLiquids = [.. spec.Setup.ResourceAcceptedLiquids];
        _shapes = spec.Shapes.Shapes.Select(s => s.Id).ToHashSet();
        if (spec.Setup.InitialResourceLiquidCount > 0)
        {
            _liquids[spec.Setup.InitialResourceLiquid] = spec.Setup.InitialResourceLiquidCount;
        }
    }

    public string BackendId => "fake";

    public bool FailWorkbenchInstall { get; set; }

    public bool ThrowDuringResourceTransfer { get; set; }

    public OrderMacroOutcome NextOrderOutcome { get; set; } = OrderMacroOutcome.Delivered;

    public int OrderExecuteCalls { get; private set; }

    public bool Disposed { get; private set; }

    public int Version => _version;

    public ResourceView CaptureResource()
    {
        var stocks = _liquids
            .Where(p => p.Value > 0)
            .OrderBy(p => (int)p.Key)
            .Select(p => new ResourceLiquidStockView(p.Key, p.Value, p.Value))
            .ToArray();
        return new ResourceView(
            _version,
            _jars.Values.Sum(),
            _setup.ResourceJarCapacity,
            _setup.ResourceLiquidCapacity,
            stocks);
    }

    public bool AddLiquid(LiquidKind liquid, int count)
    {
        if (count <= 0 || !LiquidSemantics.IsRoleLiquid(liquid) || !_acceptedLiquids.Contains(liquid))
        {
            return false;
        }

        var current = _liquids.GetValueOrDefault(liquid);
        if (current + count > _setup.ResourceLiquidCapacity)
        {
            return false;
        }

        _liquids[liquid] = current + count;
        _version++;
        return true;
    }

    public bool AddJar(ShapeId shape, LiquidKind liquid)
    {
        if (!_shapes.Contains(shape) || !LiquidSemantics.IsValidJarLiquid(liquid))
        {
            return false;
        }

        if (_jars.Values.Sum() >= _setup.ResourceJarCapacity)
        {
            return false;
        }

        var key = (shape, liquid);
        _jars[key] = _jars.GetValueOrDefault(key) + 1;
        _version++;
        return true;
    }

    public BackendModuleInstallResult InstallWorkbench(WorkbenchModuleDefinition definition)
    {
        if (FailWorkbenchInstall)
        {
            return new BackendModuleInstallResult(false, null, "InjectedFailure");
        }

        if (!_occupiedSlots.Add(definition.Slot))
        {
            return new BackendModuleInstallResult(false, null, "SlotOccupied");
        }

        var handle = BackendModuleHandle.New();
        _workbenches[handle] = definition.Slot;
        _version++;
        return new BackendModuleInstallResult(true, handle, null);
    }

    public bool RemoveWorkbench(BackendModuleHandle handle)
    {
        if (!_workbenches.Remove(handle, out var slot))
        {
            return false;
        }

        _occupiedSlots.Remove(slot);
        _version++;
        return true;
    }

    public OrderPreviewView PreviewOrder(OrderModuleDefinition definition)
    {
        var feasible = true;
        var total = 0;
        foreach (var requirement in definition.Requirements)
        {
            total += requirement.Count;
            if (_jars.GetValueOrDefault((requirement.Shape, requirement.Liquid)) < requirement.Count)
            {
                feasible = false;
            }
        }

        return new OrderPreviewView(feasible, feasible ? null : "NotFeasible", total, total, _version);
    }

    public OrderExecutionView ExecuteOrder(OrderModuleDefinition definition, int maxSchedulerTicks)
    {
        OrderExecuteCalls++;
        var preview = PreviewOrder(definition);
        if (NextOrderOutcome != OrderMacroOutcome.Delivered)
        {
            return new OrderExecutionView(NextOrderOutcome, NextOrderOutcome.ToString(), 0, preview.TotalJars, 0, 0);
        }
        if (!preview.Feasible)
        {
            return new OrderExecutionView(OrderMacroOutcome.NotStarted, "NotFeasible", 0, preview.TotalJars, 0, 0);
        }

        foreach (var requirement in definition.Requirements)
        {
            var key = (requirement.Shape, requirement.Liquid);
            _jars[key] -= requirement.Count;
        }

        _version++;
        return new OrderExecutionView(
            OrderMacroOutcome.Delivered,
            null,
            preview.TotalJars,
            preview.TotalJars,
            preview.TotalJars * 2,
            preview.PlannerCost);
    }

    public ResourceTransferAttempt ExecuteResourceTransfer(ICharacterDomainBackend target)
    {
        if (target is not FakeDomainBackend targetBackend)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        if (!ThrowDuringResourceTransfer)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        // Simulate a cross-world macro that commits a source-side version change and
        // a target-side resource mutation before the adapter throws.
        _version++;
        targetBackend.AddJar(DomainFixtures.Wood, LiquidKind.Yin);
        throw new InvalidOperationException("Injected failure after partial resource transfer.");
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeBackendFactory : ICharacterDomainBackendFactory
{
    public FakeDomainBackend? Last { get; private set; }

    public CharacterDomainBackendSpec? LastSpec { get; private set; }

    public ICharacterDomainBackend Create(CharacterDomainBackendSpec spec)
    {
        LastSpec = spec;
        Last = new FakeDomainBackend(spec);
        return Last;
    }
}
