using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class HostAssetManifestTests
{
    [Theory]
    [InlineData("index.html")]
    [InlineData("app.js")]
    [InlineData("styles.css")]
    public void Load_fails_fast_when_a_required_web_asset_is_missing(string missingFile)
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "atb-host-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);

        try
        {
            foreach (var file in new[] { "index.html", "app.js", "styles.css" })
            {
                if (!string.Equals(file, missingFile, StringComparison.Ordinal))
                {
                    File.WriteAllText(Path.Combine(webRoot, file), file);
                }
            }

            var exception = Assert.Throws<FileNotFoundException>(() => HostAssetManifest.Load(webRoot));
            Assert.Equal(missingFile, Path.GetFileName(exception.FileName));
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void Load_rejects_entry_page_without_asset_hash_placeholders()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "atb-host-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);

        try
        {
            File.WriteAllText(Path.Combine(webRoot, "index.html"), """<html><body data-atb-test-hooks=\"__ATBDUEL_TEST_HOOKS__\"><script type="module" src="/app.js"></script></body></html>""");
            File.WriteAllText(Path.Combine(webRoot, "app.js"), "console.log('atb');");
            File.WriteAllText(Path.Combine(webRoot, "styles.css"), "body {}");

            Assert.Throws<InvalidDataException>(() => HostAssetManifest.Load(webRoot));
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void Load_rejects_classic_script_entrypoint()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "atb-host-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);

        try
        {
            File.WriteAllText(Path.Combine(webRoot, "index.html"), "<html><body data-atb-test-hooks=\"__ATBDUEL_TEST_HOOKS__\"><script src=\"/app.js?v=__ATBDUEL_APP_HASH__\"></script><link rel=\"stylesheet\" href=\"/styles.css?v=__ATBDUEL_CSS_HASH__\" /></body></html>");
            File.WriteAllText(Path.Combine(webRoot, "app.js"), "console.log('atb');");
            File.WriteAllText(Path.Combine(webRoot, "styles.css"), "body {}");

            Assert.Throws<InvalidDataException>(() => HostAssetManifest.Load(webRoot));
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void Application_hash_changes_when_an_imported_module_changes()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "atb-host-assets-" + Guid.NewGuid().ToString("N"));
        var moduleRoot = Path.Combine(webRoot, "js", "core");
        Directory.CreateDirectory(moduleRoot);

        try
        {
            File.WriteAllText(Path.Combine(webRoot, "index.html"), "<html><body data-atb-test-hooks=\"__ATBDUEL_TEST_HOOKS__\"><script type=\"module\" src=\"/app.js?v=__ATBDUEL_APP_HASH__\"></script><link rel=\"stylesheet\" href=\"/styles.css?v=__ATBDUEL_CSS_HASH__\" /></body></html>");
            File.WriteAllText(Path.Combine(webRoot, "app.js"), "import { API } from '/js/core/host-api.js';");
            File.WriteAllText(Path.Combine(webRoot, "styles.css"), "body {}");
            var modulePath = Path.Combine(moduleRoot, "host-api.js");
            File.WriteAllText(modulePath, "export const API = { state: '/api/state' };");

            var firstHash = HostAssetManifest.Load(webRoot).AppModulesSha256;
            File.WriteAllText(modulePath, "export const API = { state: '/api/changed' };");
            var secondHash = HostAssetManifest.Load(webRoot).AppModulesSha256;

            Assert.NotEqual(firstHash, secondHash);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void Load_returns_hashes_for_a_complete_web_asset_set()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "atb-host-assets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);

        try
        {
            File.WriteAllText(Path.Combine(webRoot, "index.html"), "<html><body data-atb-test-hooks=\"__ATBDUEL_TEST_HOOKS__\"><script type=\"module\" src=\"/app.js?v=__ATBDUEL_APP_HASH__\"></script><link rel=\"stylesheet\" href=\"/styles.css?v=__ATBDUEL_CSS_HASH__\" /></body></html>");
            File.WriteAllText(Path.Combine(webRoot, "app.js"), "console.log('atb');");
            File.WriteAllText(Path.Combine(webRoot, "styles.css"), "body {}");

            Directory.CreateDirectory(Path.Combine(webRoot, "js", "core"));
            File.WriteAllText(Path.Combine(webRoot, "js", "core", "host-api.js"), "export const API = {};");

            var manifest = HostAssetManifest.Load(webRoot);

            Assert.Equal(Path.Combine(webRoot, "index.html"), manifest.IndexPath);
            Assert.Equal(64, manifest.AppJsSha256.Length);
            Assert.Equal(64, manifest.AppModulesSha256.Length);
            Assert.Equal(64, manifest.StylesCssSha256.Length);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }
}
