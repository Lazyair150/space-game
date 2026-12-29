using System.Collections.Concurrent;

namespace AtbDuel.Host;

/// <summary>
/// 档案跨进程写锁：锁文件由独占句柄（<see cref="FileShare.None"/>）把持，
/// 使第二个进程无法同时写同一档案。
/// <para>
/// 进程崩溃留下的空锁文件不会阻塞启动：能否取得锁取决于内核是否仍持有句柄，
/// 而不是文件是否存在。同一进程内的多个持有者共享同一把锁（按规范化路径引用计数）。
/// </para>
/// </summary>
internal sealed class CharacterCollectionArchiveLock : IDisposable
{
    private static readonly ConcurrentDictionary<string, CharacterCollectionArchiveLock> ProcessLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _lockPath;
    private readonly FileStream? _handle;
    private int _processReferences;
    private bool _disposed;

    private CharacterCollectionArchiveLock(string lockPath, FileStream? handle)
    {
        _lockPath = lockPath;
        _handle = handle;
    }

    /// <summary>锁文件路径：与档案同目录的兄弟文件，扩展名替换为 <c>.lock</c>。</summary>
    public static string LockPathFor(string archivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        var full = Path.GetFullPath(archivePath);
        return Path.ChangeExtension(full, ".lock");
    }

    /// <summary>
    /// 尝试取得档案写锁。取不到锁时返回 null，调用方必须转入只读保护，绝不写盘。
    /// </summary>
    public static CharacterCollectionArchiveLock? TryAcquire(string archivePath)
    {
        var lockPath = LockPathFor(archivePath);
        var key = Path.GetFullPath(lockPath);

        while (true)
        {
            var existing = ProcessLocks.GetOrAdd(
                key,
                _ => new CharacterCollectionArchiveLock(lockPath, OpenExclusive(lockPath)));

            if (existing._handle is null)
            {
                // 该路径的锁已被另一个进程独占：同进程内也不再取第二把锁。
                return null;
            }

            lock (existing)
            {
                if (existing._disposed)
                {
                    // 已被释放：从字典移除后重试，重新打开句柄。
                    ProcessLocks.TryRemove(new KeyValuePair<string, CharacterCollectionArchiveLock>(key, existing));
                    continue;
                }

                existing._processReferences++;
                return existing;
            }
        }
    }

    private static FileStream? OpenExclusive(string lockPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(lockPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // FileShare.None：内核独占该文件，其他进程无法再打开它。
            return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            // 另一个进程正持有该档案的写锁。
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>锁文件路径。</summary>
    public string LockPath => _lockPath;

    public void Dispose()
    {
        lock (this)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (--_processReferences > 0)
            {
                // 同进程内仍有其他持有者：句柄必须继续把持。
                return;
            }

            ProcessLocks.TryRemove(new KeyValuePair<string, CharacterCollectionArchiveLock>(_lockPath, this));
            _handle?.Dispose();
        }
    }
}
