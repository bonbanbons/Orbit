namespace Orbit;

/// In-memory snapshot for one stable installation. The archive serializes scans and retries.
public sealed class StableChanges
{
    readonly record struct Stamp(long Bytes, long ModifiedUtc);
    Dictionary<string, Stamp> maps = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, Stamp> replays = new(StringComparer.OrdinalIgnoreCase);
    string? previousRoot;
    bool retryMaps;
    public bool Retry { get; private set; }

    // A file can still be locked by osu! when the watcher fires. Invalidate only this
    // entry so the next scan will return it even if its metadata stays the same.
    public void RetryFile(string path)
    {
        if (maps.Remove(path)) retryMaps = Retry = true;
        if (replays.Remove(path)) Retry = true;
    }

    public (List<(string Path, string? Background)> Maps, List<string> Replays) Scan(
        string root, bool full, bool replaysOnly = false)
    {
        root = StableReader.LocalRoot(root);
        full |= !StringComparer.OrdinalIgnoreCase.Equals(previousRoot, root);
        replaysOnly &= !full && !retryMaps;
        // Replace each enumerated snapshot rather than merging. Deletions then cost
        // nothing and a file restored with the same timestamp is seen as new.
        var nextMaps = replaysOnly ? maps : new Dictionary<string, Stamp>(maps.Count, maps.Comparer);
        var nextReplays = new Dictionary<string, Stamp>(replays.Count, replays.Comparer);
        bool Changed(FileInfo file, Dictionary<string, Stamp> previous, Dictionary<string, Stamp> next)
        {
            var stamp = new Stamp(file.Length, file.LastWriteTimeUtc.Ticks);
            next[file.FullName] = stamp;
            return full || !previous.TryGetValue(file.FullName, out var old) || stamp != old;
        }

        var result = StableReader.ScanLocal(root,
            file => Changed(file, maps, nextMaps),
            file => Changed(file, replays, nextReplays), replaysOnly);
        previousRoot = root;
        maps = nextMaps;
        replays = nextReplays;
        retryMaps = Retry = false;
        return result;
    }
}
