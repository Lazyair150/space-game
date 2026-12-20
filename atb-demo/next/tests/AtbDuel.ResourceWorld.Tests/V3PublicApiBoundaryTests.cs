using System.Reflection;
using AtbDuel.ResourceWorld.Contracts;
using AtbDuel.ResourceWorld.Runtime;
using Xunit;

namespace AtbDuel.ResourceWorld.Tests;

public sealed class V3PublicApiBoundaryTests
{
    [Fact]
    public void CoreAssemblyExportsNoPublicTypes()
    {
        var exported = Assembly.Load("AtbDuel.ResourceWorld.Core").GetExportedTypes();

        Assert.Empty(exported);
    }

    [Fact]
    public void ContractsAssemblyDoesNotReferenceCore()
    {
        var references = typeof(V3ApiVersion).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(
            references,
            assembly => assembly.Name == "AtbDuel.ResourceWorld.Core");
    }

    [Fact]
    public void PublicRuntimeAndContractsSignaturesDoNotExposeCoreTypes()
    {
        var exposedTypes = new HashSet<Type>();
        CollectPublicSurface(typeof(V3WorldSession).Assembly, exposedTypes);
        CollectPublicSurface(typeof(V3ApiVersion).Assembly, exposedTypes);

        Assert.DoesNotContain(
            exposedTypes,
            type => type.Namespace?.StartsWith("AtbDuel.ResourceWorld.Core", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ProjectReferencesFollowTheEmbeddedLayerDirection()
    {
        static HashSet<string> ProjectReferences(string assemblyName) =>
            Assembly.Load(assemblyName).GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(name => name.StartsWith("AtbDuel.ResourceWorld.", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal);

        var contracts = ProjectReferences("AtbDuel.ResourceWorld.Contracts");
        var core = ProjectReferences("AtbDuel.ResourceWorld.Core");
        var runtime = ProjectReferences("AtbDuel.ResourceWorld.Runtime");

        Assert.Empty(contracts);
        Assert.Empty(core);
        Assert.Contains("AtbDuel.ResourceWorld.Contracts", runtime);
        Assert.Contains("AtbDuel.ResourceWorld.Core", runtime);
    }

    private static void CollectPublicSurface(Assembly assembly, HashSet<Type> collected)
    {
        const BindingFlags flags =
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly;

        foreach (var type in assembly.GetExportedTypes())
        {
            AddType(type, collected);

            foreach (var constructor in type.GetConstructors(flags))
            {
                foreach (var parameter in constructor.GetParameters())
                    AddType(parameter.ParameterType, collected);
            }

            foreach (var method in type.GetMethods(flags))
            {
                AddType(method.ReturnType, collected);
                foreach (var parameter in method.GetParameters())
                    AddType(parameter.ParameterType, collected);
            }

            foreach (var property in type.GetProperties(flags))
            {
                AddType(property.PropertyType, collected);
                foreach (var parameter in property.GetIndexParameters())
                    AddType(parameter.ParameterType, collected);
            }

            foreach (var eventInfo in type.GetEvents(flags))
                AddType(eventInfo.EventHandlerType, collected);

            foreach (var field in type.GetFields(flags))
                AddType(field.FieldType, collected);
        }
    }

    private static void AddType(Type? type, HashSet<Type> collected)
    {
        if (type is null || !collected.Add(type))
            return;

        if (type.HasElementType)
            AddType(type.GetElementType(), collected);

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
                AddType(argument, collected);
        }
    }
}
