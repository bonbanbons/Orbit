using Orbit;

public static class WatcherChecks
{
    sealed class Clock : TimeProvider
    {
        long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public void Advance(int seconds) => timestamp += TimeSpan.FromSeconds(seconds).Ticks;
    }

    public static void Run()
    {
        static void Expect(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        var temp = Directory.CreateTempSubdirectory("OrbitWatcher-");
        try
        {
            var stable = temp.CreateSubdirectory("stable");
            var songs = stable.CreateSubdirectory(@"Songs\set");
            var saved = stable.CreateSubdirectory("Replays");
            var lazer = temp.CreateSubdirectory("lazer");
            var bucket = lazer.CreateSubdirectory(@"files\a\aa");
            var realm = Path.Combine(lazer.FullName, "client.realm");
            var scores = Path.Combine(stable.FullName, "scores.db");
            File.WriteAllText(realm, "realm");
            File.WriteAllText(scores, "scores");
            var roots = new GameRoots(lazer.FullName, stable.FullName);
            var missing = new GameRoots(null, Path.Combine(temp.FullName, "missing"));
            var clock = new Clock();
            using var watcher = new LocalWatcher(clock);
            Expect(watcher.Configure(missing) == LocalChange.None, "unavailable install");
            Expect(watcher.Configure(roots) == LocalChange.All, "initial watches");
            Expect(watcher.Configure(roots) == LocalChange.None && watcher.Poll() == LocalChange.None, "idle watches");
            var local = stable.CreateSubdirectory(@"Data\r");
            Expect(watcher.Configure(roots) == LocalChange.StablePlays, "new local replay folder");
            Expect(watcher.Configure(roots) == LocalChange.None, "same watchers retained");

            // Continuous DB writes must not force a scan every poll or starve sync.
            for (int i = 0; i <= 10; i++)
            {
                File.AppendAllText(scores, "!");
                var expected = i == 10 ? LocalChange.StablePlays : LocalChange.None;
                Expect(watcher.Poll() == expected, "score debounce and maximum wait");
                clock.Advance(2);
            }
            watcher.Configure(missing);
            watcher.Configure(roots);
            File.WriteAllText(Path.Combine(songs.FullName, "cover.jpg"), "unrelated");
            File.WriteAllText(Path.Combine(bucket.FullName, new string('b', 64)), "wrong bucket");
            File.WriteAllText(Path.Combine(local.FullName, "play.osr"), "replay");
            WaitFor(LocalChange.StablePlays);

            watcher.Configure(missing);
            watcher.Configure(roots);
            File.WriteAllText(Path.Combine(songs.FullName, "chart.osu"), "map");
            File.WriteAllText(Path.Combine(bucket.FullName, new string('a', 64)), "hash");
            WaitFor(LocalChange.StableMaps | LocalChange.Lazer);

            var custom = temp.CreateSubdirectory("custom");
            File.WriteAllText(Path.Combine(stable.FullName, "osu!.test.cfg"), "BeatmapDirectory=" + custom.FullName);
            Expect(watcher.Configure(roots) == LocalChange.StableMaps, "custom Songs location");
            saved.Delete();
            Expect(watcher.Configure(roots) == LocalChange.StablePlays, "missing replay folder");
            Expect(watcher.Configure(missing) == LocalChange.All, "disconnect both clients");
            clock.Advance(30);
            Expect(watcher.Poll() == LocalChange.None, "stale callbacks discarded");

            void WaitFor(LocalChange wanted)
            {
                // Allow actual OS callbacks to run, but advance the quiet interval
                // on the test clock so successful checks never sleep for seconds.
                LocalChange seen = LocalChange.None;
                bool ready = SpinWait.SpinUntil(() =>
                {
                    clock.Advance(1);
                    seen |= watcher.Poll();
                    return (seen & wanted) == wanted;
                }, TimeSpan.FromSeconds(2));
                Expect(ready && seen == wanted, $"expected {wanted}, received {seen}");
            }
        }
        finally
        {
            if (temp.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && temp.Name.StartsWith("OrbitWatcher-", StringComparison.Ordinal)
                && !temp.Attributes.HasFlag(FileAttributes.ReparsePoint))
                temp.Delete(true);
        }
    }
}
