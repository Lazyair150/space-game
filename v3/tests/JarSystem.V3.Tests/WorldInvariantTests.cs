using JarSystem.V3.Core.Domain;
using JarSystem.V3.Core.Solving;
using Xunit;

namespace JarSystem.V3.Tests;

public sealed class WorldInvariantTests
{
    [Fact]
    public void ValidWorldHasNoProblems()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        world.Resource.AddJar(TestData.Jar("圆"));
        world.Main.AddJar(TestData.Jar("方"));
        world.Secondary.AddJar(TestData.Jar("三角"));

        Assert.Empty(WorldInvariants.Check(world));
    }

    [Fact]
    public void DetectsJarInTwoZones()
    {
        var world = new World(TestData.MainWorkbench(), TestData.Secondary());
        var jar = TestData.Jar("圆");
        world.Resource.AddJar(jar);
        world.Order.AddJar(jar);

        var problems = WorldInvariants.Check(world);

        Assert.Contains(problems, static problem => problem.Contains("同时在", StringComparison.Ordinal));
    }
}
