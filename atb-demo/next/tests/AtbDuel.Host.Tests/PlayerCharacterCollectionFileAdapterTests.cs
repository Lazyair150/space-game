using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class PlayerCharacterCollectionFileAdapterTests
{
    [Fact]
    public void WriteAtomic_round_trips_document_and_cleans_temporary_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "atb-collection-adapter-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "collection.json");
        Directory.CreateDirectory(directory);

        try
        {
            var document = new PersistedDocument(11, []);

            PlayerCharacterCollectionFileAdapter.WriteAtomic(path, document);
            var loaded = PlayerCharacterCollectionFileAdapter.Read(path);

            Assert.NotNull(loaded);
            Assert.Equal(document.SchemaVersion, loaded.SchemaVersion);
            Assert.Empty(loaded.Characters);
            Assert.Equal(new[] { "collection.json" }, Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Read_rejects_invalid_json_without_rewriting_the_archive()
    {
        var directory = Path.Combine(Path.GetTempPath(), "atb-collection-adapter-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "collection.json");
        Directory.CreateDirectory(directory);
        const string invalidJson = "{ invalid";

        try
        {
            File.WriteAllText(path, invalidJson);

            Assert.Throws<System.Text.Json.JsonException>(() => PlayerCharacterCollectionFileAdapter.Read(path));
            Assert.Equal(invalidJson, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
