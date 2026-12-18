using Orbit;

public static class CacheChecks
{
    public static void Run()
    {
        const int MiB = 1024 * 1024;
        string first = new string('a', 32) + ".osr", second = new string('b', 32) + ".osr";
        string chart = new string('c', 32) + ".osu";
        var root = Directory.CreateTempSubdirectory("OrbitCacheCheck-");
        static void Expect(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
        }
        try
        {
            var local = Path.Combine(root.CreateSubdirectory("replays").FullName, first);
            File.WriteAllBytes(local, [42]);
            var cache = new ReplayCache(root.FullName);
            Expect(cache.Info() is { LimitMiB: 256, ReserveBytes: 268435456, UsedBytes: 0 }, "defaults");
            foreach (var bad in new[] { -1, 1, ReplayCache.MinMiB - 1, ReplayCache.MaxMiB + 1 })
            {
                try { cache.LimitMiB = bad; throw new Exception("Invalid limit accepted."); }
                catch (ArgumentOutOfRangeException) { }
            }
            cache.LimitMiB = ReplayCache.MaxMiB;
            foreach (var bad in new[] { "../replays/" + first, local, "x.osr", first + ".bak", "x" + first[1..] })
            {
                Expect(cache.Store(bad, [1]) == null && cache.Find(bad) == null, "unsafe filename");
                cache.Remove(bad);
            }
            if (cache.Info().FreeBytes is not long free || free < 280L * MiB)
            {
                Expect(cache.Store(first, new byte[24 * MiB]) == null, "reserve");
                return;
            }
            var data = new byte[8 * MiB];
            string path1 = cache.Store(first, data) ?? throw new Exception("First replay did not cache.");
            string path2 = cache.Store(second, data) ?? throw new Exception("Second replay did not cache.");
            Expect(cache.Store(second, data) == path2 && cache.Info().ReplayCount == 2, "idempotent store");
            var folder = Path.GetDirectoryName(path1)!;
            Expect(folder == Path.Combine(root.FullName, "online-cache") && Path.GetDirectoryName(path2) == folder, "cache location");
            var unrelated = Path.Combine(folder, "my-replay.osr");
            var interrupted = Path.Combine(folder, chart + ".orbit-part");
            File.WriteAllBytes(unrelated, [77]);
            File.WriteAllBytes(interrupted, [4]);
            File.SetLastWriteTimeUtc(path1, DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(path2, DateTime.UtcNow.AddDays(-1));
            cache.Touch(first);
            cache = new ReplayCache(root.FullName) { LimitMiB = ReplayCache.MinMiB };
            Expect(!File.Exists(interrupted) && cache.Info().UsedBytes == 16L * MiB, "recover after restart");
            var removed = new List<string>();
            cache.Removed += removed.Add;
            Expect(cache.Store(chart, [3]) != null, "chart");
            Expect(removed.SequenceEqual([second]) && File.Exists(path1) && !File.Exists(path2), "persisted LRU order");
            Expect(cache.Info() is { ReplayCount: 1, ChartCount: 1, UsedBytes: 8388609 }, "combined byte budget");
            Expect(cache.Store(second, new byte[16 * MiB + 1]) == null && removed.Count == 1, "oversize");
            File.Delete(path1);
            Expect(cache.Find(first) == null && removed.Last() == first && cache.Info().UsedBytes == 1, "external deletion");
            cache.LimitMiB = 0;
            cache.Trim();
            Expect(cache.Find(chart) == null && cache.Store(chart, [1]) == null && cache.Info().UsedBytes == 0, "no retention");
            cache.LimitMiB = 32;
            cache.Store(first, data);
            cache.Store(second, data);
            cache.Store(chart, [5]);
            cache.LimitMiB = 16;
            cache.Trim();
            Expect(cache.Info().UsedBytes == 8L * MiB + 1 && cache.Find(first) == null, "lower limit");
            cache.Remove(chart);
            Expect(cache.Store(chart, [8, 9]) != null, "replace corrupt download");
            if (OperatingSystem.IsWindows())
            {
                using var held = File.OpenRead(cache.Find(chart)!);
                cache.Clear();
                Expect(cache.Info().UsedBytes == 2 && cache.Find(chart) != null, "locked files remain counted");
            }
            cache.Clear();
            Expect(cache.Info() is { UsedBytes: 0, ReplayCount: 0, ChartCount: 0 }, "clear");
            Expect(File.ReadAllBytes(local).Single() == 42 && File.ReadAllBytes(unrelated).Single() == 77, "protected files");
            // Simulate removal of the entire cache directory outside Orbit.
            cache.Store(first, [3]);
            File.Delete(cache.Find(first)!);
            File.Delete(unrelated);
            Directory.Delete(folder);
            Expect(cache.Find(first) == null && cache.Store(first, [4]) != null, "recreate missing cache");
        }
        finally
        {
            if (root.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && root.Name.StartsWith("OrbitCacheCheck-", StringComparison.Ordinal)
                && !root.Attributes.HasFlag(FileAttributes.ReparsePoint))
                root.Delete(true);
        }
    }
}
