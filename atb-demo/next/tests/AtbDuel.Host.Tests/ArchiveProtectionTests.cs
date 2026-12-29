using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// 档案进入只读保护后，所有库存与编成写入都必须在触碰内存前失败，
/// 不允许只跳过写盘而在内存中制造静默分叉。
/// </summary>
[Collection("ArchiveProtectionEnvironment")]
public sealed class ArchiveProtectionTests
{
    [Fact]
    public void Preserved_archive_rejects_every_inventory_and_loadout_mutation()
    {
        var path = Path.Combine(Path.GetTempPath(), "atb-protected-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{\"schemaVersion\":999,\"characters\":[]}");
        var previous = Environment.GetEnvironmentVariable("ATBDUEL_CHARACTER_COLLECTION_PATH");
        Environment.SetEnvironmentVariable("ATBDUEL_CHARACTER_COLLECTION_PATH", path);
        try
        {
            var pack = LoadPack();
            var store = new PlayerCharacterCollectionStore(pack, persistent: true);
            Assert.Equal("archive.schema.unsupported:999", store.LoadWarning);

            var owner = PlayerSide.Player0;
            Assert.True(store.TryGet(owner, store.GetFor(owner)[0].CharacterInstanceId, out var character));
            var other = store.GetFor(PlayerSide.Player1)[0].CharacterInstanceId;
            var selection = new PreparationSlotSelection(character.RoleId, 1, null, null, CharacterInstanceId: character.CharacterInstanceId);

            // 只读保护属于业务冲突（可解释、可重试），不是内部故障。
            Assert.Throws<HostConflictException>(() => store.Create(owner, pack.Roles[0].Id, null));
            Assert.Throws<HostConflictException>(() => store.Create(owner, pack.Roles[0].Id, null, persist: false));
            Assert.Throws<HostConflictException>(() => store.SavePendingChanges());
            Assert.Throws<HostConflictException>(() => store.TransferOwner(owner, PlayerSide.Player1, character.CharacterInstanceId));
            Assert.Throws<HostConflictException>(() => store.PrepareLoadout(owner, selection));
            Assert.Throws<HostConflictException>(() => store.SaveLoadout(owner, selection));
            Assert.Throws<HostConflictException>(() => store.ClearLoadout(owner, character.CharacterInstanceId));
            Assert.Throws<HostConflictException>(() => store.UpdateProfile(owner, character.CharacterInstanceId, character.Profile!));
            Assert.Throws<HostConflictException>(() => store.CreateWeaponInstance(owner, pack.Weapons[0].Id));
            Assert.Throws<HostConflictException>(() => store.CreateArmorInstance(owner, pack.ArmorLibrary[0].Id));
            Assert.Throws<HostConflictException>(() => store.SaveSkillInventory(owner, store.GetSkillInventory(owner)));
            Assert.Throws<HostConflictException>(() => store.CreateWeaponInstance(owner, pack.Weapons[0].Id, persist: false));
            Assert.Throws<HostConflictException>(() => store.CreateArmorInstance(owner, pack.ArmorLibrary[0].Id, persist: false));
            Assert.Throws<HostConflictException>(() => store.RemoveWeaponInstance(owner, new WeaponInstanceId("weapon:missing"), persist: false));
            Assert.Throws<HostConflictException>(() => store.RemoveArmorInstance(owner, new ArmorInstanceId("armor:missing"), persist: false));
            Assert.Throws<HostConflictException>(() => store.RemoveSkillInstance(owner, store.GetSkillInventory(owner).Instances.First().Id));
            // 原档案未被改写。
            Assert.Equal("{\"schemaVersion\":999,\"characters\":[]}", File.ReadAllText(path));
            Assert.NotNull(other);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ATBDUEL_CHARACTER_COLLECTION_PATH", previous);
            File.Delete(path);
        }
    }

    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok);
                return parsed.Document!;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("content/base.v2.json not found.");
    }
}

[CollectionDefinition("ArchiveProtectionEnvironment", DisableParallelization = true)]
public sealed class ArchiveProtectionEnvironmentCollection;
