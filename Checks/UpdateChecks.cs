using Orbit;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

/// Exercises the real signature, network, staging and replacement code in a
/// sandbox. The test publisher only exists in memory. No executable is started.
public static class UpdateChecks
{
    static void Check(bool condition,string why)
    {
        if(!condition)throw new Exception(why);
    }
    static void Reject(Action action,string why)
    {
        try{action();}
        catch(Exception e) when(e is InvalidDataException or CryptographicException or FormatException or JsonException){return;}
        throw new Exception(why);
    }

    sealed class Mock(byte[] metadata,byte[] archive,bool badRedirect=false):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            var uri=request.RequestUri!;
            Check(uri.Host=="github.com" && uri.AbsolutePath.StartsWith("/bonbanbons/Orbit/releases/"),"Unexpected host");
            Check(request.Headers.Authorization==null && !request.Headers.Contains("Cookie"),"No account headers");
            Calls++;
            if(badRedirect)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect){
                Headers={Location=new Uri("https://example.invalid/Orbit-update.json")}});
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){
                Content=new ByteArrayContent(uri.AbsolutePath.EndsWith(".json")?metadata:archive)});
        }
    }

    public static void Run()
    {
        var root=Directory.CreateTempSubdirectory("OrbitUpdates-");
        try{RunAsync(root.FullName).GetAwaiter().GetResult();}
        finally{
            if(root.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                root.Name.StartsWith("OrbitUpdates-") && !root.Attributes.HasFlag(FileAttributes.ReparsePoint))root.Delete(true);
        }
    }

    static async Task RunAsync(string root)
    {
        var target=Path.Combine(root,"Orbit.exe");
        var home=Path.Combine(root,"updates");
        var original="previous installation"u8.ToArray();
        File.WriteAllBytes(target,original);
        var app=typeof(OrbitUpdates).Assembly;
        string version=app.GetName().Version!.ToString(3);
        byte[] payload=File.ReadAllBytes(app.Location);
        byte[] Package(string name){
            using var raw=new MemoryStream();
            using(var archive=new ZipArchive(raw,ZipArchiveMode.Create,true)){
                using var output=archive.CreateEntry(name).Open();
                output.Write(payload);
            }
            return raw.ToArray();
        }
        var package=Package("Orbit.exe");
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string key=Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
        byte[] Encode(SignedUpdate data)=>JsonSerializer.SerializeToUtf8Bytes(data,JsonSerializerOptions.Web);
        byte[] Sign(SignedUpdate data)=>Encode(data with{
            Signature=Convert.ToBase64String(signer.SignData(data.Message(),HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))});
        var unsigned=new SignedUpdate(version,package.Length,Hash(package),Hash(payload),"");
        var metadata=Sign(unsigned);
        var files=new UpdateFiles(target,home,"0.0.1",key);
        Check(files.CheckManifest(metadata)?.Version==version,"Valid signed release");
        Check(new UpdateFiles(target,home,version,key).CheckManifest(metadata)==null,"Current build");
        Reject(()=>files.CheckManifest(Sign(unsigned with{Version="0.0.0"})),"Downgrade accepted");
        Reject(()=>files.CheckManifest(Sign(unsigned with{Version="1.1.0-beta"})),"Prerelease accepted");
        Reject(()=>files.CheckManifest(Sign(unsigned with{Bytes=long.MaxValue})),"Unbounded update");
        Reject(()=>files.CheckManifest(Encode(unsigned with {Signature=Convert.ToBase64String(new byte[64])})),"Unsigned release");
        var decoded=JsonSerializer.Deserialize<SignedUpdate>(metadata,JsonSerializerOptions.Web)!;
        Reject(()=>files.CheckManifest(Encode(decoded with{Version="9.9.9"})),"Version tampering");
        Reject(()=>files.CheckManifest(Encode(decoded with{ExeSha256=Hash(original)})),"Binary tampering");
        async Task<UpdateStatus> Poll(Mock mock,bool manual=false){
            using var service=new OrbitUpdates(target,home,"0.0.1",key,mock);
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var running=service.RunAsync(cancel.Token);
            try{
                if(manual){
                    Check(!service.Status.Automatic && mock.Calls==0,"Opt-out persisted");
                    service.CheckNow();
                }
                while(service.Status.State is "idle" or "checking" or "downloading")
                    await Task.Delay(20,cancel.Token);
                return service.Status;
            }finally{cancel.Cancel();await running;}
        }
        var blocked=new Mock(metadata,package,true);
        Check((await Poll(blocked)).State=="error" && blocked.Calls==1,"Foreign redirect refused");
        var wrong=package.ToArray();wrong[^1]^=1;
        Check((await Poll(new(metadata,wrong))).State=="error","Archive SHA-256 mismatch");
        var unsafeZip=Package("../Orbit.exe");
        var unsafeManifest=Sign(unsigned with{Sha256=Hash(unsafeZip),Bytes=unsafeZip.Length});
        Check((await Poll(new(unsafeManifest,unsafeZip))).State=="error","No path traversal from ZIP entries");
        var success=new Mock(metadata,package);
        Check((await Poll(success)).State=="ready" && success.Calls==2,"Staged verified release");
        Check(File.ReadAllBytes(target).SequenceEqual(original),"No replacement before exit");
        var resume=new Mock([],[]);
        Check((await Poll(resume)).State=="ready" && resume.Calls==0,"Verified offline resume");
        using(var off=new OrbitUpdates(target,home,"0.0.1",key,new Mock([],[]))){
            off.SetAutomatic(false);
            Check(files.Resume()==null && !files.Automatic,"Disable cancels staged install");
        }
        Check((await Poll(new(metadata,package),true)).State=="ready","Explicit request while opted out");
        using(var runner=files.PrepareHelper())Check(files.IsHelper(runner.Name),"Exact helper path");
        var candidate=Directory.GetFiles(home,"Orbit.pending",SearchOption.AllDirectories).Single();
        File.WriteAllText(candidate,"modified");
        Reject(files.Apply,"Staged file changed after download");
        Check(File.ReadAllBytes(target).SequenceEqual(original),"Tampered staging preserves current app");
        Check((await Poll(new(metadata,package),true)).State=="ready","Recover from damaged stage");
        File.WriteAllText(target,"newer manual installation");
        Reject(files.Apply,"Overwrote another installation");
        File.WriteAllBytes(target,original);
        files.Apply();
        string backup=Directory.GetFiles(home,"Previous.exe",SearchOption.AllDirectories).Single();
        Check(File.ReadAllBytes(target).SequenceEqual(payload) && File.ReadAllBytes(backup).SequenceEqual(original)
            && files.Resume()==null,"Replacement, recovery copy and cleanup");
    }
}
