#Requires -Version 7.2
# Publisher only. Keep the DPAPI-protected key outside the checkout and all uploads.
[CmdletBinding(DefaultParameterSetName='Sign')]
param(
    [Parameter(Mandatory,ParameterSetName='Initialize')][switch]$Initialize,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$Package,
    [Parameter(Mandatory,ParameterSetName='Sign')][ValidatePattern('^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$')][string]$Version
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'The release key belongs to the Windows publisher account.' }
$homeDir=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'OrbitPublisher'
$vault=Join-Path $homeDir 'release-p256.dpapi'
$entropy=[Text.Encoding]::UTF8.GetBytes('bonbanbons/Orbit Windows x64 release v1')
$scope=[Security.Cryptography.DataProtectionScope]::CurrentUser
$format=[Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob
$key=$null
$signer=$null
$clear=$null
try {
    if ([IO.File]::Exists($vault)) {
        $protected=[IO.File]::ReadAllBytes($vault)
        $clear=[Security.Cryptography.ProtectedData]::Unprotect($protected,$entropy,$scope)
        $key=[Security.Cryptography.CngKey]::Import($clear,$format)
        $signer=[Security.Cryptography.ECDsaCng]::new($key)
    } elseif ($Initialize) {
        [IO.Directory]::CreateDirectory($homeDir) | Out-Null
        if ((Get-Item -LiteralPath $homeDir).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw 'Choose a local Windows profile without redirected publisher storage.'
        }
        $signer=[Security.Cryptography.ECDsaCng]::new(256)
        $clear=$signer.Key.Export($format)
        $protected=[Security.Cryptography.ProtectedData]::Protect($clear,$entropy,$scope)
        $stream=[IO.File]::Open($vault,'CreateNew','Write','None')
        try { $stream.Write($protected,0,$protected.Length); $stream.Flush($true) } finally { $stream.Dispose() }
    } else {
        throw 'Missing release key. Sign on the original publisher account.'
    }
    $public=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if ($Initialize) {
        Write-Output $public
        return
    }
    $source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\Tracker\OrbitUpdates.cs'))
    if (!$source.Contains('"' + $public + '"')) { throw 'This key does not match the public key in Orbit.' }
    $zip=(Resolve-Path -LiteralPath $Package).Path
    if ([IO.Path]::GetFileName($zip) -cne 'Orbit-Windows-x64.zip') { throw 'Expected Orbit-Windows-x64.zip.' }
    $inputZip=[IO.File]::OpenRead($zip)
    try {
        $bytes=$inputZip.Length
        if ($bytes -lt 1 -or $bytes -gt 256MB) { throw 'Package size outside the updater limits.' }
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputZip))
        $inputZip.Position=0
        $archive=[IO.Compression.ZipArchive]::new($inputZip,[IO.Compression.ZipArchiveMode]::Read,$true)
        $temp=Join-Path ([IO.Path]::GetTempPath()) ('orbit-verify-'+[Guid]::NewGuid().ToString('N')+'.bin')
        try {
            $executables=@($archive.Entries | Where-Object { $_.FullName -ieq 'Orbit.exe' })
            if ($executables.Count -ne 1 -or $executables[0].FullName -cne 'Orbit.exe' -or
                $executables[0].Length -lt 1 -or $executables[0].Length -gt 256MB) { throw 'Missing or invalid Orbit.exe.' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($executables[0],$temp,$false)
            $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($temp)
            if ($info.ProductName -cne 'Orbit' -or $info.FileVersion -cne "$Version.0" -or
                ($info.ProductVersion -split '\+')[0] -cne $Version) { throw 'Orbit.exe does not match the release version.' }
            $exeHash=(Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash
        } finally {
            $archive.Dispose()
            if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        }
    } finally { $inputZip.Dispose() }
    $message=[Text.Encoding]::ASCII.GetBytes("bonbanbons/Orbit win-x64 v1`n$Version`n$bytes`n$hash`n$exeHash`n")
    $encoding=[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation
    $algorithm=[Security.Cryptography.HashAlgorithmName]::SHA256
    $signature=$signer.SignData($message,$algorithm,$encoding)
    if (!$signer.VerifyData($message,$signature,$algorithm,$encoding)) { throw 'Signature check failed.' }
    $manifest=[ordered]@{version=$Version;bytes=$bytes;sha256=$hash;exeSha256=$exeHash;signature=[Convert]::ToBase64String($signature)}
    $destination=Join-Path ([IO.Path]::GetDirectoryName($zip)) 'Orbit-update.json'
    [IO.File]::WriteAllText($destination,($manifest | ConvertTo-Json -Compress),[Text.UTF8Encoding]::new($false))
    Write-Output "Verified signature for Orbit $Version and wrote $destination"
} finally {
    if ($null -ne $clear) { [Array]::Clear($clear,0,$clear.Length) }
    if ($null -ne $signer) { $signer.Dispose() }
    if ($null -ne $key) { $key.Dispose() }
}
