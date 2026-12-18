using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Orbit;

/// A window owns the lifetime of the desktop instance. The system browser handles
/// the entire OAuth grant. The embedded control never renders a third-party origin.
public sealed class DesktopSession(string origin)
{
    public const string Header = "X-Orbit-Desktop";
    public string Nonce { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private string? state;
    private volatile OrbitForm? window;

    public async Task<string?> ChooseFolderAsync(bool lazer,CancellationToken cancellation)
    {
        var form=window??throw new InvalidOperationException("Open the Orbit window to choose a folder.");
        return await form.InvokeAsync<string?>(()=>
        {
            using var dialog=new FolderBrowserDialog{
                Description=lazer?"Choose your osu!lazer data folder":"Choose your osu!stable game folder",
                ShowNewFolderButton=false,UseDescriptionForTitle=true
            };
            return dialog.ShowDialog(form)==DialogResult.OK ? GameFolders.Validate(dialog.SelectedPath,lazer) : null;
        },cancellation);
    }

    public bool LaunchLogin(string url)
    {
        var target = new Uri(url);
        string? next = QueryHelpers.ParseQuery(target.Query)["state"];
        if (target.Scheme != "https" || string.IsNullOrWhiteSpace(next))
            throw new InvalidOperationException("Invalid sign-in address.");
        Volatile.Write(ref state, next);
        return OpenBrowser(target);
    }

    public bool Accepts(string? callbackState) => !string.IsNullOrEmpty(callbackState) && Volatile.Read(ref state) == callbackState;
    public bool Complete(string? callbackState, string result)
    {
        // A second Connect click may have opened a new browser tab while this one was waiting.
        var expected = Volatile.Read(ref state);
        if (expected == null || expected != callbackState ||
            !ReferenceEquals(Interlocked.CompareExchange(ref state, null, expected), expected)) return false;
        window?.Post(w => w.FinishLogin(result));
        return true;
    }

    internal static bool OpenBrowser(Uri target)
    {
        try
        {
            if (target.Scheme != "https" || target.UserInfo != "") return false;
            using var process = Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    public static IResult FinishPage(string? result)
    {
        var (title, body) = result switch
        {
            "connected" => ("Account connected", "Return to Orbit. Your scores and available replays will appear as they sync."),
            "retry" => ("Account connected", "Score sync couldn’t finish. Return to Orbit and select Sync now to retry."),
            "denied" => ("Access declined", "You can use local replays or select Connect osu! in Orbit when you’re ready."),
            "expired" => ("Sign-in link expired", "Use the newest sign-in tab. If it has expired, select Connect osu! again in Orbit."),
            "network" => ("Connection interrupted", "Check your internet connection, then select Connect osu! again in Orbit."),
            "client" => ("Orbit registration rejected", "The publisher needs to check Orbit’s registration with osu!. You can still use local replays."),
            "unavailable" => ("Sign-in temporarily unavailable", "Wait a few minutes, then select Connect osu! in Orbit. Local replays are still available."),
            "storage" => ("Couldn’t save your login", "Check free disk space and write access to your Windows profile, then connect again in Orbit."),
            _ => ("Sign-in was not completed", "Return to the Orbit app to start a new sign-in.")
        };
        return Results.Content($$"""
            <!doctype html><html lang="en"><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{title}} · Orbit</title><style>
            body{background:#101115;color:#f4f5fd;font:17px/1.55 system-ui,sans-serif;margin:0;display:grid;place-items:center;min-height:100dvh}
            main{padding:2rem;max-width:26rem}b{color:#cbf880;font-size:1.3rem}h1{line-height:1.15;letter-spacing:-.04em}p{color:#c1c2cf}small{color:#aeb1c0}
            </style><main><b>Orbit</b><h1>{{title}}</h1><p>{{body}}</p><small>You can close this browser tab.</small></main></html>
            """, "text/html; charset=utf-8");
    }

    public Task RunAsync(string root, EventWaitHandle activate, CancellationToken quit, Func<string>? connect)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using var form = new OrbitForm(origin, root, Nonce, connect, LaunchLogin);
                window = form;
                form.Load += (_, _) => { if (quit.IsCancellationRequested) form.Close(); };
                using var stop = quit.Register(() => form.Post(w => w.Close()));
                var signal = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => form.Post(w => w.FocusWindow()), null, -1, false);
                try { Application.Run(form); }
                finally { signal.Unregister(null); window = null; }
                done.SetResult();
            }
            catch (Exception e) { done.SetException(e); }
        }) { Name = "Orbit desktop" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    public static void ReportStartupError(Exception e)
    {
        string message = e switch
        {
            IOException when e.InnerException is Microsoft.AspNetCore.Connections.AddressInUseException =>
                "Another application is using port 39127. Close the other Orbit instance or free that port and try again.",
            UnauthorizedAccessException or IOException => "Orbit could not open its local data. Check disk space and access to your local Orbit folder.",
            _ => "Orbit could not start. Check that the Microsoft Edge WebView2 Runtime is installed and try again."
        };
        MessageBox.Show(message, "Orbit", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}

internal sealed partial class OrbitForm : Form
{
    private readonly string origin;
    private readonly string profile;
    private readonly string nonce;
    private readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(14, 15, 18) };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

    public OrbitForm(string origin, string root, string nonce, Func<string>? connect, Func<string,bool> openLogin)
    {
        this.origin = origin;
        this.nonce = nonce;
        profile = Path.Combine(root, "window");
        Text = "Orbit";
        BackColor = view.DefaultBackgroundColor;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        var area = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1366, 768);
        MinimumSize = new Size(Math.Min(680, area.Width), Math.Min(500, area.Height));
        Size = new Size(Math.Min(1440, (int)(area.Width * .92)), Math.Min(980, (int)(area.Height * .91)));
        if (area.Width <= 1400 || area.Height <= 850) WindowState = FormWindowState.Maximized;
        if (Environment.ProcessPath is string exe)
            Icon = Icon.ExtractAssociatedIcon(exe);
        Controls.Add(view);
        Shown += (_, _) =>
        {
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            if(connect == null) Initialize();
            else ShowWelcome(connect, openLogin);
        };
    }

    public void Post(Action<OrbitForm> fn)
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        try { BeginInvoke(() => { if (!IsDisposed && !Disposing) fn(this); }); }
        catch (InvalidOperationException) { /* Window closed during dispatch. */ }
    }

    public void FocusWindow()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    public void FinishLogin(string result)
    {
        initialPath = "/?auth=" + result;
        if (welcome != null) OpenTracker();
        else if (initialized) view.CoreWebView2?.Navigate(origin + initialPath);
        FocusWindow();
    }

    private bool Local(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.UserInfo == "" && uri.GetLeftPart(UriPartial.Authority) == origin;

    private static void ConfigureWebViewLoader()
    {
        // A single-file host extracts native components under its per-bundle
        // directory. The SDK normally searches next to the managed assembly,
        // which does not have its own file in this build. Pin the x64 loader
        // from the SDK version in Orbit.csproj instead of trusting a loose DLL.
        const string digest = "AAB9CEDC175F7C4173A864E4D8B5708CCDE7A2BD5FD07EA7365E85944E6AAFF3";
        var locations = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(AppContext.BaseDirectory);
        foreach (var location in locations)
        {
            foreach (var directory in new[] { Path.Combine(location, "runtimes", "win-x64", "native"), location })
            {
                var file = Path.Combine(directory, "WebView2Loader.dll");
                if (!File.Exists(file)) continue;
                using var stream = File.OpenRead(file);
                if (Convert.ToHexString(SHA256.HashData(stream)) != digest) continue;
                CoreWebView2Environment.SetLoaderDllFolderPath(directory);
                return;
            }
        }
        throw new DllNotFoundException("Microsoft WebView2 SDK loader is missing or corrupted.");
    }

    private bool initialized;
    private string initialPath = "/";
    private async void Initialize()
    {
        try
        {
            ConfigureWebViewLoader();
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (IsDisposed || Disposing) return;
            await view.EnsureCoreWebView2Async(env);
            if (IsDisposed || Disposing) return;
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, e) => { if (!Local(e.Uri)) e.Cancel = true; };
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (e.IsUserInitiated && Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
                    uri.IsDefaultPort && uri.Host is "osu.ppy.sh" or "github.com")
                    DesktopSession.OpenBrowser(uri);
            };
            // This random header is confined to requests for the local server. Neither
            // the external OAuth browser nor another local page can read the library.
            core.AddWebResourceRequestedFilter(origin + "/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (Local(e.Request.Uri)) e.Request.Headers.SetHeader(DesktopSession.Header, nonce);
            };
            core.DownloadStarting += SaveDrill;
            initialized = true;
            core.Navigate(origin + initialPath);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (IsDisposed) return;
            if (MessageBox.Show(this, "Orbit needs Microsoft Edge WebView2 Runtime. Open Microsoft’s official download page?",
                "Orbit", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                DesktopSession.OpenBrowser(new Uri("https://developer.microsoft.com/microsoft-edge/webview2/"));
            Close();
        }
        catch (Exception e)
        {
            if (IsDisposed || Disposing) return;
            MessageBox.Show(this, "The desktop window could not start. Check WebView2 and your available disk space, then try again.\n\n" +
                e.GetType().Name + " (" + e.HResult.ToString("X8") + ")", "Orbit", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private void SaveDrill(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var download = e.DownloadOperation;
        e.Handled = true;
        if (!Local(view.Source?.AbsoluteUri) || !download.Uri.StartsWith("blob:" + origin + "/", StringComparison.Ordinal)
            || !Path.GetExtension(e.ResultFilePath).Equals(".osz", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            return;
        }

        // WebView2 callbacks are not re-entrant. Defer the modal picker until
        // the callback has returned and complete only after a location is chosen.
        var pending = e.GetDeferral();
        BeginInvoke(() =>
        {
            try
            {
                using var save = new SaveFileDialog
                {
                    Title = "Save Orbit practice pack",
                    Filter = "osu! beatmap package (*.osz)|*.osz",
                    FileName = Path.GetFileName(e.ResultFilePath),
                    DefaultExt = "osz",
                    AddExtension = true,
                    OverwritePrompt = true,
                    RestoreDirectory = true
                };
                if (save.ShowDialog(this) != DialogResult.OK || !Path.GetExtension(save.FileName).Equals(".osz", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    return;
                }
                e.ResultFilePath = save.FileName;
                download.StateChanged += (_, _) =>
                {
                    if (download.State == CoreWebView2DownloadState.Interrupted)
                        Post(w => MessageBox.Show(w, "The practice pack could not be saved. Check the folder and available disk space.",
                            "Orbit", MessageBoxButtons.OK, MessageBoxIcon.Warning));
                };
            }
            catch { e.Cancel = true; }
            finally { pending.Complete(); }
        });
    }
}
