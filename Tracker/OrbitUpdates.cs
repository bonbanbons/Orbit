using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Principal;

[assembly: InternalsVisibleTo("Checks")]

namespace Orbit;

public sealed record UpdateStatus(string Version,bool Supported,bool Automatic,string State,
    string Message,string? Available=null,DateTimeOffset? LastChecked=null);

/// The update feed only accepts stable releases signed by the Orbit publisher.
/// Neither OAuth credentials nor the player's profile participate in these requests.
public sealed class OrbitUpdates : IDisposable
{
    const string PinnedKey="MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEanK/yzo0+UXaX1FQfaBG2wqUGO78BqNE/FwpCkz6tirIJttgw03OksruP1hPaK0/3Q+FmLAbPmLDfficjCLlgw==";
    const string ApplySwitch="--apply-orbit-update";
    const string Feed="https://github.com/bonbanbons/Orbit/releases/";
    const string Paused="Automatic updates are off. Check and install requests a single update.";
    static readonly string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","updates");
    static string Current=>typeof(OrbitUpdates).Assembly.GetName().Version!.ToString(3);
    static bool Desktop()
    {
        if(!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)return false;
#pragma warning disable IL3000 // An empty location distinguishes the single-file release from a development build.
        if(typeof(OrbitUpdates).Assembly.Location.Length!=0)return false;
#pragma warning restore IL3000
        using var user=WindowsIdentity.GetCurrent();
        return !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
    }

    readonly UpdateFiles files;
    readonly HttpClient client;
    readonly object gate=new();
    readonly SemaphoreSlim wake=new(0,1);
    CancellationTokenSource? active;
    volatile UpdateStatus status;
    public UpdateStatus Status=>status;

