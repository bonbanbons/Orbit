using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Orbit;

public record GameRoots(string? Lazer, string? Stable);

/// Read-only discovery. A pinned location stays pinned even when its drive is offline.
public static class GameFolders
{
    static readonly string[] clients = ["osu!", "osu!lazer", "osu!(lazer)"];
    static readonly StringComparer paths = StringComparer.OrdinalIgnoreCase;
    static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu");

    public static GameRoots Detect(string? lazerOverride, string? stableOverride, string? lastLazer, string? lastStable)
    {
        bool autoLazer = string.IsNullOrWhiteSpace(lazerOverride), autoStable = string.IsNullOrWhiteSpace(stableOverride);
        string? lazer = Resolve(lazerOverride, true), stable = Resolve(stableOverride, false);
        if (!autoLazer && !autoStable) return new(lazer, stable);

        // Both clients ship as osu!.exe. Check the files beside the active executable.
        foreach (string executable in RunningClients())
        {
            if (autoLazer) lazer ??= Resolve(executable, true);
            if (autoStable) stable ??= Resolve(executable, false);
        }
        if (autoLazer && lazer == null)
        {
            // A move made from inside lazer can leave a valid but stale previous library.
            var roaming = Resolve(Roaming, true);
            lazer = roaming != null && !paths.Equals(roaming, Roaming) ? roaming : Resolve(lastLazer, true) ?? roaming;
        }
        if (autoStable && stable == null)
        {
            stable = Resolve(lastStable, false);
            try { stable ??= Resolve(StableReader.Detect(), false); }
            catch (Exception e) when (Unavailable(e)) { }
        }
        return new(lazer, stable);
    }

    public static string? Validate(string? path, bool lazer)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return Resolve(path, lazer) ?? throw new InvalidDataException(lazer
            ? "Choose the local osu!lazer data folder containing client.realm and files. Linked folders aren't supported."
            : "Choose the local osu!stable folder containing Songs, Replays, Data/r or scores.db. Linked folders aren't supported.");
    }

    static string? Resolve(string? input, bool lazer)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            string path = input.Trim().Trim('"');
            if (!LocalPath(path)) return null;
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            bool executable = paths.Equals(Path.GetExtension(path), ".exe") &&
                clients.Contains(Path.GetFileNameWithoutExtension(path), paths);
            if (executable || paths.Equals(Path.GetFileName(path), lazer ? "client.realm" : "scores.db"))
            {
                string? parent = Path.GetDirectoryName(path);
                if (parent == null || !IsLocalFolder(parent) || !RegularFile(path)) return null;
                path = parent;
            }
            if (!IsLocalFolder(path)) return null;
            if (!lazer)
            {
                if (RegularFile(Path.Combine(path, "scores.db")) || IsLocalFolder(Path.Combine(path, "Songs")) ||
                    IsLocalFolder(Path.Combine(path, "Replays")) || IsLocalFolder(Path.Combine(path, "Data", "r")) ||
                    (RegularFile(Path.Combine(path, "osu!.db")) && IsLocalFolder(StableReader.Songs(path)))) return path;
                return null;
            }

            // osu-framework uses the executable directory in portable mode and
            // %APPDATA%\osu otherwise. The data itself may have been moved again.
            if (!RegularFile(Path.Combine(path, "framework.ini")) && !RegularFile(Path.Combine(path, "client.realm")) &&
                !RegularFile(Path.Combine(path, "storage.ini")) && RegularFile(Path.Combine(path, "osu.Game.dll")))
            {
                path = Roaming;
                if (!IsLocalFolder(path)) return null;
            }
            string? moved = StorageLocation(path);
            if (moved != null)
            {
                if (!IsLocalFolder(moved)) return null;
                path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(moved));
            }
            return RegularFile(Path.Combine(path, "client.realm")) && IsLocalFolder(Path.Combine(path, "files")) ? path : null;
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    // Read only FullPath, never arbitrary game configuration or command lines.
    static string? StorageLocation(string folder)
    {
        string config = Path.Combine(folder, "storage.ini");
        if (!RegularFile(config)) return null;
        using var file = File.Open(config, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = file.Length;
        if (length > 65536) return null;
        byte[] bytes = new byte[length];
        file.ReadExactly(bytes);
        using var reader = new StringReader(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        while (reader.ReadLine() is string line)
        {
            int split = line.IndexOf('=');
            if (split < 0 || !paths.Equals(line[..split].Trim(), "FullPath")) continue;
            var value = line[(split + 1)..].Trim().Trim('"');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        return null;
    }

    static bool Unavailable(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException
        or NotSupportedException or System.Security.SecurityException or InvalidOperationException or Win32Exception;

    static bool LocalPath(string path) => Path.IsPathFullyQualified(path) && path[0] is not ('\\' or '/') &&
        path.IndexOf(':', 2) < 0;

    public static bool IsLocalFolder(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !LocalPath(path)) return false;
            var folder = new DirectoryInfo(path);
            if (folder.Parent == null || new DriveInfo(folder.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable))
                return false;
            // Check ancestors first, without opening anything below a junction.
            var parents = new Stack<DirectoryInfo>();
            for (var d = folder; d != null; d = d.Parent) parents.Push(d);
            return parents.All(d => d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint));
        }
        catch (Exception e) when (Unavailable(e)) { return false; }
    }

    static bool RegularFile(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    static List<string> RunningClients()
    {
        var results = new List<string>();
        if (!OperatingSystem.IsWindows()) return results;
        try
        {
            using var current = Process.GetCurrentProcess();
            using var user = WindowsIdentity.GetCurrent();
            int session = current.SessionId;
            foreach (string name in clients)
            foreach (var game in Process.GetProcessesByName(name))
            using (game)
            {
                try
                {
                    if (game.SessionId != session) continue;
                    // Query only identity and executable location, never game memory.
                    using var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, game.Id);
                    if (process.IsInvalid || !OpenProcessToken(process, 8 /* TOKEN_QUERY */, out var token)) continue;
                    using (token)
                    using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                    {
                        if (user.User == null || owner.User == null || !user.User.Equals(owner.User)) continue;
                        int size = 32768;
                        var path = new StringBuilder(size);
                        if (QueryFullProcessImageName(process, 0, path, ref size)) results.Add(path.ToString());
                    }
                }
                catch (Exception e) when (Unavailable(e)) { } // closed or inaccessible
            }
        }
        catch (Exception e) when (Unavailable(e)) { }
        return results;
    }

    [DllImport("kernel32.dll")]
    static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("advapi32.dll")]
    static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int size);
}
