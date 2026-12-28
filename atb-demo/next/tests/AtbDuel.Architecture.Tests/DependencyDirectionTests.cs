using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace AtbDuel.Architecture.Tests;

/// <summary>
/// Enforces ADR-0006 dependency direction on the next solution.
/// New projects/references must be registered in <see cref="Allowed"/> deliberately
/// (and in the ADR) before this test passes.
/// </summary>
public sealed class DependencyDirectionTests
{
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        ["AtbDuel.Kernel"] = [],
        ["AtbDuel.Contracts"] = [],
        ["AtbDuel.Characters"] = [],
        ["AtbDuel.V3Integration"] = ["AtbDuel.Characters", "AtbDuel.ResourceWorld.Runtime", "AtbDuel.ResourceWorld.Contracts"],
        ["AtbDuel.ResourceWorld.Contracts"] = [],
        ["AtbDuel.ResourceWorld.Core"] = [],
        ["AtbDuel.ResourceWorld.Runtime"] = ["AtbDuel.ResourceWorld.Contracts", "AtbDuel.ResourceWorld.Core"],
        ["AtbDuel.Transport"] = ["AtbDuel.Contracts"],
        ["AtbDuel.Authority"] = ["AtbDuel.Contracts", "AtbDuel.Kernel", "AtbDuel.Characters", "AtbDuel.Transport"],
        ["AtbDuel.Host"] = ["AtbDuel.Contracts", "AtbDuel.Authority", "AtbDuel.Characters", "AtbDuel.V3Integration"],
        ["AtbDuel.Architecture.Tests"] = ["AtbDuel.Kernel", "AtbDuel.Contracts"],
        ["AtbDuel.Contracts.Tests"] = ["AtbDuel.Contracts"],
        ["AtbDuel.Kernel.Tests"] = ["AtbDuel.Kernel", "AtbDuel.Contracts"],
        ["AtbDuel.Characters.Tests"] = ["AtbDuel.Characters", "AtbDuel.V3Integration"],
        ["AtbDuel.Integration.Tests"] = ["AtbDuel.Kernel", "AtbDuel.Characters", "AtbDuel.V3Integration"],
        ["AtbDuel.Authority.Tests"] = ["AtbDuel.Authority", "AtbDuel.Transport", "AtbDuel.Contracts", "AtbDuel.Characters", "AtbDuel.V3Integration"],
        ["AtbDuel.Scale.Tests"] = ["AtbDuel.Authority", "AtbDuel.Contracts", "AtbDuel.Characters", "AtbDuel.V3Integration"],
        ["AtbDuel.V3Compatibility.Tests"] = ["AtbDuel.Characters", "AtbDuel.V3Integration", "AtbDuel.ResourceWorld.Contracts", "AtbDuel.ResourceWorld.Runtime"],
        ["AtbDuel.ResourceWorld.Tests"] = ["AtbDuel.ResourceWorld.Contracts", "AtbDuel.ResourceWorld.Core", "AtbDuel.ResourceWorld.Runtime"],
        ["AtbDuel.Host.Tests"] = ["AtbDuel.Host", "AtbDuel.Contracts"],
        ["AtbDuel.ContentTool"] = ["AtbDuel.Characters"],
    };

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

    [Fact]
    public void Projects_and_project_references_follow_adr_0006()
    {
        var root = NextRoot;
        var csprojs = Directory
            .EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(csprojs);
        var violations = new List<string>();
        foreach (var csproj in csprojs)
        {
            var projectName = Path.GetFileNameWithoutExtension(csproj);
            if (!Allowed.TryGetValue(projectName, out var allowedRefs))
            {
                violations.Add($"{projectName}: project is not registered in ADR-0006 dependency policy");
                continue;
            }

            var doc = XDocument.Load(csproj);
            foreach (var reference in doc.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value;
                if (string.IsNullOrWhiteSpace(include))
                {
                    violations.Add($"{projectName}: ProjectReference without Include");
                    continue;
                }

                var normalizedInclude = include
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                var targetPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(csproj)!, normalizedInclude));
                var targetName = Path.GetFileNameWithoutExtension(targetPath);
                if (!allowedRefs.Contains(targetName, StringComparer.Ordinal))
                {
                    violations.Add($"{projectName}: forbidden reference to {targetName}");
                    continue;
                }

                if (!targetPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    violations.Add($"{projectName}: project reference escapes the next solution root: {include}");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Kernel_exposes_no_public_types()
    {
        var assembly = Assembly.Load("AtbDuel.Kernel");
        var exported = assembly.GetExportedTypes();
        Assert.Empty(exported);
    }

    [Fact]
    public void Kernel_and_contracts_do_not_reference_characters_or_v3()
    {
        var root = NextRoot;
        foreach (var project in new[] { "src/AtbDuel.Kernel/AtbDuel.Kernel.csproj", "src/AtbDuel.Contracts/AtbDuel.Contracts.csproj" })
        {
            var doc = XDocument.Load(Path.Combine(root, project));
            Assert.Empty(doc.Descendants("ProjectReference"));
        }
    }

    [Fact]
    public void Solution_contains_kernel_contracts_characters_v3_and_test_projects()
    {
        var slnx = File.ReadAllText(Path.Combine(NextRoot, "AtbDuel.Next.slnx"));
        Assert.Contains("src/AtbDuel.Kernel/AtbDuel.Kernel.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.Contracts/AtbDuel.Contracts.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.Characters/AtbDuel.Characters.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.V3Integration/AtbDuel.V3Integration.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.Transport/AtbDuel.Transport.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.Authority/AtbDuel.Authority.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.Host/AtbDuel.Host.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Architecture.Tests/AtbDuel.Architecture.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Contracts.Tests/AtbDuel.Contracts.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Kernel.Tests/AtbDuel.Kernel.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Characters.Tests/AtbDuel.Characters.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Integration.Tests/AtbDuel.Integration.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Authority.Tests/AtbDuel.Authority.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.ResourceWorld.Contracts/AtbDuel.ResourceWorld.Contracts.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.ResourceWorld.Core/AtbDuel.ResourceWorld.Core.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/AtbDuel.ResourceWorld.Runtime/AtbDuel.ResourceWorld.Runtime.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.ResourceWorld.Tests/AtbDuel.ResourceWorld.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Scale.Tests/AtbDuel.Scale.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.V3Compatibility.Tests/AtbDuel.V3Compatibility.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tests/AtbDuel.Host.Tests/AtbDuel.Host.Tests.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("tools/AtbDuel.ContentTool/AtbDuel.ContentTool.csproj", slnx, StringComparison.Ordinal);
    }

    [Fact]
    public void Embedded_at_tick_does_not_reference_v3_web_supply_engine()
    {
        var root = NextRoot;
        var violations = new List<string>();
        foreach (var csproj in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
                     .Where(p => !IsBuildOutput(p)))
        {
            var doc = XDocument.Load(csproj);
            foreach (var reference in doc.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value ?? "";
                if (include.Contains("JarSystem.V3.Web", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{Path.GetRelativePath(root, csproj)} references the v3 Web supply host");
                }
            }
        }

        foreach (var folder in new[] { "src", "tools" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var source in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                         .Where(p => !IsBuildOutput(p)))
            {
                var text = File.ReadAllText(source);
                if (text.Contains("ResourceSupplyEngine", StringComparison.Ordinal)
                    || text.Contains("JarSystem.V3.Web", StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetRelativePath(root, source)} mentions the v3 Web supply engine");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Runtime_action_selection_reads_pushed_sources_not_a_category_table()
    {
        var kernelActions = Path.Combine(NextRoot, "src", "AtbDuel.Kernel", "Actions");
        foreach (var file in new[] { "ActionContext.cs", "ActionPipeline.cs" })
        {
            var text = File.ReadAllText(Path.Combine(kernelActions, file));
            Assert.DoesNotContain("_skills", text, StringComparison.Ordinal);
            Assert.DoesNotContain(".CategoryId", text, StringComparison.Ordinal);
        }

        // Skill ids are explicit grants on each weapon instance. Category is descriptive
        // metadata only and must not be used as a skill lookup key anywhere in Kernel runtime.
        var match = File.ReadAllText(Path.Combine(NextRoot, "src", "AtbDuel.Kernel", "KernelMatch.cs"));
        Assert.DoesNotContain(".CategoryId", match, StringComparison.Ordinal);
        Assert.DoesNotContain("_skills.TryGetValue(weapon.Profile.CategoryId", match, StringComparison.Ordinal);

        var candidates = File.ReadAllText(Path.Combine(
            NextRoot, "src", "AtbDuel.Authority", "AuthorityActionCandidates.cs"));
        Assert.DoesNotContain("CategoryId", candidates, StringComparison.Ordinal);
        // _setup.Skills is the shared skill-definition dictionary used to resolve concrete skill
        // instances' explicit Lv.1/2/3 tiers; it is never a category-based action lookup key.
        Assert.DoesNotContain(".Category", candidates, StringComparison.Ordinal);
        Assert.Contains("simulation.Sources", candidates, StringComparison.Ordinal);
        Assert.Contains("source.Skill", candidates, StringComparison.Ordinal);
        Assert.DoesNotContain("source.WeaponSkill", candidates, StringComparison.Ordinal);
    }

    [Fact]
    public void Order_candidates_read_the_preview_domain_set_and_dispose_it()
    {
        var candidates = File.ReadAllText(Path.Combine(
            NextRoot, "src", "AtbDuel.Authority", "AuthorityActionCandidates.cs"));
        Assert.Contains("_orderBridge.ActiveDomains", candidates, StringComparison.Ordinal);
        Assert.Contains("_orderBridge.BeginPreviewSimulation()", candidates, StringComparison.Ordinal);
        Assert.Contains("_orderBridge.EndPreviewSimulation()", candidates, StringComparison.Ordinal);
        Assert.DoesNotContain("TryResolveOrderCandidate(simulation.ActorId", candidates, StringComparison.Ordinal);

        var domain = File.ReadAllText(Path.Combine(
            NextRoot, "src", "AtbDuel.Characters", "Domain", "CharacterDomain.cs"));
        Assert.Contains("RefreshMonitors(MonitorRefreshReason.ResourceTransferred", domain, StringComparison.Ordinal);
    }


    [Fact]
    public void Authority_does_not_reference_or_select_the_v3_adapter()
    {
        var root = NextRoot;
        var project = File.ReadAllText(Path.Combine(root, "src", "AtbDuel.Authority", "AtbDuel.Authority.csproj"));
        Assert.DoesNotContain("V3Integration", project, StringComparison.Ordinal);

        var authorityRoot = Path.Combine(root, "src", "AtbDuel.Authority");
        var violations = Directory.EnumerateFiles(authorityRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .SelectMany(path => File.ReadAllLines(path)
                .Select((line, index) => (path, line, index)))
            .Where(item => item.line.Contains("AtbDuel.V3Integration", StringComparison.Ordinal)
                || item.line.Contains("V3DomainBackendFactory", StringComparison.Ordinal))
            .Select(item => $"{Path.GetRelativePath(root, item.path)}:{item.index + 1}: {item.line}")
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void Host_composition_root_registers_the_real_v3_backend()
    {
        var root = NextRoot;
        var project = File.ReadAllText(Path.Combine(root, "src", "AtbDuel.Host", "AtbDuel.Host.csproj"));
        var program = File.ReadAllText(Path.Combine(root, "src", "AtbDuel.Host", "Program.cs"));
        Assert.Contains("AtbDuel.V3Integration", project, StringComparison.Ordinal);
        Assert.Contains("AddSingleton<ICharacterDomainBackendFactory>(V3DomainBackendFactory.Default)", program, StringComparison.Ordinal);
        Assert.Contains("GetRequiredService<ICharacterDomainBackendFactory>()", program, StringComparison.Ordinal);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
}