    public OrbitUpdates(bool desktop):this(Environment.ProcessPath??"",home,Current,PinnedKey,
        new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false},desktop && Desktop()){}

    internal OrbitUpdates(string exe,string directory,string current,string key,HttpMessageHandler transport,bool desktop=true)
    {
        files=new(exe,directory,current,key);
        client=new(transport){Timeout=TimeSpan.FromSeconds(40)};
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Orbit",current));
        bool supported=desktop && files.Supported;
        bool automatic=supported && files.Automatic;
        status=new(current,supported,automatic,supported?"idle":"unsupported",
            supported?(automatic?"":Paused):"Updates require the installed or portable Orbit.exe running as a regular user from a local folder.");
    }

    public void SetAutomatic(bool enabled)
    {
        lock(gate){
            if(!status.Supported || status.Automatic==enabled)return;
            files.Automatic=enabled;
            status=status with{Automatic=enabled,State="idle",Available=null,Message=enabled?"":Paused};
            if(enabled)CheckNow();
            else{
                active?.Cancel();
                active=null;
                wake.Wait(0);
                files.Discard();
            }
        }
    }

    /// A manual check requests this update once, even if periodic checks are off.
    public void CheckNow()
    {
        lock(gate){
            if(!status.Supported || status.State is "ready" or "checking" or "downloading")return;
            status=status with{State="checking",Message="Checking GitHub for updates…"};
            if(wake.CurrentCount==0)wake.Release();
        }
    }

    public async Task RunAsync(CancellationToken shutdown)
    {
        if(!status.Supported)return;
        if(status.Automatic)CheckNow();
        try{
            while(!shutdown.IsCancellationRequested){
                bool signaled=await wake.WaitAsync(TimeSpan.FromDays(1),shutdown);
                using var job=CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                job.CancelAfter(TimeSpan.FromMinutes(15));
                lock(gate){
                    if(status.State=="ready" || (!status.Automatic && (!signaled || status.State!="checking")))continue;
                    active=job;
                    status=status with{State="checking",Message="Checking GitHub for updates…"};
                }
                try{
                    string? version=await StageAsync(job.Token);
                    lock(gate){
                        if(job.IsCancellationRequested)job.Token.ThrowIfCancellationRequested();
                        status=status with{State=version==null?"current":"ready",Available=version,LastChecked=DateTimeOffset.UtcNow,
                            Message=version==null?"Orbit is up to date.":$"Orbit {version} will install when you close the app."};
                    }
                }
                catch(Exception error) when(error is not OutOfMemoryException){
                    lock(gate){
                        if(!shutdown.IsCancellationRequested && active==job)
                            status=status with{State="error",Available=null,Message=error switch {
                                InvalidDataException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or FormatException
                                    => "The update couldn’t be verified. Your current version is unchanged.",
                                UnauthorizedAccessException or IOException
                                    => "Check free space and write access to the Orbit folder, then try again.",
                                _ => "Couldn’t check or download the release. Check your connection and try again."
                            }};
                    }
                }
                finally{
                    lock(gate){
                        if(active!=job)files.Discard();
                        active=null;
                    }
                }
            }
        }catch(OperationCanceledException) when(shutdown.IsCancellationRequested){}
    }

    async Task<string?> StageAsync(CancellationToken token)
    {
        // An interrupted shutdown can leave a completed, verified update. Re-check
        // its signature, hash and version even when the computer is now offline.
        if(files.Resume() is { } pending)return pending;
        using var manifest=new MemoryStream();
        await DownloadAsync(Feed+"latest/download/Orbit-update.json",manifest,UpdateFiles.MaxManifest,token);
        byte[] bytes=manifest.ToArray();
        var release=files.CheckManifest(bytes);
        if(release==null)return null;
        lock(gate){
            token.ThrowIfCancellationRequested();
            status=status with{State="downloading",Available=release.Version,LastChecked=DateTimeOffset.UtcNow,
                Message=$"Downloading Orbit {release.Version}…"};
        }
        using var archive=files.CreateArchive(release);
        await DownloadAsync(Feed+"download/v"+release.Version+"/Orbit-Windows-x64.zip",archive,release.Bytes,token);
        files.Stage(archive,release,bytes,token);
        return release.Version;
    }

    // Explicit redirects keep both the signed manifest and package on GitHub HTTPS.
    // The manifest cannot supply a download URL, destination or command.
    async Task DownloadAsync(string url,Stream output,long limit,CancellationToken token)
    {
        var uri=new Uri(url);
        for(int hops=0;hops<5;hops++){
            if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" ||
                uri.IdnHost is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException();
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next){
                uri=new Uri(uri,next);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException();
            await using var input=await response.Content.ReadAsStreamAsync(token);
            var buffer=new byte[81920];
            int count;
            while((count=await input.ReadAsync(buffer,token))>0){
                if((limit-=count)<0)throw new InvalidDataException();
                await output.WriteAsync(buffer.AsMemory(0,count),token);
            }
            return;
        }
        throw new InvalidDataException();
    }

    public void InstallOnExit()
    {
        if(status.State!="ready")return;
        try{
            using var runner=files.PrepareHelper();
            var start=new ProcessStartInfo(runner.Name){
                WorkingDirectory=Path.GetDirectoryName(runner.Name)!,UseShellExecute=false,CreateNoWindow=true
            };
            start.ArgumentList.Add(ApplySwitch);
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(files.Target);
            using var child=Process.Start(start);
        }catch(Exception e) when(e is not OutOfMemoryException){ /* Retry the verified update on the next launch. */ }
    }

    public static bool TryApply(string[] args)
    {
        if(args.Length==0 || args[0]!=ApplySwitch)return false;
        try{
            if(args.Length!=3 || !int.TryParse(args[1],out int id) || id<=0 || !Desktop())return true;
            var target=new UpdateFiles(args[2],home,Current,PinnedKey);
            if(!target.IsHelper(Environment.ProcessPath))return true;
            try{
                using var parent=Process.GetProcessById(id);
                if(!parent.WaitForExit(30000))return true;
            }catch(ArgumentException){ /* The desktop process already exited. */ }
            target.Apply();
        }catch(Exception e) when(e is not OutOfMemoryException){ /* Never launch the desktop shell on an update failure. */ }
        return true;
    }

    public void Dispose(){client.Dispose();wake.Dispose();}
}
