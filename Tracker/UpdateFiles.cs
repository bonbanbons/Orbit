using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Orbit;

internal sealed record SignedUpdate(string Version,long Bytes,string Sha256,string ExeSha256,string Signature)
{
    // Independently encoded by Installer/Sign-Release.ps1. Fixed domain, platform,
    // schema and field order avoid relying on JSON whitespace or field ordering.
    internal byte[] Message()=>Encoding.ASCII.GetBytes(FormattableString.Invariant(
        $"bonbanbons/Orbit win-x64 v1\n{Version}\n{Bytes}\n{Sha256}\n{ExeSha256}\n"));
}

internal sealed class UpdateFiles(string target,string home,string current,string publicKey)
{
    public const int MaxManifest=4096;
    const int MaxBytes=256*1024*1024;
    static readonly JsonSerializerOptions json=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false
    };
    static readonly StringComparer paths=StringComparer.OrdinalIgnoreCase;
    public string Target=>target;
    string Folder=>Path.GetDirectoryName(target)!;
    // Different installations, including portable copies, never share staged files.
    string StageDir=>Path.Combine(home,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToUpperInvariant()))));
    string Disabled=>Path.Combine(StageDir,"automatic.off");
    string Manifest=>Path.Combine(StageDir,"Orbit-update.json");
    string Candidate=>Path.Combine(StageDir,"Orbit.pending");
    string Helper=>Path.Combine(StageDir,"Previous.exe");
    static string Temp(string dir)=>Path.Combine(dir,".orbit-"+Guid.NewGuid().ToString("N")+".tmp");
    static bool Regular(string path)=>File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    public bool Supported=>Path.IsPathFullyQualified(target) && paths.Equals(Path.GetFileName(target),"Orbit.exe") &&
        GameFolders.IsLocalFolder(Folder) && Regular(target) && paths.Equals(target,Path.GetFullPath(target));

    void Prepare()
    {
        if(!Supported)throw new InvalidDataException();
        Directory.CreateDirectory(StageDir);
        if(!GameFolders.IsLocalFolder(StageDir))throw new UnauthorizedAccessException();
    }

    public bool Automatic {
        get=>!File.Exists(Disabled);
        set{
            Prepare();
            if(value){if(Regular(Disabled))File.Delete(Disabled);}
            else if(!File.Exists(Disabled))using(File.Open(Disabled,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
        }
    }

    static void Remove(string path)
    {
        try{if(Regular(path))File.Delete(path);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    public void Discard()
    {
        if(!GameFolders.IsLocalFolder(StageDir))return;
        Remove(Manifest);Remove(Candidate);
    }

    public SignedUpdate? CheckManifest(byte[] data)
    {
        static bool Digest(string? text)=>text is {Length:64} && text.All(char.IsAsciiHexDigitUpper);
        if(data.Length>MaxManifest)throw new InvalidDataException();
        var update=JsonSerializer.Deserialize<SignedUpdate>(data,json)??throw new InvalidDataException();
        if(!Version.TryParse(update.Version,out var version) || version.Build<0 || version.Revision>=0 ||
            version.Major>9999 || version.Minor>9999 || version.Build>9999 || version.ToString(3)!=update.Version ||
            update.Bytes is <1 or >MaxBytes || !Digest(update.Sha256) || !Digest(update.ExeSha256) ||
            update.Signature is not {Length:88})throw new InvalidDataException();
        using var publisher=ECDsa.Create();
        byte[] key=Convert.FromBase64String(publicKey);
        publisher.ImportSubjectPublicKeyInfo(key,out int read);
        if(read!=key.Length || publisher.KeySize!=256 ||
            !publisher.VerifyData(update.Message(),Convert.FromBase64String(update.Signature),HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))throw new InvalidDataException();
        int comparison=version.CompareTo(Version.Parse(current));
        if(comparison<0)throw new InvalidDataException();
        return comparison==0?null:update;
    }

    public FileStream CreateArchive(SignedUpdate update)
    {
        Prepare();
        using(var probe=new FileStream(Temp(Folder),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
        var drive=new DriveInfo(Path.GetPathRoot(StageDir)!);
        if(drive.AvailableFreeSpace<update.Bytes*3+128L*1024*1024)throw new IOException();
        return new FileStream(Temp(StageDir),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,
            FileOptions.Asynchronous|FileOptions.DeleteOnClose);
    }

    static string Hash(Stream file)
    {
        file.Position=0;
        var hash=Convert.ToHexString(SHA256.HashData(file));
        file.Position=0;
        return hash;
    }
    static FileStream Open(string path,int limit=MaxBytes)
    {
        if(!Regular(path))throw new InvalidDataException();
        var stream=File.OpenRead(path);
        if(stream.Length>0 && stream.Length<=limit)return stream;
        stream.Dispose();
        throw new InvalidDataException();
    }
    static void Verify(FileStream file,SignedUpdate update)
    {
        if(Hash(file)!=update.ExeSha256)throw new InvalidDataException();
        var info=FileVersionInfo.GetVersionInfo(file.Name);
        if(info.ProductName!="Orbit" || info.FileVersion!=update.Version+".0" ||
            info.ProductVersion?.Split('+')[0]!=update.Version)throw new InvalidDataException();
    }
    static void Copy(Stream source,string path,long expected)
    {
        using var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        byte[] buffer=new byte[81920];
        int n;
        while((n=source.Read(buffer))>0){
            if((expected-=n)<0)throw new InvalidDataException();
            output.Write(buffer,0,n);
        }
        if(expected!=0)throw new InvalidDataException();
        output.Flush(true);
    }

    public void Stage(FileStream package,SignedUpdate update,byte[] manifest,CancellationToken token)
    {
        if(package.Length!=update.Bytes || Hash(package)!=update.Sha256)throw new InvalidDataException();
        using var archive=new ZipArchive(package,ZipArchiveMode.Read,true);
        var apps=archive.Entries.Where(e=>paths.Equals(e.FullName,"Orbit.exe")).Take(2).ToArray();
        if(apps.Length!=1 || apps[0].FullName!="Orbit.exe" || apps[0].Length is <1 or >MaxBytes)
            throw new InvalidDataException();
        // Never extract a path from ZIP metadata. Orbit is self-contained and the
        // desktop updater replaces only the executable, leaving user files alone.
        string exe=Temp(StageDir),description=Temp(StageDir);
        try{
            using(var input=apps[0].Open())Copy(input,exe,apps[0].Length);
            using(var file=Open(exe))Verify(file,update);
            using(var raw=new MemoryStream(manifest))Copy(raw,description,manifest.Length);
            token.ThrowIfCancellationRequested();
            File.Move(exe,Candidate,true);
            File.Move(description,Manifest,true);
        }finally{Remove(exe);Remove(description);}
    }

    SignedUpdate ReadPending()
    {
        if(!GameFolders.IsLocalFolder(StageDir))throw new InvalidDataException();
        using var raw=Open(Manifest,MaxManifest);
        var bytes=new byte[raw.Length];
        raw.ReadExactly(bytes);
        return CheckManifest(bytes)??throw new InvalidDataException();
    }
    public string? Resume()
    {
        if(!GameFolders.IsLocalFolder(StageDir) || !File.Exists(Manifest))return null;
        try{
            var update=ReadPending();
            using var file=Open(Candidate);
            Verify(file,update);
            return update.Version;
        }catch(Exception e) when(e is not OutOfMemoryException){Discard();return null;}
    }

    public FileStream PrepareHelper()
    {
        Prepare();
        // Launch the currently installed software and retain that exact copy for
        // recovery. The downloaded program is never started by the updater.
        using var original=Open(target);
        var temp=Temp(StageDir);
        try{
            Copy(original,temp,original.Length);
            File.Move(temp,Helper,true);
            var runner=Open(Helper);
            try{
                if(Hash(original)!=Hash(runner))throw new InvalidDataException();
                return runner;
            }catch{runner.Dispose();throw;}
        }finally{Remove(temp);}
    }

    public bool IsHelper(string? path)=>Supported && paths.Equals(path,Helper) &&
        GameFolders.IsLocalFolder(StageDir) && Regular(Helper);

    public void Apply()
    {
        if(!Supported)throw new InvalidDataException();
        var release=ReadPending();
        using var backup=Open(Helper);
        using var source=Open(Candidate);
        Verify(source,release);
        string temp=Temp(Folder);
        try{
            Copy(source,temp,source.Length);
            using(var verified=Open(temp))Verify(verified,release);
            // The process argument cannot redirect the updater to some other file.
            // In particular, a newer version installed manually must win this race.
            using(var installed=Open(target)){
                if(Hash(installed)!=Hash(backup))throw new InvalidDataException();
            }
            File.Replace(temp,target,null);
            try{using var installed=Open(target);Verify(installed,release);}
            catch{
                backup.Position=0;
                Copy(backup,temp,backup.Length);
                File.Replace(temp,target,null);
                throw;
            }
        }finally{Remove(temp);}
        source.Dispose();
        Discard();
        UpdateDisplayVersion(release.Version);
    }

    void UpdateDisplayVersion(string version)
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(!paths.Equals(Folder,Path.Combine(local,"Programs","OrbitTracker")))return;
        using var registration=Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitOsuTracker",true);
        if(registration!=null && paths.Equals(registration.GetValue("InstallLocation") as string,Folder))
            registration.SetValue("DisplayVersion",version);
    }
}
