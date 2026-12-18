param(
    [AllowEmptyString()]
    [string]$LoginService = "https://orbit-osu-connect.kind-owl-1483.chatgpt.site"
)
# Windows x64, .NET 10 SDK. Use -LoginService '' for an offline development build.
# Only the HTTPS origin is compiled into the desktop app.
$ErrorActionPreference = "Stop"
if ($LoginService -and $LoginService -notmatch '^https://[a-zA-Z0-9.-]+(:[0-9]+)?$') {
    throw "Use a dedicated HTTPS origin without a path or trailing slash."
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $out = Join-Path $PSScriptRoot "publish"
    $reader = Join-Path $out "reader"
    $windows = Join-Path $out "Windows"
    $setup = Join-Path $out "Orbit-Setup.exe"
    $zip = Join-Path $out "Orbit-Windows-x64.zip"
    dotnet publish LibraryReader/LibraryReader.csproj -c Release -r win-x64 --self-contained true -o $reader
    if ($LASTEXITCODE) { throw "Reader build failed." }
    $exe = Join-Path $reader "LibraryReader.exe"
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw "The library reader was not published." }
    dotnet publish Tracker/Orbit.csproj -c Release -r win-x64 --self-contained true -o $windows "-p:OrbitReader=$exe" "-p:OrbitLoginService=$LoginService"
    if ($LASTEXITCODE) { throw "Tracker build failed." }
    $docs = @('Getting-started.txt', 'Field-Guide.md', 'lucide-LICENSE.txt', 'manrope-LICENSE.txt', 'space-grotesk-LICENSE.txt')
    Copy-Item -LiteralPath 'ThirdParty' -Destination $windows -Recurse -Force
    Copy-Item -LiteralPath $docs -Destination $windows -Force
    & (Join-Path $PSScriptRoot 'Installer/Build-Installer.ps1') -Package $windows -Output $setup
    $portable = (@('Orbit.exe','ThirdParty') + $docs) | ForEach-Object { Join-Path $windows $_ }
    Compress-Archive -LiteralPath $portable -DestinationPath $zip -Force
    Write-Output "Windows setup: $setup"
    Write-Output "Portable archive: $zip"
}
finally { Pop-Location }
