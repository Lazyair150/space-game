using System.Text.Json.Nodes;
using AtbDuel.Characters;
using Xunit;

namespace AtbDuel.Characters.Tests;

public sealed class ContentV26DefaultProducersTests
{
    private static string NextRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.Next.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate next/AtbDuel.Next.slnx from " + AppContext.BaseDirectory);
        }
    }

    private static string BaseJson => File.ReadAllText(Path.Combine(NextRoot, "content", "base.v2.json"));

    private static ContentPackV2 ParseOk(string json)
    {
        var parsed = ContentPackV2Codec.Parse(json);
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => $"{e.Code}@{e.Path}: {e.Message}")));
        return Assert.IsType<ContentPackV2>(parsed.Document);
    }

    private static void AssertError(string json, string expectedCode)
    {
        var parsed = ContentPackV2Codec.Parse(json);
        Assert.False(parsed.Ok);
        Assert.Contains(parsed.Errors, e => e.Code == expectedCode);
    }

    [Fact]
    public void Base_roles_default_to_one_empty_jar_and_one_loose_liquid_producer()
    {
        var document = ParseOk(BaseJson);
        var producers = document.ProducerLibrary.ToDictionary(p => p.DefinitionId);

        Assert.Equal(20, producers.Count);
        Assert.Equal(10, producers.Values.Count(p => p.OutputKind == ProducerOutputKind.EmptyJar));
        Assert.Equal(10, producers.Values.Count(p => p.OutputKind == ProducerOutputKind.Liquid));
        Assert.DoesNotContain(producers.Values, p => p.OutputKind == ProducerOutputKind.Jar);
        Assert.All(producers.Values.Where(p => p.OutputKind == ProducerOutputKind.EmptyJar), p =>
        {
            Assert.NotNull(p.Shape);
            Assert.Equal(LiquidKind.Empty, p.Liquid);
        });
        Assert.All(producers.Values.Where(p => p.OutputKind == ProducerOutputKind.Liquid), p =>
        {
            Assert.Null(p.Shape);
            Assert.True(LiquidSemantics.IsRoleLiquid(p.Liquid));
        });

        Assert.All(document.Roles.Where(role => role.World is not null), role =>
        {
            var world = role.World!;
            Assert.Equal(2, role.Defaults!.ProducerIds.Count);
            var empty = producers[role.Defaults.ProducerIds[0]];
            var liquid = producers[role.Defaults.ProducerIds[1]];
            Assert.Equal(ProducerOutputKind.EmptyJar, empty.OutputKind);
            Assert.Equal(world.Shape, empty.Shape);
            Assert.Equal(LiquidKind.Empty, empty.Liquid);
            Assert.Equal(ProducerOutputKind.Liquid, liquid.OutputKind);
            Assert.Null(liquid.Shape);
            Assert.Equal(world.Liquid, liquid.Liquid);
            Assert.Equal(empty.DefinitionId, world.Producer.DefinitionId);
        });

        Assert.All(document.Roles.Where(role => role.World is null), role =>
        {
            Assert.Empty(role.Defaults!.ProducerIds);
            Assert.Equal(string.Empty, role.Defaults!.WorkbenchId);
        });
    }

    [Fact]
    public void Legacy_single_producerId_is_read_as_a_one_item_default_list()
    {
        var root = JsonNode.Parse(BaseJson)!.AsObject();
        var defaults = root["roles"]![0]!["defaults"]!.AsObject();
        var legacyId = defaults["producerIds"]![0]!.GetValue<string>();
        defaults.Remove("producerIds");
        defaults["producerId"] = legacyId;

        var document = ParseOk(root.ToJsonString());
        var role = document.Roles[0];
        Assert.Equal([legacyId], role.Defaults!.ProducerIds);
        Assert.Equal(legacyId, role.World!.Producer.DefinitionId);
    }

    [Fact]
    public void Empty_jar_contract_and_default_producer_lists_are_validated()
    {
        var wrongLiquid = JsonNode.Parse(BaseJson)!.AsObject();
        wrongLiquid["producers"]!.AsArray()
            .First(p => p!["outputKind"]!.GetValue<string>() == "EmptyJar")!
            ["liquid"] = "Yin";
        AssertError(wrongLiquid.ToJsonString(), "producer.liquid.invalid");

        var missingShape = JsonNode.Parse(BaseJson)!.AsObject();
        missingShape["producers"]!.AsArray()
            .First(p => p!["outputKind"]!.GetValue<string>() == "EmptyJar")!
            .AsObject().Remove("shape");
        AssertError(missingShape.ToJsonString(), "producer.shape.required");

        var duplicateDefault = JsonNode.Parse(BaseJson)!.AsObject();
        var duplicate = duplicateDefault["roles"]![0]!["defaults"]!["producerIds"]!.AsArray();
        duplicate[1] = duplicate[0]!.GetValue<string>();
        AssertError(duplicateDefault.ToJsonString(), "role.default.producer.duplicate");

        var emptyDefaults = JsonNode.Parse(BaseJson)!.AsObject();
        emptyDefaults["roles"]![0]!["defaults"]!["producerIds"] = new JsonArray();
        AssertError(emptyDefaults.ToJsonString(), "role.default.producer.missing");

        var unknownDefault = JsonNode.Parse(BaseJson)!.AsObject();
        unknownDefault["roles"]![0]!["defaults"]!["producerIds"]![1] = "prod.missing";
        AssertError(unknownDefault.ToJsonString(), "role.default.producer.unknown");
    }

    [Fact]
    public void Domain_delivers_empty_jar_and_loose_liquid_with_explicit_events()
    {
        var factory = new FakeBackendFactory();
        using var domain = CharacterDomain.Create(
            DomainFixtures.Setup(accepted: [LiquidKind.Yin]),
            factory);
        var emptyJar = domain.CreateProducer(new ProducerModuleDefinition(
            "prod.empty",
            1,
            ProducerOutputKind.EmptyJar,
            1,
            2,
            DomainFixtures.Wood,
            LiquidKind.Empty));
        var liquid = domain.CreateProducer(new ProducerModuleDefinition(
            "prod.liquid",
            1,
            ProducerOutputKind.Liquid,
            1,
            2,
            null,
            LiquidKind.Yin));
        Assert.True(domain.Install(emptyJar.Id).Accepted);
        Assert.True(domain.Install(liquid.Id).Accepted);

        domain.OnWorldTickEnd(1);

        var delivered = domain.Events.OfType<ResourceDeliveredEvent>().ToArray();
        Assert.Equal(2, delivered.Length);
        var emptyEvent = delivered.Single(e => e.Module == emptyJar.Id);
        Assert.Equal((ProducerOutputKind.EmptyJar, DomainFixtures.Wood, LiquidKind.Empty, 1),
            (emptyEvent.OutputKind, emptyEvent.Shape, emptyEvent.Liquid, emptyEvent.Amount));
        var liquidEvent = delivered.Single(e => e.Module == liquid.Id);
        Assert.Equal((ProducerOutputKind.Liquid, (ShapeId?)null, LiquidKind.Yin, 1),
            (liquidEvent.OutputKind, liquidEvent.Shape, liquidEvent.Liquid, liquidEvent.Amount));
        var resource = domain.CaptureResource();
        Assert.Equal(1, resource.JarCount);
        Assert.Equal(1, Assert.Single(resource.LiquidStocks).Count);
    }
}
