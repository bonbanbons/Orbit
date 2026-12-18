using System.ComponentModel;

namespace Orbit;

[Flags]
public enum LocalChange { None = 0, Lazer = 1, StablePlays = 2, StableMaps = 4, All = 7 }

/// Only the sync loop configures and polls these watches. OS callbacks never open game
/// files or touch the archive. Each watch owns its notifications so a late callback
/// from a disconnected installation cannot schedule scans of its replacement.
public sealed class LocalWatcher : IDisposable
{
    enum Target { Realm, Files, Stable, Songs, Saved, Local }
    const LocalChange Stable = LocalChange.StableMaps | LocalChange.StablePlays;
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    readonly Dictionary<Target, Watch> watches = [];
    readonly Pending lazer = new(), stable = new();
    readonly TimeProvider clock;

    public LocalWatcher() : this(TimeProvider.System) { }
    public LocalWatcher(TimeProvider clock) => this.clock = clock;
    public bool Settling=>lazer.Settling||stable.Settling;

    static bool Unavailable(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or NotSupportedException or Win32Exception or
        System.Security.SecurityException;

    static LocalChange Scope(Target target) => target switch
    {
        Target.Realm or Target.Files => LocalChange.Lazer,
        Target.Stable => Stable,
        Target.Songs => LocalChange.StableMaps,
        _ => LocalChange.StablePlays
    };

    public LocalChange Configure(GameRoots roots)
    {
        LocalChange changed = LocalChange.None;
        string? library = Set(Target.Realm, roots.Lazer);
        Set(Target.Files, library == null ? null : Path.Combine(library, "files"));
        string? install = Set(Target.Stable, roots.Stable);
        Set(Target.Saved, install == null ? null : Path.Combine(install, "Replays"));
        Set(Target.Local, install == null ? null : Path.Combine(install, "Data", "r"));
        string? songs = null;
        if (install != null)
        {
            try { songs = StableReader.Songs(install); }
            catch (Exception e) when (Unavailable(e)) { }
        }
        Set(Target.Songs, songs);
        // A config edit can both notify the root and move the Songs watch. The
        // immediate scan covers those queued notifications as well.
        if (changed != LocalChange.None)
            foreach (var watch in watches.Values) watch.Clear(changed);
        lazer.Clear(changed);
        stable.Clear(changed);
        return changed;

        string? Set(Target target, string? folder)
        {
            folder = folder != null && GameFolders.IsLocalFolder(folder)
                ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) : null;
            watches.TryGetValue(target, out var old);
            bool moved = !Paths.Equals(folder, old?.Folder);
            if (!moved && (old == null || old.Active)) return folder;
            var next = folder == null ? null : new Watch(target, folder);
            if (!moved && next is { Active: false })
            {
                // Keep the old database stamps when retrying a failed watcher.
                next.Dispose();
                return folder;
            }
            old?.Dispose();
            if (next == null) watches.Remove(target);
            else watches[target] = next;
            changed |= Scope(target);
            return folder;
        }
    }

    public LocalChange Poll()
    {
        var incoming = LocalChange.None;
        foreach (var watch in watches.Values) incoming |= watch.Read();
        long now = clock.GetTimestamp();
        return lazer.Poll(clock, now, incoming & LocalChange.Lazer) |
            stable.Poll(clock, now, incoming & Stable);
    }

    public void Dispose()
    {
        foreach (var watch in watches.Values) watch.Dispose();
        watches.Clear();
        lazer.Clear(LocalChange.All);
        stable.Clear(LocalChange.All);
    }

    // Coalesce each client's database and file writes independently.
    sealed class Pending
    {
        LocalChange changes;
        public bool Settling=>changes!=LocalChange.None;
        long first, last;
        public void Clear(LocalChange flags) => changes &= ~flags;
        public LocalChange Poll(TimeProvider clock, long now, LocalChange incoming)
        {
            if (incoming != LocalChange.None)
            {
                if (changes == LocalChange.None) first = now;
                last = now;
                changes |= incoming;
            }
            if (changes == LocalChange.None ||
                (clock.GetElapsedTime(last, now) < TimeSpan.FromSeconds(3) &&
                 clock.GetElapsedTime(first, now) < TimeSpan.FromSeconds(20))) return LocalChange.None;
            var ready = changes;
            changes = LocalChange.None;
            return ready;
        }
    }

