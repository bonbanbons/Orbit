# Integration test. Use a quiet library so concurrent game writes don't invalidate the hash check.
param(
    [string]$Reader = (Join-Path $PSScriptRoot 'bin/Debug/net10.0/win-x64/LibraryReader.exe'),
    [string]$Library = (Join-Path $env:APPDATA 'osu')
)

$ErrorActionPreference = 'Stop'
$database = Join-Path $Library 'client.realm'
function Get-OrbitSnapshotHash {
    $file = [IO.File]::Open($database, 'Open', 'Read', 'ReadWrite,Delete')
    try { (Get-FileHash -InputStream $file).Hash }
    finally { $file.Dispose() }
}
$before = Get-OrbitSnapshotHash
$raw = & $Reader $Library
if ($LASTEXITCODE -ne 0) { throw 'LibraryReader failed.' }
if ($before -ne (Get-OrbitSnapshotHash)) { throw 'The database changed during the test. Retry with osu! closed.' }
$result = $raw | ConvertFrom-Json
$lookup = @{}
$verified = 0
$matched = 0
foreach ($map in $result.maps) {
    if ($map.path) {
        $digest = (Get-FileHash -LiteralPath $map.path -Algorithm MD5).Hash
        if ($digest -ne $map.md5) { throw "Map checksum mismatch on beatmap $($map.beatmapId)." }
        $lookup[$map.md5] = $map
    }
}
foreach ($play in $result.scores) {
    if ($play.accuracy -lt 0 -or $play.accuracy -gt 1) { throw 'Invalid accuracy.' }
    if ($play.passed -ne ($play.rank -ne 'F')) { throw 'Invalid pass flag.' }
    if (!$play.replayPath) { continue }
    $stream = [IO.BinaryReader]::new([IO.File]::OpenRead($play.replayPath))
    try {
        $mode = $stream.ReadByte()
        $version = $stream.ReadInt32()
        if ($version -le 0 -or $stream.ReadByte() -ne 11) { throw 'Invalid .osr header.' }
        $hash = $stream.ReadString()
        if ($play.mode -eq 'osu' -and $mode -ne 0) { throw 'Replay ruleset mismatch.' }
        if ($play.md5 -and $hash -ne $play.md5) { throw 'Replay checksum mismatch.' }
        if ($lookup.ContainsKey($hash)) {
            $matched++
            $max = $lookup[$hash].maxCombo
            if ($max -and $play.mods.Count -eq 0 -and $play.combo -gt $max) { throw 'Invalid NM combo count.' }
        }
        $verified++
    } finally { $stream.Dispose() }
}
if ($verified -ne $result.counts.replays) { throw 'Replay count mismatch.' }
Write-Output "Verified $($lookup.Count) unique maps, $($result.scores.Count) scores and $verified replay headers ($matched matched). Database unchanged."
