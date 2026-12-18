# Windows x64 build. The compiler is downloaded to a build-only cache, never installed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Output,
    [ValidatePattern('^\d{1,4}\.\d{1,4}\.\d{1,4}$')][string]$Version = '1.1.0',
    [string]$ToolsDir = (Join-Path $PSScriptRoot '..\publish\installer-tools')
)
$ErrorActionPreference = 'Stop'
$packageRoot = (Resolve-Path -LiteralPath $Package).Path
$outPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$tools = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ToolsDir)
$icon = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\Tracker\Web\orbit.ico')).Path
if ($outPath -notmatch '(?i)\.exe$' -or $outPath.StartsWith($packageRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Supply an .exe path outside the input package.'
}
foreach ($path in @($outPath, $tools, $packageRoot, $icon)) {
    if ($path -match '["$\r\n]') { throw 'Use build paths without double quotes, dollar signs or line breaks.' }
}
$rootDocs = @('Getting-started.txt', 'Field-Guide.md', 'manrope-LICENSE.txt', 'space-grotesk-LICENSE.txt', 'lucide-LICENSE.txt')
$noticeDir = Join-Path $packageRoot 'ThirdParty'
$notices = @(Get-ChildItem -LiteralPath $noticeDir -File | Sort-Object Name)
$files = @('Orbit.exe') + $rootDocs
foreach ($item in $notices) {
    if ($item.Name -notmatch '^(Notices\.md|apache-2\.0\.txt|[a-z0-9.-]+-(license|notices)\.txt)$') {
        throw "Unexpected file in ThirdParty: $($item.Name)"
    }
    $files += 'ThirdParty\' + $item.Name
}
foreach ($required in @('Notices.md','webview2-license.txt','webview2-notices.txt','windowsdesktop-license.txt')) {
    if ($notices.Name -notcontains $required) { throw "Missing desktop license file $required" }
}
$bytes = 0L
foreach ($name in $files) {
    $f = Get-Item -LiteralPath (Join-Path $packageRoot $name)
    if ($f.Length -lt 1 -or $f.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        throw "Invalid package file $name"
    }
    $bytes += $f.Length
}
$kb = [Math]::Ceiling($bytes / 1KB) + 160
New-Item -ItemType Directory -Path $tools -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $outPath) -Force | Out-Null
$tarball = Join-Path $tools 'nsis-bundle-3.13.tar.gz'
$digest = 'c18e9ad9684cf4c5bbd7b768cbf1b056d40771d7bd9ae1b513346452decf89d2'
if (!(Test-Path -LiteralPath $tarball)) {
    $url = 'https://github.com/electron-userland/electron-builder-binaries/releases/download/nsis%402.0.4/nsis-bundle-3.13.tar.gz'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $tarball
}
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $tarball).Hash -ne $digest) {
    throw 'The NSIS compiler archive failed the SHA-256 check.'
}
& tar.exe -xf $tarball -C $tools nsis-bundle/windows
if ($LASTEXITCODE) { throw 'Unpacking the compiler failed.' }
$payload = Join-Path $tools 'Payload.nsh'
$lines = @('!macro InstallDocuments','SetOutPath "$INSTDIR"')
foreach ($file in $rootDocs) { $lines += 'File "${PACKAGE}\' + $file + '"' }
$lines += 'SetOutPath "$INSTDIR\ThirdParty"'
foreach ($item in $notices) { $lines += 'File "${PACKAGE}\ThirdParty\' + $item.Name + '"' }
$lines += @('!macroend','!macro RemoveDocuments')
foreach ($file in $files[1..($files.Count-1)]) { $lines += 'Delete "$INSTDIR\' + $file + '"' }
$lines += '!macroend'
Set-Content -LiteralPath $payload -Value $lines -Encoding ascii

$old = $env:NSISDIR
try {
    $env:NSISDIR = Join-Path $tools 'nsis-bundle\windows'
    & (Join-Path $env:NSISDIR 'makensis.exe') '/V3' '/WX' '/NOCONFIG' "/DOUTFILE=$outPath" "/DPACKAGE=$packageRoot" "/DPAYLOAD=$payload" "/DAPPICON=$icon" "/DVERSION=$Version" "/DSIZE_KB=$kb" (Join-Path $PSScriptRoot 'Orbit.nsi')
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
}
finally { $env:NSISDIR = $old }

# The installer stores uncompressed payloads. Compare every byte in memory without
# executing it or writing player configuration, shortcuts or registry entries.
if (-not ('OrbitBundleCheck' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class OrbitBundleCheck {
    public static void Verify(byte[] bundle, string path, bool icon = false) {
        byte[] input = File.ReadAllBytes(path);
        if (!icon) {
            VerifyData(bundle, path, input, 0, input.Length);
            return;
        }
        // NSIS writes each image from the ICO directory as its own PE resource.
        int count = BitConverter.ToUInt16(input, 4);
        if (count == 0 || 6 + count * 16 > input.Length) throw new InvalidDataException("Invalid icon directory");
        for (int i = 0; i < count; i++) {
            int entry = 6 + i * 16;
            int length = BitConverter.ToInt32(input, entry + 8);
            int offset = BitConverter.ToInt32(input, entry + 12);
            if (length <= 0 || offset < 6 + count * 16 || offset > input.Length - length)
                throw new InvalidDataException("Invalid icon image");
            VerifyData(bundle, path, input, offset, length);
        }
    }
    private static void VerifyData(byte[] bundle, string path, byte[] input, int offset, int length) {
        int end = bundle.Length-length;
        for (int start=0; start<=end; start++) {
            if (bundle[start]!=input[offset]) continue;
            int j=1;
            while (j<length && bundle[start+j]==input[j+offset]) j++;
            if (j==length) return;
        }
        throw new InvalidDataException("Missing installer content " + path);
    }
}
'@
}
$bundle = [IO.File]::ReadAllBytes($outPath)
foreach ($name in $files) { [OrbitBundleCheck]::Verify($bundle,(Join-Path $packageRoot $name)) }
[OrbitBundleCheck]::Verify($bundle,$icon,$true)
Write-Output "Verified Orbit installer icon and all $($files.Count) payload files."
Get-FileHash -LiteralPath $outPath -Algorithm SHA256
