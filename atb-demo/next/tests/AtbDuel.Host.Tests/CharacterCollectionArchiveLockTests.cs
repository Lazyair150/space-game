using System.Text.Json.Nodes;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// 档案跨进程写锁：锁文件必须由独占句柄（<see cref="FileShare.None"/>）把持，
/// 使第二个进程无法同时写同一档案；进程崩溃留下的空锁文件不得阻塞启动；
/// 拿不到锁的会话只能只读，绝不写盘。
/// </summary>
public sealed class CharacterCollectionArchiveLockTests
{
    [Fact]
    public void Archive_lock_is_exclusive_while_held_and_released_after_disposal()
    {
        var path = NewPath();
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        try
        {
            var content = LoadPack();
            var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);
            try
            {
                Assert.True(store.ArchiveLockHeld);
                Assert.True(File.Exists(lockPath));
                // 锁被独占把持：另一个持有者无法再打开它。
                Assert.Throws<IOException>(() =>
                {
                    using var competing = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                });
            }
            finally
            {
                store.Dispose();
            }

            // 释放之后可以重新独占打开锁文件。
            using var reacquired = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
            File.Delete(lockPath);
        }
    }

    [Fact]
    public void Shared_process_lock_survives_one_holder_releasing_before_another_reacquires()
    {
        var path = NewPath();
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        try
        {
            var content = LoadPack();
            var first = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);
            var second = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);
            try
            {
                Assert.True(first.ArchiveLockHeld);
                Assert.True(second.ArchiveLockHeld);
                Assert.Null(second.LoadWarning);
            }
            finally
            {
                first.Dispose();
            }

            // 第一个持有者释放后，句柄仍由第二个持有者把持；新持有者必须共享同一把锁，
            // 而不是把它当作「其他进程持锁」而转入只读保护。
            var third = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);
            try
            {
                Assert.True(third.ArchiveLockHeld);
                Assert.Null(third.LoadWarning);
            }
            finally
            {
                third.Dispose();
                second.Dispose();
            }

            // 全部释放后可以重新独占打开锁文件。
            using var reacquired = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            File.Delete(path);
            File.Delete(lockPath);
        }
    }

    [Fact]
    public void Leftover_lock_file_without_a_holder_does_not_block_startup()
    {
        var path = NewPath();
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        try
        {
            // 模拟崩溃进程留下的空锁文件：文件存在但没有进程持有句柄。
            File.WriteAllText(lockPath, string.Empty);

            var content = LoadPack();
            using var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);

            Assert.True(store.ArchiveLockHeld);
            Assert.Null(store.LoadWarning);
            // 档案可写：内容被写成当前 schema。
            var migrated = JsonNode.Parse(File.ReadAllText(path))!;
            Assert.Equal(PlayerCharacterCollectionStore.CurrentSchemaVersion, migrated["schemaVersion"]!.GetValue<int>());
        }
        finally
        {
            File.Delete(path);
            File.Delete(lockPath);
        }
    }

    [Fact]
    public void Store_that_cannot_take_the_archive_lock_never_writes_and_reports_a_warning()
    {
        var path = NewPath();
        var lockPath = CharacterCollectionArchiveLock.LockPathFor(path);
        var original = "{\"schemaVersion\":3,\"characters\":[]}";
        try
        {
            File.WriteAllText(path, original);
            // 模拟另一个进程正持有该档案的写锁。
            using var externalHolder = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            var content = LoadPack();
            using var store = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);

            Assert.False(store.ArchiveLockHeld);
            Assert.Equal("archive.locked.byOtherProcess", store.LoadWarning);
            // 绝不写盘：档案逐字节保持不变。
            Assert.Equal(original, File.ReadAllText(path));
            // 只读保护下写入被拒绝。
            Assert.Throws<HostConflictException>(() => store.Create(PlayerSide.Player0, content.Roles[0].Id, null));
        }
        finally
        {
            File.Delete(path);
            File.Delete(lockPath);
        }
    }

    [Fact]
    public void Non_persistent_store_takes_no_archive_lock()
    {
        var content = LoadPack();
        using var store = new PlayerCharacterCollectionStore(content, persistent: false);

        Assert.False(store.ArchiveLockHeld);
    }

    private static string NewPath()
        => Path.Combine(Path.GetTempPath(), "atb-archive-lock-" + Guid.NewGuid().ToString("N") + ".json");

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
