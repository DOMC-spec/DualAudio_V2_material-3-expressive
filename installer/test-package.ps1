#requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = New-Item -ItemType Directory -Path "$root/artifacts/fixture-$([guid]::NewGuid().ToString('N'))"
$payload = New-Item -ItemType Directory -Path "$work/payload"
$expected = @{
    'DualAudio.exe' = 'inert fixture, not an executable'
    'THIRD-PARTY-NOTICES.txt' = 'fixture legal notice'
    'DualAudio-Help.txt' = 'fixture usage'
}
foreach ($name in $expected.Keys) { [IO.File]::WriteAllText("$payload/$name", $expected[$name]) }
& "$PSScriptRoot/New-Packages.ps1" -PayloadDirectory $payload.FullName -OutputDirectory "$work/release"
& "$PSScriptRoot/verify.ps1" -Directory "$work/release" -InertFixture
$zip = Get-Item "$work/release/DualAudio-1.1.0-beta.1-win-x64-portable.zip"
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, "$work/portable")
foreach ($name in $expected.Keys) {
    if ([IO.File]::ReadAllText("$work/portable/$name") -cne $expected[$name]) { throw "Changed fixture: $name" }
}
[IO.File]::WriteAllText("$work/release/keep.txt", 'mine')
try {
    & "$PSScriptRoot/New-Packages.ps1" -PayloadDirectory $payload.FullName -OutputDirectory "$work/release"
    throw 'Build did not refuse an occupied output'
} catch { if ($_.Exception.Message -notlike 'Output already exists;*') { throw } }
if ([IO.File]::ReadAllText("$work/release/keep.txt") -cne 'mine') { throw 'Occupied output was modified' }
. "$PSScriptRoot/Stage.ps1"
Remove-OwnStage -Stage $work.FullName -Parent "$root/artifacts" -Prefix 'fixture'
Write-Host 'PASS: known fixture bytes in both packages; existing output preserved.'
