#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}(-beta\.[1-9][0-9]{0,3})?$')][string]$Version = '1.1.0-beta.1',
    [string]$OutputDirectory = "$(Split-Path $PSScriptRoot)/artifacts/DualAudio-$Version-win-x64"
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7.2+ on Windows.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw "Output already exists; choose a NEW directory: $OutputDirectory" }
$root = Split-Path $PSScriptRoot
$stage = (New-Item -ItemType Directory "$root/artifacts/publish-$([guid]::NewGuid().ToString('N'))").FullName
$app = "$stage/payload"
dotnet publish "$root/DualAudio/DualAudio.csproj" -c Release -r win-x64 --self-contained true --artifacts-path "$stage/outputs" -o $app `
    "-p:Version=$Version" -p:IncludeSourceRevisionInInformationalVersion=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE) { throw "Self-contained publish failed ($LASTEXITCODE)" }

# Use the actual dependency graph of this publish, never the newest package in a user's cache.
$depsFile = @(Get-ChildItem "$stage/outputs" -File -Recurse -Filter DualAudio.deps.json | Select-Object -First 1)
$assetsFile = @(Get-ChildItem "$stage/outputs/obj/DualAudio" -File -Filter project.assets.json)
if (!$depsFile -or !$assetsFile) { throw 'Missing publish dependency metadata' }
$deps = Get-Content -Raw -LiteralPath $depsFile[0].FullName | ConvertFrom-Json -AsHashtable
$assets = Get-Content -Raw -LiteralPath $assetsFile[0].FullName | ConvertFrom-Json -AsHashtable
if ($deps.runtimeTarget.name -notlike '*/win-x64') { throw 'Expected win-x64 runtime target' }
$notices = [Collections.Generic.List[string]]::new()
foreach ($lib in $deps.libraries.Keys | Sort-Object) {
    $parts = $lib.Split('/')
    $id = $parts[0] -replace '^runtimepack\.', ''
    if ($id -eq 'DualAudio' -or $deps.libraries[$lib].type -eq 'project') { continue }
    $notices.Add("=== $id $($parts[1]) ===")
    $dirs = @($assets.packageFolders.Keys | ForEach-Object { Join-Path $_ "$($id.ToLowerInvariant())/$($parts[1])" } | Where-Object {Test-Path -LiteralPath $_ -PathType Container})
    if (!$dirs) { throw "Cannot find restored package for $lib" }
    if ($id -like 'NAudio.*') {
        $license = Get-Content -Raw -LiteralPath "$PSScriptRoot/NAudio-LICENSE.txt"
        $notices.Add($license)
        continue
    }
    $legal = @(Get-ChildItem -LiteralPath $dirs[0] -File | Where-Object { $_.Name -match '^(LICENSE|THIRD[-.]PARTY[-.]NOTICES)(\.txt)?$' } | Sort-Object Name)
    if (!$legal) { throw "Review license/notice for $lib before distribution" }
    foreach ($file in $legal) { $notices.Add((Get-Content -Raw -LiteralPath $file.FullName)) }
}
if (!($deps.libraries.Keys -match '^runtimepack\.Microsoft\.WindowsDesktop\.App\.Runtime\.win-x64/') -or
    !($deps.libraries.Keys -match '^runtimepack\.Microsoft\.NETCore\.App\.Runtime\.win-x64/')) { throw 'Expected self-contained Windows Desktop and Core runtimes' }
[IO.File]::WriteAllLines("$app/THIRD-PARTY-NOTICES.txt", $notices)
Copy-Item -LiteralPath "$PSScriptRoot/DualAudio-Help.txt" -Destination $app
& "$PSScriptRoot/New-Packages.ps1" -PayloadDirectory $app -OutputDirectory $OutputDirectory -Version $Version
. "$PSScriptRoot/Stage.ps1"
Remove-OwnStage -Stage $stage -Parent "$root/artifacts" -Prefix 'publish'
