using Orbit;

public static class StableChangeChecks
{
    public static void Run()
    {
        static void Expect(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        var temp = Directory.CreateTempSubdirectory("OrbitStableChange-");
        try
        {
            var root = temp.CreateSubdirectory("stable");
            var songs = root.CreateSubdirectory("Songs");
            var set = songs.CreateSubdirectory("set");
            var chart = Path.Combine(set.FullName, "chart.osu");
            var cover = Path.Combine(set.FullName, "cover.jpg");
            var saved = Path.Combine(root.CreateSubdirectory("Replays").FullName, "saved.osr");
            var local = Path.Combine(root.CreateSubdirectory(@"Data\r").FullName, "local.osr");
            File.WriteAllText(chart, "[Events]\n0,0,\"cover.jpg\",0,0\n");
            File.WriteAllText(cover, "test");
            File.WriteAllText(saved, "saved");
            File.WriteAllText(local, "local");
            var changes = new StableChanges();
            var first = changes.Scan(root.FullName, false, replaysOnly: true);
            Expect(first.Maps.Single() == (chart, cover) && first.Replays.Count == 2, "initial scan");
            var again = changes.Scan(root.FullName + Path.DirectorySeparatorChar, false);
            Expect(again.Maps.Count == 0 && again.Replays.Count == 0, "unchanged files");

            var stamp = File.GetLastWriteTimeUtc(local);
            File.AppendAllText(local, "!");
            File.SetLastWriteTimeUtc(local, stamp);
            File.SetLastWriteTimeUtc(chart, File.GetLastWriteTimeUtc(chart).AddMinutes(1));
            var plays = changes.Scan(root.FullName, false, replaysOnly: true);
            Expect(plays.Maps.Count == 0 && plays.Replays.Single() == local, "size change and replay-only scan");
            var updated = changes.Scan(root.FullName, false);
            Expect(updated.Maps.Single().Path == chart && updated.Replays.Count == 0, "deferred chart change");

            changes.RetryFile(saved);
            Expect(changes.Retry && changes.Scan(root.FullName, false, true).Replays.Single() == saved &&
                !changes.Retry, "retry a locked replay");
            changes.RetryFile(chart);
            Expect(changes.Scan(root.FullName, false, true).Maps.Single().Path == chart && !changes.Retry,
                "retry a locked chart even on a replay change");
            File.Delete(local);
            Expect(changes.Scan(root.FullName, false).Replays.Count == 0, "deleted replay");
            File.WriteAllText(local, "local!");
            File.SetLastWriteTimeUtc(local, stamp);
            Expect(changes.Scan(root.FullName, false).Replays.Single() == local, "restored replay");
            var full = changes.Scan(root.FullName, true, replaysOnly: true);
            Expect(full.Maps.Count == 1 && full.Replays.Count == 2, "forced full scan");

            var other = temp.CreateSubdirectory("other").FullName;
            File.WriteAllText(Path.Combine(other, "osu!.test.cfg"), "BeatmapDirectory=" + songs.FullName);
            Expect(StableReader.Songs(other) == songs.FullName &&
                changes.Scan(other, false, replaysOnly: true).Maps.Single().Path == chart,
                "new installation sharing a custom Songs folder");
        }
        finally
        {
            if (temp.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && temp.Name.StartsWith("OrbitStableChange-", StringComparison.Ordinal)
                && !temp.Attributes.HasFlag(FileAttributes.ReparsePoint))
                temp.Delete(true);
        }
    }
}
