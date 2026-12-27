using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class HostContentRootResolverTests
{
    [Fact]
    public void Resolve_finds_publish_directory_without_project_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "atb-publish-" + Guid.NewGuid().ToString("N"));
        var publish = Path.Combine(root, "publish");
        var executable = Path.Combine(publish, "bin", "net10.0");
        Directory.CreateDirectory(Path.Combine(publish, "wwwroot"));
        Directory.CreateDirectory(executable);

        try
        {
            File.WriteAllText(Path.Combine(publish, "wwwroot", "index.html"), "<html></html>");

            var resolved = HostContentRootResolver.Resolve(executable);

            Assert.Equal(publish, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_uses_the_first_start_directory_that_contains_the_web_entry_page()
    {
        var root = Path.Combine(Path.GetTempPath(), "atb-content-root-" + Guid.NewGuid().ToString("N"));
        var first = Path.Combine(root, "first");
        var second = Path.Combine(root, "second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(Path.Combine(second, "wwwroot"));

        try
        {
            File.WriteAllText(Path.Combine(second, "wwwroot", "index.html"), "<html></html>");

            Assert.Equal(second, HostContentRootResolver.Resolve(first, second));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_fails_with_a_specific_error_when_no_web_entry_page_exists()
    {
        var root = Path.Combine(Path.GetTempPath(), "atb-content-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var exception = Assert.Throws<DirectoryNotFoundException>(
                () => HostContentRootResolver.Resolve(root));

            Assert.Contains("wwwroot/index.html", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
