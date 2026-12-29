using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using AtbDuel.V3Integration;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// TX-03：Host 文件写入故障注入。验证临时文件创建、原子替换和
/// 候选会话接管失败时，Authority 状态、库存、Revision、Transcript 与档案字节均不出现分叉。
/// </summary>
public sealed class HostWriteFaultInjectionTests
{
    [Fact]
    public void File_adapter_failures_leave_archive_untouched_and_clean_up_temporary_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "atb-write-fault-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var archive = Path.Combine(directory, "collection.json");
            var original = "{\"schemaVersion\":11,\"characters\":[]}";
            File.WriteAllText(archive, original);
            var document = new PersistedDocument(11, []);

            // 1. 临时文件创建失败：temp 路径被一个目录占用。
            var suffix = "blocked-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(archive + "." + suffix + ".tmp");
            Assert.ThrowsAny<Exception>(() =>
                PlayerCharacterCollectionFileAdapter.WriteAtomic(archive, document, suffix));
            Assert.Equal(original, File.ReadAllText(archive));

            // 2. 临时文件写入成功、原子替换失败：目标路径被目录占用，残留临时文件必须清理。
            var replaceTarget = Path.Combine(directory, "replace-target.json");
            Directory.CreateDirectory(replaceTarget);
            Assert.ThrowsAny<Exception>(() =>
                PlayerCharacterCollectionFileAdapter.WriteAtomic(replaceTarget, document, suffix));
            Assert.True(Directory.Exists(replaceTarget));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Store_constructor_failure_releases_the_archive_lock()
    {
        var contentPack = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = Path.Combine(Path.GetTempPath(), "atb-constructor-fault-" + Guid.NewGuid().ToString("N") + ".json");
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        try
        {
            Assert.Throws<IOException>(() => new PlayerCharacterCollectionStore(
                contentPack,
                persistent: true,
                archivePath: path,
                archiveWriter: (_, _) => throw new IOException("Injected initial archive write failure.")));

            // The failed constructor cannot be disposed by its caller. The constructor's
            // catch path must therefore release the OS handle before this acquisition.
            using var recoveredLock = new FileStream(
                lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(lockPath)) File.Delete(lockPath);
        }
    }

    [Fact]
    public void Local_duel_service_dispose_is_idempotent()
    {
        using var service = new LocalDuelService(
            HostContentRuntime.Load(AppContext.BaseDirectory),
            fixtureMode: true,
            hotSeat: true,
            backendFactory: V3DomainBackendFactory.Default);

        service.Dispose();
        service.Dispose();
    }

    [Fact]
    public void Disposed_store_rejects_writes_and_releases_archive_lock()
    {
        var contentPack = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = Path.Combine(Path.GetTempPath(), "atb-disposed-store-" + Guid.NewGuid().ToString("N") + ".json");
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        var store = new PlayerCharacterCollectionStore(contentPack, persistent: true, archivePath: path);
        try
        {
            Assert.True(store.ArchiveLockHeld);
            store.Dispose();
            store.Dispose();

            Assert.False(store.ArchiveLockHeld);
            Assert.Throws<ObjectDisposedException>(() =>
                store.Create(PlayerSide.Player0, contentPack.Roles[0].Id, null));
            Assert.Throws<ObjectDisposedException>(store.SavePendingChanges);

            // A second owner can acquire the lock immediately after disposal.
            using var replacementLock = new FileStream(
                lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            store.Dispose();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(lockPath)) File.Delete(lockPath);
        }
    }

