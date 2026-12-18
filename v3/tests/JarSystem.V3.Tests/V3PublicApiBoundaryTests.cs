using System.Reflection;
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class V3PublicApiBoundaryTests
{
    [Fact]
    public void CoreAssemblyExportsNoPublicTypes()
    {
        var exported = Assembly.Load("JarSystem.V3.Core").GetExportedTypes();

        Assert.Empty(exported);
    }

    [Fact]
    public void ContractsAssemblyDoesNotReferenceCore()
    {
        var references = typeof(V3ApiVersion).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(
            references,
            assembly => assembly.Name == "JarSystem.V3.Core");
    }

    [Fact]
    public void PublicRuntimeAndContractsSignaturesDoNotExposeCoreTypes()
    {
        var exposedTypes = new HashSet<Type>();
        CollectPublicSurface(typeof(V3WorldSession).Assembly, exposedTypes);
        CollectPublicSurface(typeof(V3ApiVersion).Assembly, exposedTypes);

        Assert.DoesNotContain(
            exposedTypes,
            type => type.Namespace?.StartsWith("JarSystem.V3.Core", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ProjectReferencesFollowTheV3LayerDirection()
    {
        static HashSet<string> ProjectReferences(string assemblyName) =>
            Assembly.Load(assemblyName).GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(name => name.StartsWith("JarSystem.V3.", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal);

        var contracts = ProjectReferences("JarSystem.V3.Contracts");
        var core = ProjectReferences("JarSystem.V3.Core");
        var runtime = ProjectReferences("JarSystem.V3.Runtime");
        var web = ProjectReferences("JarSystem.V3.Web");

        Assert.Empty(contracts);
        Assert.Empty(core);
        Assert.Contains("JarSystem.V3.Contracts", runtime);
        Assert.Contains("JarSystem.V3.Core", runtime);
        Assert.DoesNotContain("JarSystem.V3.Web", runtime);
        Assert.Contains("JarSystem.V3.Contracts", web);
        Assert.Contains("JarSystem.V3.Runtime", web);
        Assert.DoesNotContain("JarSystem.V3.Core", web);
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
