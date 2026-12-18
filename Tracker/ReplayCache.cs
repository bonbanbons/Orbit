namespace Orbit;

public record ReplayCacheInfo(long UsedBytes, long? FreeBytes, int ReplayCount, int ChartCount,
    int LimitMiB, long ReserveBytes);

/// Disposable online downloads only. Local imports and skill summaries live outside this directory.
public sealed class ReplayCache
{
    public const int MinMiB = 16, MaxMiB = 32768;
    const long MiB = 1024L * 1024;
    const long Reserve = 256 * MiB;
    const string Partial = ".orbit-part";
    const FileAttributes Unsafe = FileAttributes.ReparsePoint | FileAttributes.Directory;

    readonly string folder;
    readonly record struct Entry(string Name, long Bytes);
    readonly LinkedList<Entry> lru = new();
    readonly Dictionary<string, LinkedListNode<Entry>> entries = new(StringComparer.OrdinalIgnoreCase);
    long used;
    int replays;
    int limit = 256;
    public event Action<string>? Removed;

    public int LimitMiB
    {
        get => limit;
        set => limit = value == 0 || value is >= MinMiB and <= MaxMiB
            ? value : throw new ArgumentOutOfRangeException(nameof(LimitMiB));
    }

    public ReplayCache(string profileRoot)
    {
        folder = Path.Combine(Path.GetFullPath(profileRoot), "online-cache");
        try
        {
            if (!Ready()) return;
            // LastWriteTime persists the usage order across restarts, even with OS access times disabled.
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles().OrderBy(f => f.LastWriteTimeUtc))
            {
                if ((file.Attributes & Unsafe) != 0) continue;
                if (Valid(file.Name) && !entries.ContainsKey(file.Name)) Track(file.Name, file.Length);
                else if (file.Name.EndsWith(Partial, StringComparison.Ordinal) && Valid(file.Name[..^Partial.Length]))
                {
                    // Interrupted atomic write from a previous run.
                    try { file.Delete(); } catch (Exception e) when (StorageError(e)) { }
                }
            }
        }
        catch (Exception e) when (StorageError(e)) { }
    }

    static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException
        or System.Security.SecurityException or NotSupportedException;

    static bool Valid(string name) => name is { Length: 36 } && name[32..] is ".osr" or ".osu"
        && name.AsSpan(0, 32).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    bool Ready(bool create = false)
    {
        var dir = new DirectoryInfo(folder);
        if (OperatingSystem.IsWindows() && folder.StartsWith('\\')) return false;
        for (var d = dir.Parent; d != null; d = d.Parent)
            if (!d.Exists || d.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        if (create && !dir.Exists) dir.Create();
        return dir.Exists && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    long? Free()
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; }
        catch (Exception e) when (StorageError(e) || e is ArgumentException) { return null; }
    }

    public ReplayCacheInfo Info() => new(used, Free(), replays, entries.Count - replays, limit, Reserve);

    void Track(string name, long bytes)
    {
        entries.Add(name, lru.AddLast(new Entry(name, bytes)));
        used += bytes;
        if (name.EndsWith(".osr", StringComparison.Ordinal)) replays++;
    }

    void Forget(LinkedListNode<Entry> node)
    {
        var file = node.Value;
        entries.Remove(file.Name);
        lru.Remove(node);
        used -= file.Bytes;
        if (file.Name.EndsWith(".osr", StringComparison.Ordinal)) replays--;
        Removed?.Invoke(file.Name);
    }

    public string? Find(string name)
    {
        if (!Valid(name) || !entries.TryGetValue(name, out var node)) return null;
        try
        {
            if (!Ready())
            {
                if (!Directory.Exists(folder)) Forget(node);
                return null;
            }
            var file = new FileInfo(Path.Combine(folder, node.Value.Name));
            if (!file.Exists || (file.Attributes & Unsafe) != 0)
            {
                Forget(node);
                return null;
            }
            if (file.Length != node.Value.Bytes)
            {
                used += file.Length - node.Value.Bytes;
                node.Value = new Entry(node.Value.Name, file.Length);
            }
            return file.FullName;
        }
        catch (Exception e) when (StorageError(e)) { }
        return null;
    }

    public void Touch(string name)
    {
        if (Find(name) is not { } path) return;
        var node = entries[name];
        lru.Remove(node);
        lru.AddLast(node);
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
        catch (Exception e) when (StorageError(e)) { }
    }

    public void Remove(string name)
    {
        if (Find(name) is not { } path) return;
        try
        {
            File.Delete(path);
            Forget(entries[name]);
        }
        catch (Exception e) when (StorageError(e)) { }
    }

    void EvictTo(long target)
    {
        // A locked entry remains accounted for. Try later entries without spinning on it.
        for (var node = lru.First; node != null && (target < 0 || used > target);)
        {
            var next = node.Next;
            Remove(node.Value.Name);
            node = next;
        }
    }

    public void Trim() => EvictTo(limit == 0 ? -1 : limit * MiB);
    public void Clear() => EvictTo(-1);

    public string? Store(string name, byte[] bytes)
    {
        if (!Valid(name) || bytes.Length == 0 || bytes.Length > limit * MiB) return null;
        if (Find(name) is { } existing)
        {
            if (entries[name].Value.Bytes != bytes.Length) return null;
            Touch(name);
            return existing;
        }
        var path = Path.Combine(folder, name);
        var partial = path + Partial;
        bool created = false;
        try
        {
            if (entries.ContainsKey(name) || !Ready(true) || File.Exists(path)) return null;
            long target = limit * MiB - bytes.Length;
            EvictTo(target);
            if (used > target || Free() is not long free || free < Reserve + bytes.Length) return null;
            using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(bytes);
            }
            File.Move(partial, path);
            created = false;
            Track(name, bytes.Length);
            return path;
        }
        catch (Exception e) when (StorageError(e)) { return null; }
        finally
        {
            if (created)
                try { if (Ready()) File.Delete(partial); }
                catch (Exception e) when (StorageError(e)) { }
        }
    }
}