    [Fact]
    public void Every_inventory_write_rolls_back_authority_store_revision_and_transcript_on_archive_failure()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = Path.Combine(Path.GetTempPath(), "atb-cross-layer-fault-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using (var seed = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path))
            {
                seed.CreateWeaponInstance(PlayerSide.Player0, content.Weapons[0].Id);
                seed.CreateArmorInstance(PlayerSide.Player0, content.ArmorLibrary[0].Id);
            }
            var originalArchive = File.ReadAllBytes(path);
            var writerFaults = 0;
            var collection = new PlayerCharacterCollectionStore(
                content,
                persistent: true,
                archivePath: path,
                archiveWriter: (_, _) =>
                {
                    writerFaults++;
                    throw new IOException("Injected archive replacement failure.");
                });
            var owner = PlayerSide.Player0;
            var character = collection.GetFor(owner)[0];
            var weapon = collection.GetWeaponInventory(owner).Instances.First();
            var armor = collection.GetArmorInventory(owner).Instances.First();
            var skill = collection.GetSkillInventory(owner).Instances.First();
            var characterSnapshot = collection.GetFor(owner).ToArray();
            var weaponSnapshot = collection.GetWeaponInventory(owner).Instances.ToArray();
            var armorSnapshot = collection.GetArmorInventory(owner).Instances.ToArray();
            var skillSnapshot = collection.GetSkillInventory(owner).Instances.ToArray();
            var session = PreparationSession.Create(content, seed: 7701);
            session.RegisterCharacterProfile(owner, character.CharacterInstanceId, character.RoleId, character.Profile!);
            var revision = session.Revision;
            var transcript = new HostTranscript();

            var modifiedCharacterProfile = character.Profile! with { MaxHp = character.Profile!.MaxHp + 100 };
            var modifiedWeaponProfile = weapon.Profile! with { Name = weapon.Profile!.Name + " (edited)" };
            var modifiedArmorProfile = armor.Profile! with { PhysicalArmor = armor.Profile!.PhysicalArmor + 1 };

            var operations = new Action[]
            {
                () => LocalDuelCharacterUseCases.CreateCharacter(
                    new HostCharacterCreateRequest { Revision = revision, RoleId = content.Roles[0].Id, Name = "fault-created" },
                    session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.CreateWeaponInstance(
                    new HostWeaponInstanceCreateRequest { Revision = revision, DefinitionId = content.Weapons[0].Id },
                    session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.CreateArmorInstance(
                    new HostArmorInstanceCreateRequest { Revision = revision, DefinitionId = content.ArmorLibrary[0].Id },
                    session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.CreateSkillInstance(
                    new HostSkillInstanceCreateRequest { Revision = revision, DefinitionId = content.Skills[0].Id },
                    session, collection, transcript, () => owner, () => null!, content.Skills),
                () => LocalDuelCharacterUseCases.UpdateCharacterProfile(
                    new HostCharacterProfileUpdateRequest
                    {
                        Revision = revision,
                        CharacterInstanceId = character.CharacterInstanceId,
                        Profile = modifiedCharacterProfile,
                    }, session, collection, transcript, () => owner, () => null!),
                () => LocalDuelCharacterUseCases.TransferCharacter(
                    new HostCharacterTransferRequest
                    {
                        Revision = revision,
                        CharacterInstanceId = character.CharacterInstanceId,
                    }, session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.UpdateWeaponProfile(
                    new HostWeaponProfileUpdateRequest
                    {
                        Revision = revision,
                        WeaponInstanceId = weapon.Id.Value,
                        Profile = modifiedWeaponProfile,
                    }, session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.DeleteWeaponInstance(
                    new HostWeaponInstanceDeleteRequest { Revision = revision, WeaponInstanceId = weapon.Id.Value },
                    session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.UpdateArmorProfile(
                    new HostArmorProfileUpdateRequest
                    {
                        Revision = revision,
                        ArmorInstanceId = armor.Id.Value,
                        Profile = modifiedArmorProfile,
                    }, session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.DeleteArmorInstance(
                    new HostArmorInstanceDeleteRequest { Revision = revision, ArmorInstanceId = armor.Id.Value },
                    session, collection, transcript, () => owner, () => null!),
                () => LocalDuelEquipmentUseCases.DeleteSkillInstance(
                    new HostSkillInstanceDeleteRequest { Revision = revision, SkillInstanceId = skill.Id.Value },
                    session, collection, transcript, () => owner, () => null!),
            };

            foreach (var (operation, index) in operations.Select((op, i) => (op, i)))
            {
                try
                {
                    operation();
                    Assert.Fail($"Operation {index} unexpectedly succeeded without an archive write.");
                }
                catch (IOException) { }
                Assert.Equal(revision, session.Revision);
                Assert.Empty(transcript.Operations);
                Assert.Equal(originalArchive, File.ReadAllBytes(path));
                Assert.Equal(characterSnapshot, collection.GetFor(owner).ToArray());
                Assert.Equal(weaponSnapshot, collection.GetWeaponInventory(owner).Instances.ToArray());
                Assert.Equal(armorSnapshot, collection.GetArmorInventory(owner).Instances.ToArray());
                Assert.Equal(skillSnapshot, collection.GetSkillInventory(owner).Instances.ToArray());
            }

            Assert.Equal(operations.Length, writerFaults);
            collection.Dispose();
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Failed_transcript_candidate_leaves_live_session_and_archive_unchanged()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory);
        var path = Path.Combine(Path.GetTempPath(), "atb-candidate-fault-" + Guid.NewGuid().ToString("N") + ".json");
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        try
        {
            File.WriteAllText(path, "{\"schemaVersion\":11,\"characters\":[]}");
            var originalArchive = File.ReadAllBytes(path);
            using var service = new LocalDuelService(content, fixtureMode: false, backendFactory: V3DomainBackendFactory.Default);
            var activeState = service.GetState();

            using var externalHolder = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var candidate = new PlayerCharacterCollectionStore(content.Document, persistent: true, archivePath: path);
            Assert.False(candidate.ArchiveLockHeld);
            Assert.Equal("archive.locked.byOtherProcess", candidate.LoadWarning);
            Assert.Throws<HostConflictException>(() => candidate.Create(PlayerSide.Player0, content.Document.Roles[0].Id, null));
            Assert.Equal(originalArchive, File.ReadAllBytes(path));
            candidate.Dispose();

            var stateAfter = service.GetState();
            Assert.Equal(activeState.Preparation!.View.Revision, stateAfter.Preparation!.View.Revision);
            Assert.Equal(activeState.Preparation.View.Stage, stateAfter.Preparation.View.Stage);
            Assert.Null(stateAfter.CharacterCollection!.ArchiveWarning);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(lockPath)) File.Delete(lockPath);
        }
    }
}
