using AtbDuel.Authority;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

public sealed class EquipmentArchiveFailureTests
{
    [Fact]
    public void Weapon_creation_archive_failure_restores_inventory_authority_revision_and_archive()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = NewArchivePath();
        try
        {
            _ = new PlayerCharacterCollectionStore(content, persistent: true, suppressWrites: false, archivePath: path, archiveWriter: null);
            var originalArchive = File.ReadAllBytes(path);
            var originalWeaponIds = new HashSet<string>(StringComparer.Ordinal);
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
                    var instances = document.SeatWeaponInventories!
                        .Single(item => item.Owner == PlayerSide.Player0).Instances;
                    attemptedInstanceId = instances
                        .Single(item => item.InstanceId.StartsWith("weapon:", StringComparison.Ordinal)
                            && !originalWeaponIds.Contains(item.InstanceId))
                        .InstanceId;
                    throw new IOException("Injected archive replacement failure.");
                });
            foreach (var instance in collection.GetWeaponInventory(PlayerSide.Player0).Instances)
                originalWeaponIds.Add(instance.Id.Value);
            var session = PreparationSession.Create(content, seed: 6501);
            var revision = session.Revision;
            var transcript = new HostTranscript();
            var definition = content.Weapons[0];

            Assert.Throws<IOException>(() => LocalDuelEquipmentUseCases.CreateWeaponInstance(
                new HostWeaponInstanceCreateRequest { Revision = revision, DefinitionId = definition.Id },
                session,
                collection,
                transcript,
                () => PlayerSide.Player0,
                () => null!));

            Assert.Equal(1, writeAttempts);
            Assert.Equal(revision, session.Revision);
            Assert.Equal(originalWeaponIds.OrderBy(id => id, StringComparer.Ordinal),
                collection.GetWeaponInventory(PlayerSide.Player0).Instances
                    .Select(item => item.Id.Value).OrderBy(id => id, StringComparer.Ordinal));
            Assert.Empty(transcript.Operations);
            Assert.Equal(originalArchive, File.ReadAllBytes(path));
            Assert.False(string.IsNullOrWhiteSpace(attemptedInstanceId));
            Assert.False(session.UnregisterWeaponProfile(PlayerSide.Player0, attemptedInstanceId));
        }
        finally
        {
            DeleteArchive(path);
        }
    }

    [Fact]
    public void Armor_creation_archive_failure_restores_inventory_authority_revision_and_archive()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = NewArchivePath();
        try
        {
            _ = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path, archiveWriter: null);
            var originalArchive = File.ReadAllBytes(path);
            var originalArmorIds = new HashSet<string>(StringComparer.Ordinal);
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
                    var instances = document.SeatArmorInventories!
                        .Single(item => item.Owner == PlayerSide.Player0).Instances;
                    attemptedInstanceId = instances
                        .Single(item => item.InstanceId.StartsWith("armor:", StringComparison.Ordinal)
                            && !originalArmorIds.Contains(item.InstanceId))
                        .InstanceId;
                    throw new IOException("Injected archive replacement failure.");
                });
            foreach (var instance in collection.GetArmorInventory(PlayerSide.Player0).Instances)
                originalArmorIds.Add(instance.Id.Value);
            var session = PreparationSession.Create(content, seed: 6502);
            var revision = session.Revision;
            var transcript = new HostTranscript();
            var definition = content.ArmorLibrary[0];

            Assert.Throws<IOException>(() => LocalDuelEquipmentUseCases.CreateArmorInstance(
                new HostArmorInstanceCreateRequest { Revision = revision, DefinitionId = definition.Id },
                session,
                collection,
                transcript,
                () => PlayerSide.Player0,
                () => null!));

            Assert.Equal(1, writeAttempts);
            Assert.Equal(revision, session.Revision);
            Assert.Equal(originalArmorIds.OrderBy(id => id, StringComparer.Ordinal),
                collection.GetArmorInventory(PlayerSide.Player0).Instances
                    .Select(item => item.Id.Value).OrderBy(id => id, StringComparer.Ordinal));
            Assert.Empty(transcript.Operations);
            Assert.Equal(originalArchive, File.ReadAllBytes(path));
            Assert.False(string.IsNullOrWhiteSpace(attemptedInstanceId));
            Assert.False(session.UnregisterArmorProfile(PlayerSide.Player0, attemptedInstanceId));
        }
        finally
        {
            DeleteArchive(path);
        }
    }

    private static string NewArchivePath()
        => Path.Combine(Path.GetTempPath(), "atb-equipment-write-failure-" + Guid.NewGuid().ToString("N") + ".json");

    private static void DeleteArchive(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
