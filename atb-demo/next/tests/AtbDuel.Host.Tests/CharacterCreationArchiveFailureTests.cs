using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class CharacterCreationArchiveFailureTests
{
    [Fact]
    public void Character_creation_archive_failure_restores_inventory_authority_and_archive()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = Path.Combine(Path.GetTempPath(), "atb-character-write-failure-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            _ = new PlayerCharacterCollectionStore(content, persistent: true, suppressWrites: false, archivePath: path, archiveWriter: null);
            var originalArchive = File.ReadAllBytes(path);
            var originalIds = new HashSet<string>(StringComparer.Ordinal);
            using (var archive = JsonDocument.Parse(originalArchive))
            {
                foreach (var character in archive.RootElement.GetProperty("characters").EnumerateArray())
                    originalIds.Add(character.GetProperty("characterInstanceId").GetString()!);
            }
            var attemptedInstanceId = "";
            var writeAttempts = 0;
            var collection = new PlayerCharacterCollectionStore(
                content,
                persistent: true,
                suppressWrites: false,
                archivePath: path,
                archiveWriter: (_, document) =>
                {
                    writeAttempts++;
                    attemptedInstanceId = document.Characters
                        .Single(character => !originalIds.Contains(character.CharacterInstanceId))
                        .CharacterInstanceId;
                    throw new IOException("Injected archive replacement failure.");
                });
            var session = PreparationSession.Create(content, seed: 6601);
            var revision = session.Revision;
            var request = new HostCharacterCreateRequest { Revision = revision, RoleId = content.Roles[0].Id, Name = "Archive failure candidate" };

            Assert.Throws<IOException>(() => LocalDuelCharacterUseCases.CreateCharacter(
                request,
                session,
                collection,
                new HostTranscript(),
                () => PlayerSide.Player0,
                () => null!));

            Assert.Equal(1, writeAttempts);
            Assert.Equal(revision, session.Revision);
            Assert.False(string.IsNullOrWhiteSpace(attemptedInstanceId));
            Assert.False(collection.TryGet(PlayerSide.Player0, attemptedInstanceId, out _));
            Assert.False(session.UnregisterCharacterProfile(PlayerSide.Player0, attemptedInstanceId));
            Assert.Equal(originalArchive, File.ReadAllBytes(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
