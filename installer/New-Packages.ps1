#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PayloadDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}(-beta\.[1-9][0-9]{0,3})?$')][string]$Version = '1.1.0-beta.1'
)
$ErrorActionPreference = 'Stop'
$payload = (Get-Item -LiteralPath $PayloadDirectory).FullName
$output = [IO.Path]::GetFullPath($OutputDirectory, (Get-Location).Path)
if (Test-Path -LiteralPath $output) { throw "Output already exists; choose a NEW directory: $output" }
$numeric = [version]($Version.Split('-')[0])
if ($numeric.Major -gt 255 -or $numeric.Minor -gt 255 -or $numeric.Build -gt 65535) { throw 'MSI version out of range' }
$names = @('DualAudio.exe', 'THIRD-PARTY-NOTICES.txt', 'DualAudio-Help.txt')
$items = @(Get-ChildItem -LiteralPath $payload -Force)
if ($items.Count -ne $names.Count -or @($items | Where-Object {
    $_.PSIsContainer -or $_.Name -cnotin $names -or $_.Length -le 0 -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
}).Count) { throw "Unexpected payload. Expected only: $($names -join ', ')" }
$root = Split-Path $PSScriptRoot
$parent = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)).FullName
$stage = (New-Item -ItemType Directory -Path "$parent/pack-$([guid]::NewGuid().ToString('N'))").FullName
$release = (New-Item -ItemType Directory -Path "$stage/ready").FullName
$base = "DualAudio-$Version-win-x64"
dotnet build "$PSScriptRoot/Setup.wixproj" -c Release "-p:BuildVersion=$Version" "-p:NumericVersion=$numeric" "-p:PayloadDir=$payload" "-p:BaseIntermediateOutputPath=$stage/obj/" -o "$stage/msi"
if ($LASTEXITCODE) { throw "WiX build failed ($LASTEXITCODE)" }
Copy-Item -LiteralPath "$stage/msi/DualAudio-Setup.msi" -Destination "$release/$base-setup.msi"
[IO.Compression.ZipFile]::CreateFromDirectory($payload, "$release/$base-portable.zip", 'Optimal', $false)
$sums = foreach ($file in (Get-ChildItem -LiteralPath $release -File | Sort-Object Name)) {
    "$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($file.Name)"
}
[IO.File]::WriteAllLines("$release/SHA256SUMS.txt", [string[]]$sums)
# Never overwrite an earlier release. Directory.Move fails if a racing build won the name.
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
[IO.Directory]::Move($release, $output)
. "$PSScriptRoot/Stage.ps1"
Remove-OwnStage -Stage $stage -Parent $parent -Prefix 'pack'
Write-Host "Created $output"
