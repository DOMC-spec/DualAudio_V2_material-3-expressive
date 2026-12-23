#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory, [string]$Version = '1.1.0-beta.1', [switch]$InertFixture)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = (New-Item -ItemType Directory "$root/artifacts/verify-$([guid]::NewGuid().ToString('N'))").FullName
$msi = Get-Item -LiteralPath "$Directory/DualAudio-$Version-win-x64-setup.msi"
$zip = Get-Item -LiteralPath "$Directory/DualAudio-$Version-win-x64-portable.zip"
$sums = @(Get-Content -LiteralPath "$Directory/SHA256SUMS.txt")
if ($sums.Count -ne 2) { throw 'Expected two artifact digests' }
foreach ($f in $zip, $msi) {
    $sha = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if ("$sha  $($f.Name)" -cnotin $sums) { throw "Invalid digest: $f" }
}
# Read MSI tables before extracting. No custom actions, recursive removal, Run key, service, or driver.
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.GetType().InvokeMember('OpenDatabase','InvokeMethod',$null,$installer,@($msi.FullName,0))
function Get-Column([string]$sql) {
    $v = $db.GetType().InvokeMember('OpenView','InvokeMethod',$null,$db,@($sql))
    [void]$v.GetType().InvokeMember('Execute','InvokeMethod',$null,$v,$null)
    while ($r = $v.GetType().InvokeMember('Fetch','InvokeMethod',$null,$v,$null)) {
        $r.GetType().InvokeMember('StringData','GetProperty',$null,$r,1)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($r)
    }
    [void]$v.GetType().InvokeMember('Close','InvokeMethod',$null,$v,$null)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($v)
}
$tables = @(Get-Column 'SELECT `Name` FROM `_Tables`')
foreach ($forbidden in 'CustomAction','ServiceInstall','ServiceControl','RemoveRegistry','MsiDriverPackages') {
    if ($forbidden -in $tables) { throw "Unexpected MSI table: $forbidden" }
}
if (@(Get-Column 'SELECT `Action` FROM `InstallExecuteSequence`') -contains 'RemoveExistingProducts') { throw 'Installer must not remove earlier releases' }
foreach ($key in Get-Column 'SELECT `Key` FROM `Registry`') {
    if ($key -ne "Software\DOMC\DualAudio\Installer\$Version") { throw "Unexpected registry key: $key" }
}
if (@(Get-Column 'SELECT `Root` FROM `Registry`' | Where-Object { $_ -ne '1' }).Count) { throw 'Expected HKCU only' }
if (@(Get-Column 'SELECT `FileName` FROM `RemoveFile`' | Where-Object { $_ }).Count) { throw 'Uninstall must not delete extra files' }
$allowedAdmin = 'CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','InstallAdminPackage','InstallFiles','InstallFinalize'
if (@(Get-Column 'SELECT `Action` FROM `AdminExecuteSequence`' | Where-Object { $_ -notin $allowedAdmin }).Count) { throw 'Unexpected administrative sequence' }
# Exercise only AppSearch, in an isolated MSI session, never INSTALL/REMOVE.
$s = $installer.GetType().InvokeMember('OpenPackage','InvokeMethod',$null,$installer,@($msi.FullName,1))
$local = (New-Item -ItemType Directory "$work/fakeLocal").FullName + '\'
$menu = (New-Item -ItemType Directory "$work/fakeMenu").FullName + '\'
foreach ($pair in @{LocalAppDataFolder=$local;ProgramMenuFolder=$menu}.GetEnumerator()) {
    [void]$s.GetType().InvokeMember('Property','SetProperty',$null,$s,@($pair.Key,$pair.Value))
}
[void][IO.Directory]::CreateDirectory((Join-Path $local "DualAudio App $Version"))
[IO.File]::WriteAllText((Join-Path $menu "DualAudio $Version.lnk"), 'unrelated shortcut fixture')
[void]$s.GetType().InvokeMember('DoAction','InvokeMethod',$null,$s,@('AppSearch'))
foreach ($p in 'OCCUPIED','EXISTINGLINK') {
    if (!$s.GetType().InvokeMember('Property','GetProperty',$null,$s,@($p))) { throw "Installer did not identify collision: $p" }
}
$conditions = @(Get-Column 'SELECT `Condition` FROM `LaunchCondition`')
foreach ($p in 'OCCUPIED','EXISTINGLINK') {
    $c = @($conditions | Where-Object { $_ -match $p })
    if ($c.Count -ne 1 -or $s.GetType().InvokeMember('EvaluateCondition','InvokeMethod',$null,$s,@([string]$c[0])) -ne 0) { throw "Installer would overwrite collision: $p" }
}
foreach ($com in $s,$db,$installer) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($com) }
$admin = (New-Item -ItemType Directory "$work/admin").FullName
$p = Start-Process -FilePath "$env:SystemRoot/System32/msiexec.exe" -ArgumentList "/a `"$msi`" /qn TARGETDIR=`"$admin`" /l*v `"$work/admin.log`"" -Wait -PassThru -WindowStyle Hidden
if ($p.ExitCode) { throw "Administrative extraction failed ($($p.ExitCode)): $work/admin.log" }
$names = 'DualAudio.exe','DualAudio-Help.txt','THIRD-PARTY-NOTICES.txt'
$files = @(Get-ChildItem -LiteralPath $admin -File -Recurse | Where-Object Extension -NE '.msi')
if ($files.Count -ne $names.Count -or @($files.DirectoryName | Select-Object -Unique).Count -ne 1) { throw 'Unexpected MSI payload layout' }
if (!$InertFixture) {
    $exe = ($files | Where-Object Name -CEQ 'DualAudio.exe').FullName
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion -cne $Version) { throw 'Executable version mismatch' }
    $pe = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
    try {
        $pe.BaseStream.Position = 0x3c
        $offset = $pe.ReadInt32()
        $pe.BaseStream.Position = $offset
        if ($pe.ReadUInt32() -ne 0x4550 -or $pe.ReadUInt16() -ne 0x8664) { throw 'Expected a Windows AMD64 executable' }
    } finally { $pe.Dispose() }
}
$archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    if ($archive.Entries.Count -ne $names.Count) { throw 'Unexpected ZIP entry count' }
    foreach ($name in $names) {
        $file = @($files | Where-Object Name -CEQ $name)
        $entry = $archive.GetEntry($name)
        if ($file.Count -ne 1 -or !$entry) { throw "Missing or duplicate entry: $name" }
        $stream = $entry.Open()
        try { $zipHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($zipHash -ne (Get-FileHash -LiteralPath $file[0].FullName).Hash) { throw "Payload differs: $name" }
    }
} finally { $archive.Dispose() }
. "$PSScriptRoot/Stage.ps1"
Remove-OwnStage -Stage $work -Parent "$root/artifacts" -Prefix 'verify'
Write-Host "PASS: package hashes, MSI safety/occupied paths, ZIP/MSI contents; no user installation or launch."
