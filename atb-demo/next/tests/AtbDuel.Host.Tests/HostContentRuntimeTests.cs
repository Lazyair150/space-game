using System.Text.Json.Nodes;
using AtbDuel.Characters;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class HostContentRuntimeTests
{
    [Fact]
    public void Host_admits_the_base_v2_pack_and_reports_its_validated_identity()
    {
        var root = RepoRoot();
        var hostRoot = Path.Combine(root, "src", "AtbDuel.Host");
        var packPath = Path.Combine(root, "content", "base.v2.json");

        var runtime = HostContentRuntime.Load(hostRoot);
        var parsed = ContentPackV2Codec.Parse(File.ReadAllText(packPath));

        Assert.Equal("2.12.0", runtime.Document.ContentVersion);
        Assert.Equal("base", runtime.Document.PackId);
        Assert.Equal("2.12.0", runtime.Document.Version);
        Assert.Equal(11, runtime.Document.Roles.Count);
        Assert.Equal(20, ContentBalanceAnalyzer.DistinctProducers(runtime.Document.Pack).Count);
        Assert.Equal(3, ContentBalanceAnalyzer.DistinctWorkbenches(runtime.Document.Pack).Count);
        Assert.Equal(12, ContentBalanceAnalyzer.DistinctOrders(runtime.Document.Pack).Count);
        Assert.Equal(7, runtime.Document.WeaponCategories.Count);
        Assert.Equal(22, runtime.Document.Weapons.Count);
        Assert.Equal(22, runtime.Document.Skills.Count);
        Assert.True(parsed.Ok);
        Assert.NotNull(parsed.Document);
        Assert.Equal(ContentPackV2Codec.ComputeHash(parsed.Document!), runtime.ContentHash);
        Assert.Matches("^[0-9a-f]{64}$", runtime.ContentHash);
        Assert.Equal(11, runtime.ToMeta().RoleCount);
    }

    [Fact]
    public void Host_fails_closed_for_a_missing_pack_or_malformed_or_unsupported_content()
    {
        var temp = Directory.CreateDirectory(
            Path.Combine(AppContext.BaseDirectory, "host-content-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var missing = Path.Combine(temp.FullName, "missing.json");
            var missingFailure = Assert.Throws<InvalidOperationException>(
                () => HostContentRuntime.Load(temp.FullName, missing));
            Assert.Contains("could not be read", missingFailure.Message, StringComparison.Ordinal);
            Assert.Contains("No embedded fallback", missingFailure.Message, StringComparison.Ordinal);

            var malformed = Path.Combine(temp.FullName, "malformed.json");
            File.WriteAllText(malformed, "{ not-json");
            var malformedFailure = Assert.Throws<InvalidOperationException>(
                () => HostContentRuntime.Load(temp.FullName, malformed));
            Assert.Contains("is invalid", malformedFailure.Message, StringComparison.Ordinal);

            var root = RepoRoot();
            var baseText = File.ReadAllText(Path.Combine(root, "content", "base.v2.json"));
            var node = JsonNode.Parse(baseText)!.AsObject();
            node["contentVersion"] = "9.9.9";
            var unsupported = Path.Combine(temp.FullName, "unsupported.json");
            File.WriteAllText(unsupported, node.ToJsonString());
            var unsupportedFailure = Assert.Throws<InvalidOperationException>(
                () => HostContentRuntime.Load(temp.FullName, unsupported));
            Assert.Contains("contentVersion", unsupportedFailure.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AtbDuel.Next.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate next/AtbDuel.Next.slnx from " + AppContext.BaseDirectory);
    }
}