    sealed class Watch : IDisposable
    {
        readonly Target target;
        readonly FileSystemWatcher? source;
        volatile bool failed;
        int events;
        (long Size, long Time)? primary, secondary;
        public string Folder { get; }
        public bool Active => source != null && !failed;

        public Watch(Target target, string folder)
        {
            this.target = target;
            Folder = folder;
            try
            {
                source = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = target is not (Target.Stable or Target.Realm),
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 32 * 1024
                };
                switch (target)
                {
                    case Target.Realm: source.Filter = "client.realm"; break;
                    case Target.Stable:
                        source.Filters.Add("scores.db");
                        source.Filters.Add("osu!.db");
                        source.Filters.Add("osu!.*.cfg");
                        break;
                    case Target.Files: source.Filter = new string('?', 64); break;
                    case Target.Songs: source.Filter = "*.osu"; break;
                    default: source.Filter = "*.osr"; break;
                }
                source.Created += FileChanged;
                source.Changed += FileChanged;
                source.Deleted += FileChanged;
                source.Renamed += FileChanged;
                source.Error += (_, args) =>
                {
                    // An overflow drops events. Schedule one reconciliation. A closed
                    // handle additionally needs replacing at the next Configure.
                    if (args.GetException() is not InternalBufferOverflowException) failed = true;
                    Interlocked.Or(ref events, (int)Scope(target));
                };
                source.EnableRaisingEvents = true;
            }
            catch (Exception e) when (Unavailable(e))
            {
                failed = true;
                Dispose();
            }
            ReadDatabases(); // baseline only, retain any callbacks during setup
        }

        void FileChanged(object sender, FileSystemEventArgs args)
        {
            var change = Classify(args.Name);
            if (args is RenamedEventArgs renamed) change |= Classify(renamed.OldName);
            Interlocked.Or(ref events, (int)change);
        }

        LocalChange Classify(string? name)
        {
            if (name == null) return LocalChange.None;
            if (target == Target.Stable)
            {
                if (Paths.Equals(name, "scores.db")) return LocalChange.StablePlays;
                if (Paths.Equals(name, "osu!.db") ||
                    (name.StartsWith("osu!.", StringComparison.OrdinalIgnoreCase) &&
                     name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))) return LocalChange.StableMaps;
                return LocalChange.None;
            }
            if (target == Target.Files)
            {
                // Only content-addressed arrivals in files/a/ab/<64 hex digits>.
                if (name.Length != 69 || name[1] is not ('/' or '\\') || name[4] is not ('/' or '\\') ||
                    !name.AsSpan(5, 1).Equals(name.AsSpan(0, 1), StringComparison.OrdinalIgnoreCase) ||
                    !name.AsSpan(5, 2).Equals(name.AsSpan(2, 2), StringComparison.OrdinalIgnoreCase))
                    return LocalChange.None;
                foreach (char c in name.AsSpan(5))
                    if (!char.IsAsciiHexDigit(c)) return LocalChange.None;
            }
            return Scope(target);
        }

        public LocalChange Read() => (LocalChange)Interlocked.Exchange(ref events, 0) | ReadDatabases();
        public void Clear(LocalChange flags) => Interlocked.And(ref events, ~(int)flags);

        // Realm can be memory-mapped and a watcher may miss a write. Only stat
        // the three database files between callbacks, never walk Songs or files.
        LocalChange ReadDatabases()
        {
            if (target is not (Target.Realm or Target.Stable) || !GameFolders.IsLocalFolder(Folder))
                return LocalChange.None;
            if (target == Target.Realm)
                return Changed("client.realm", ref primary) ? LocalChange.Lazer : LocalChange.None;
            return (Changed("scores.db", ref primary) ? LocalChange.StablePlays : LocalChange.None) |
                (Changed("osu!.db", ref secondary) ? LocalChange.StableMaps : LocalChange.None);
        }

        bool Changed(string name, ref (long Size, long Time)? previous)
        {
            try
            {
                var file = new FileInfo(Path.Combine(Folder, name));
                (long, long)? stamp = file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    ? (file.Length, file.LastWriteTimeUtc.Ticks) : null;
                if (previous == stamp) return false;
                previous = stamp;
                return true;
            }
            catch (Exception e) when (Unavailable(e)) { return false; }
        }

        public void Dispose() => source?.Dispose();
    }
}
