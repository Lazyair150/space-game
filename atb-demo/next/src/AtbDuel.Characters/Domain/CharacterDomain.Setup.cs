namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    private static CharacterDomainSetup FreezeSetup(CharacterDomainSetup setup)
    {
        var role = setup.Role;
        var world = role.World is null
            ? null
            : role.World with
            {
                Workbench = role.World.Workbench with
                {
                    MainShapes = FreezeList(role.World.Workbench.MainShapes),
                    ExtraShapes = FreezeList(role.World.Workbench.ExtraShapes),
                    AcceptedLiquids = FreezeList(role.World.Workbench.AcceptedLiquids),
                },
            };
        var defaults = role.Defaults is null
            ? null
            : role.Defaults with
            {
                ProducerIds = FreezeList(role.Defaults.ProducerIds),
                ArmorIds = role.Defaults.ArmorIds is null ? null : FreezeList(role.Defaults.ArmorIds),
            };
        var frozenRole = role with
        {
            WeaponCategories = FreezeList(role.WeaponCategories),
            ChannelResistanceBasisPoints = role.ChannelResistanceBasisPoints is null
                ? null
                : FreezeList(role.ChannelResistanceBasisPoints),
            World = world,
            Defaults = defaults,
        };

        return setup with
        {
            Role = frozenRole,
            ResourceAcceptedLiquids = FreezeList(setup.ResourceAcceptedLiquids),
            InitialJars = setup.InitialJars is null ? null : FreezeList(setup.InitialJars),
        };
    }

    private static IReadOnlyList<T> FreezeList<T>(IReadOnlyList<T>? values)
        => values is null ? null! : Array.AsReadOnly(values.ToArray());

    private static ProducerModuleDefinition FreezeDefinition(ProducerModuleDefinition definition)
        => definition with { };

    private static WorkbenchModuleDefinition FreezeDefinition(WorkbenchModuleDefinition definition)
        => definition with
        {
            MainShapes = FreezeList(definition.MainShapes),
            ExtraShapes = FreezeList(definition.ExtraShapes),
            AcceptedLiquids = FreezeList(definition.AcceptedLiquids),
        };

    private static OrderModuleDefinition FreezeDefinition(OrderModuleDefinition definition)
        => definition with
        {
            Requirements = FreezeList(definition.Requirements),
        };

    private static void ValidateSetup(CharacterDomainSetup setup)
    {
        if (setup.Shapes is null) throw new ArgumentException("Shape catalog is required.");
        if (setup.Role is null) throw new ArgumentException("Role core is required.");
        if (setup.Role.World is null) throw new ArgumentException("A character domain requires a role with a resource world construct.");
        EnsureValid(ContentValidation.Validate(setup.Role, setup.Shapes));
        if (setup.ResourceJarCapacity <= 0 || setup.ResourceLiquidCapacity <= 0)
        {
            throw new ArgumentException("Resource zone capacities must be positive.");
        }

        if (setup.ResourceAcceptedLiquids is null || setup.ResourceAcceptedLiquids.Count == 0)
        {
            throw new ArgumentException("Resource accepted liquids must be non-empty.");
        }

        var seen = new HashSet<LiquidKind>();
        foreach (var liquid in setup.ResourceAcceptedLiquids)
        {
            if (!LiquidSemantics.IsRoleLiquid(liquid) || !seen.Add(liquid))
            {
                throw new ArgumentException("Resource accepted liquids must be unique Yin/Yang values.");
            }
        }

        if (setup.InitialResourceLiquidCount < 0 || setup.InitialResourceLiquidCount > setup.ResourceLiquidCapacity)
        {
            throw new ArgumentException("Initial resource liquid count is out of range.");
        }

        if (!LiquidSemantics.IsValidJarLiquid(setup.InitialResourceLiquid))
        {
            throw new ArgumentException("Initial resource liquid kind is invalid.");
        }

        if (setup.InitialResourceLiquidCount > 0 &&
            (!LiquidSemantics.IsRoleLiquid(setup.InitialResourceLiquid) || !seen.Contains(setup.InitialResourceLiquid)))
        {
            throw new ArgumentException("Initial resource liquid must be an accepted Yin/Yang liquid.");
        }

        var initialJars = setup.InitialJars ?? [];
        if (initialJars.Count > setup.ResourceJarCapacity)
            throw new ArgumentException("Initial JAR inventory exceeds resource-zone jar capacity.");
        foreach (var jar in initialJars)
        {
            if (jar is null || !setup.Shapes.Contains(jar.Shape) || !LiquidSemantics.IsValidJarLiquid(jar.Liquid))
                throw new ArgumentException("Initial JAR inventory contains an unknown shape or invalid liquid state.");
            if (jar.Liquid != LiquidKind.Empty && !seen.Contains(jar.Liquid))
                throw new ArgumentException("Initial JAR liquid must be accepted by the character resource zone.");
        }
    }

    private static void EnsureValid(IReadOnlyList<ContentError> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        throw new ArgumentException(string.Join("; ", errors.Select(e => e.Code + " @" + e.Path + ": " + e.Message)));
    }
}
