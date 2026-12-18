# Orbit

**A Windows desktop tracker for osu!standard on stable and lazer.** Find recurring misses in your replays, discover ranked maps for your next pp goal and build practice maps around your timing and aim.

[Download Orbit for Windows x64](https://github.com/bonbanbons/Orbit/releases/latest/download/Orbit-Setup.exe) · [Portable ZIP](https://github.com/bonbanbons/Orbit/releases/latest/download/Orbit-Windows-x64.zip) · [All releases](https://github.com/bonbanbons/Orbit/releases)

1. Run **Orbit-Setup.exe** and select **Install**. Orbit opens in its own Windows window.
2. Click **Connect osu!** and approve access on osu.ppy.sh. Orbit returns to your scores automatically. You can also choose **Use local replays** and connect later in Settings.
3. Open **Gain pp** to search ranked maps for a target accuracy. Choose **Beatmaps → Best rated** for a specific skill, or **Replay practice** to revisit local maps where you missed that pattern.
4. In **Replay lab**, open a play, select a possible break, jump, stream or extra input and choose **Train this pattern**. Open the saved practice pack in stable or lazer.

**Upgrading from 1.0.x?** Close Orbit and install 1.1.0 or later once. Automatic updates are on by default. Orbit checks GitHub on launch and daily, downloads newer signed releases, then installs them after you close the app. Open **Settings → App updates** to check now or pause updates. See the [update and release guide](Installer/Updates.md) for verification, recovery and publishing.

Windows 10 or 11 x64 and the [Microsoft WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) are required. The .NET runtime is included. The installer lacks an Authenticode certificate and Windows may show a publisher warning. There is no telemetry or remote training. Orbit is an independent project unaffiliated with ppy.

See [Getting started](Getting-started.txt) and the [field guide](Field-Guide.md). The guide covers scoring, pp, rankings, complementary practice ideas and linked references.

![Orbit overview showing a rhythm practice suggestion, score history and skill breakdown with sample data](Overview.png)

*The screenshot uses a test profile and sample scores. Your own charts come from your scores and available replays.*

## Build and run

Use PowerShell on Windows with the .NET 10 SDK. Run `./Build.ps1` to embed the library reader, interface and local calculator, fetch the checksum-pinned NSIS compiler, and build both `publish/Orbit-Setup.exe` and a portable ZIP. A plain `dotnet run` of Tracker does not embed the reader. The installer creates a per-user Start menu shortcut and an optional desktop shortcut.

The WinForms app uses the Microsoft Edge WebView2 Runtime and an internal loopback service at `http://127.0.0.1:39127`. The address must be available. Only external links and osu! consent open the default browser. Pass `--headless` for isolated development tests without the desktop window and its private session header. Set `ORBIT_DATA` to a test folder. The reader executable is extracted into a per-user tools folder with its hash checked against the embedded executable.

### Public distribution

The default build uses the [hosted sign-in service](HostedService/README.md) deployed at https://orbit-osu-connect.kind-owl-1483.chatgpt.site. The publisher registers one OAuth application. Players click **Connect osu!** and approve access on the official osu! website. No developer secret ships with the installer. Check the service's [/health](https://orbit-osu-connect.kind-owl-1483.chatgpt.site/health) for registration status. An independent operator can use a separate origin with `./Build.ps1 -LoginService https://login.example.org`. There is also an [alternative .NET server](LoginService/README.md).

Players never enter client credentials. The browser handles osu! authorization and opens external beatmap links. The Windows app stores the login under the current Windows user and renews it when needed. Use Settings to disconnect.

[Report a problem](https://github.com/bonbanbons/Orbit/issues) without attaching credentials, private account information or raw replays. Developers should review the [osu! API terms](https://osu.ppy.sh/docs/index.html#terms-of-use) before operating a service.

## Automatic sync

Leave Orbit open or minimized. **Automatic sync** is on by default. Orbit scans on startup and watches for new scores, replays and beatmaps while you play. It waits briefly for writes to finish, retries busy files and checks again after missed notifications. You can use any screen. Closing Orbit stops the watcher.

**Settings → Game folders** shows the detected paths. Orbit checks for clients running under your Windows account and session, remembered locations, moved lazer storage and standard installations. **Browse** pins a folder independently for each client. Choose the stable installation folder or the lazer data folder with `client.realm` and `files`. A disconnected drive keeps its selection. **Use automatic** restores detection. Turn off automatic sync to use **Sync now** on demand.

Orbit analyzes local files before checking the connected account. It checks recent and top scores about every two minutes. Available online replays fill gaps when a local replay is missing or unreadable. If only the beatmap is missing, Orbit requests just that chart. A replay that arrives later can complete an existing score. Private or unavailable replays still need the original local files.

## What is measured

- **Practice difficulty** compares the rating from [osu! search](https://github.com/ppy/osu-web/blob/master/app/Http/Controllers/BeatmapsetsController.php#L357-L368) with Orbit’s training target. If search omits the rating, Orbit labels the value it calculates from synced pp using the [osu!standard formula](https://github.com/ppy/osu-web/blob/master/app/Models/UserStatistics/Model.php#L81-L91). Orbit’s own estimate uses the last attempt on up to 40 distinct unmodified maps, starting at the median of up to 20 clears. It adjusts for pass rate, accuracy, misses and available combo-risk evidence within 0.40 stars. Choose either rating to look up ranked maps for your selected skill.
- The library readers use a read-only snapshot of lazer's Realm database and direct stable file reads. Select the game root, not the Songs directory. Stable also uses its configured beatmap directory, scores.db, and cached no-mod star ratings where available. Drive links, junctions and unsupported database revisions can limit discovery. Manual uploads accept .osr, .osu and .osz. The import only reads difficulty files from map packs.
- Orbit identifies beatmaps by MD5 and merges plays by player, map, timestamp and judgement data, or a matching online score ID. Different revisions require their original chart. Scores can exist without replay files. The in-app selector separates players, but is not an access-control boundary.
- Official profile and score results are shown when supplied. Local estimates never award pp. The [recent endpoint](https://github.com/ppy/osu-web/blob/59d44e1/app/Models/Solo/Score.php#L253-L270) covers the past day, up to 100 scores. The [top list](https://github.com/ppy/osu-web/blob/59d44e1/app/Models/Traits/UserScoreable.php#L29-L39) covers up to 200 distinct maps. User-selected [map history](https://osu.ppy.sh/docs/index.html#get-a-user-beatmap-scores) provides additional retained scores. Orbit never assumes this list is complete. When enabled, a sync queues available replays from the connected player’s known scores. Loading map history also adds eligible replays. Orbit only fetches files the API makes available.
- Replay lab matches new left or right presses to nearby targets using mod-adjusted timing and circle size. HR, EZ, DT, HT and matching rate variants are handled. Advanced mods with altered input or geometry are excluded. UR and bias use matched real-time offsets. The replay inspector compares estimated and saved totals when possible. Stacking, spinners, slider tracking and client note lock can change the result. An unheld interior tick or repeat can indicate a slider break. The saved score takes priority.
- **Movement & inputs** shows sampled jump trajectories, timing drift in bursts and streams, missing taps, keys held over a target and extra presses near assigned taps. Repeated sides and extra inputs are observations. They do not reduce the saved score or imply a hardware fault. See the [interpretation guide](Field-Guide.md#review-a-replay).
- Orbit groups circle sequences into large jumps, tightly timed groups of 5–9 notes, sustained runs of 10 or more, changes in interval and general timing. Slider heads are counted separately. A fast gap is at most 156 ms, with an adjustment for the tempo of generated drills. These are heuristics. On a chart with unusual timing or overlapping objects, inspect the original result as well.
- Skill percentages show the share of considered notes with an on-target press in the Great window and no detected slider release. Focus ranks recurring errors with extra weight for unmatched targets and a small-sample penalty. At least two plays and 24 targets are needed for priority. Otherwise the most frequent category is shown. A low clean rate on a tiny sample can be less urgent than a common issue across many plays.
- For practice tempo, Orbit uses median map BPM or fast-gap subdivisions on relevant plays. It combines the latest 30 matching samples with the full matching history, giving the recent rate 75% weight. It starts at 85%, 94% or 100% of the baseline according to clean rate. The trainer adapts spacing, AR, OD and CS to play history, and can select a pulse-and-pairs rhythm when the measured gaps support it. The user can override the defaults. Repeat attempts compares the first and last halves of up to 12 matching plays, excluding a middle play for an odd count.
- **Beatmaps** combines local replay evidence with the [osu! ranked catalog](https://github.com/ppy/osu-web/blob/59d44e1/app/Http/Controllers/BeatmapsetsController.php#L376-L401). **Best rated** preserves osu!’s community rating order. Pick **Any difficulty** to include every star level. Orbit shows one difficulty per set, chosen by proximity to your star rating and tempo. Tags and ratings apply to the set, so a difficulty may vary. **Replay practice** gives priority to recent errors on the chosen skill and skips mastered maps.
- **Mastery** is a coaching heuristic requiring two passes with at least 98% accuracy and zero misses within the last five attempts under matching mods and rate. Full combo is required when the maximum is known. Custom and assisted plays are excluded. A mastered no-mod chart can prompt HR, HD or DT based on map difficulty and pace.
- **Gain pp** searches the online ranked catalog, including uninstalled maps. Clear Target stars to search all difficulties. Compare six actual charts at a time and advance through results pages. This ranks the charts evaluated so far by estimated gain. **On this PC** offers an offline comparison. The bundled rosu-pp-js calculator estimates full-combo scores under stable or lazer rules for the chosen accuracy and mods. It replaces a previous best on each difficulty and recalculates the weighted total. Incomplete history, bonus pp and server-side changes can affect actual gains.
- Training packs use new procedural patterns and an original synthesized Ogg track. They contain three unranked difficulties with a two-bar count-in. The app saves a file for the player to open in their chosen client.

## Replay downloads and storage

In **Replay lab**, you can start or stop background analysis, open an individual replay, or filter for plays that are ready to watch. **Stop** pauses downloads for this session. Select **Download and analyze** to resume immediately. With automatic sync and replay downloads enabled, the next launch checks for missing files again. Orbit checks the player's ID and the beatmap checksum, then compares recorded presses and cursor positions with the targets. If osu! serves another chart revision, import the original .osu or .osz.

The queue checks new scores first. It spaces out requests for [osu!'s separate replay download limit](https://github.com/ppy/osu-web/blob/master/config/osu.php#L34-L37). If osu! requests a cooldown, wait and restart from Replay lab. Unavailable plays can be retried manually. No new login permission is required.

**Settings → Replay downloads** controls automatic analysis and the combined limit for replay files and downloaded charts. Orbit defaults to 256 MiB. Set 16 to 32,768 MiB, or set 0 to analyze in memory only. The cache removes least recently used files first and skips storage when a write would leave less than 256 MiB free on that drive. Reducing the limit applies immediately.

**Clear cache** stops downloads and removes files in Orbit's dedicated `online-cache` directory. Skill summaries and scores stay in the profile. A **Summary** entry lets you download and watch the replay again if it is still available. Cleanup excludes your game folders, local scans, imports and files from earlier versions that could have come from imports. The limit applies only to the download cache.

## Privacy and limitations

The local index, one backup, .osu files, .osr files and references to original backgrounds persist in `%LOCALAPPDATA%\Orbit\profile`. They are ordinary user-readable files. Windows DPAPI protects saved OAuth credentials. The game library and local data stay on the PC. Connecting authorizes direct calls to osu! for the requested profile, scores, charts and replays. Hosted login uses the publisher's service for authorization and token refresh. Clear history removes the Orbit library and login and turns off automatic sync to keep the library empty. To remove all Orbit support files, quit and delete the Orbit application data folder. No account deletion or game changes are needed.

The desktop app uses an internal service on IPv4 loopback and adds a private session header. Never expose this port to a network. Large collections need storage for chart and replay copies. Discovery reads game executable locations and folder settings locally. Online catalog searches send the selected star range, filters and any search words to osu!. The hosted service only handles authentication.

## Tests

Run from the source root on Windows. These checks use generated inputs and mocked network responses.

```powershell
dotnet run --project Checks -c Release
dotnet run --project StableChecks
dotnet run --project AccountChecks
node Checks/model.test.cjs
node Checks/dashboard.test.cjs
node Checks/pp.test.cjs
cd HostedService
node scripts/check.mjs
```

Use Node 24 for the JavaScript checks. No npm dependencies are required. The optional integration check `LibraryReader/Verify.ps1` reads installed lazer data. Run it against a quiet library after compiling the reader and supplying its path via `-Reader`.

## Research and credits

The starting reference was [DerTesti/fumen](https://github.com/DerTesti/fumen/tree/0fd0530aa5ba24ff642ff6ba524c583915cfe753), particularly its snapshot reader, pattern analysis, recommendations and account limitations. Orbit implements its own analysis and interface. See [ppy/osu](https://github.com/ppy/osu/blob/master/osu.Game/Scoring/Legacy/LegacyScoreDecoder.cs), [stable database layout](https://github.com/ppy/osu/wiki/Legacy-database-file-structure), [beatmap layout](https://osu.ppy.sh/wiki/en/Client/File_formats/osu_%28file_format%29), [osu!web API](https://osu.ppy.sh/docs/index.html) and [third-party notices](ThirdParty/Notices.md).
