# Only the caller's freshly allocated, unique build stage; never a supplied output or payload path.
function Remove-OwnStage([string]$Stage, [string]$Parent, [string]$Prefix) {
    $full = (Get-Item -LiteralPath $Stage -Force).FullName
    $parentPath = (Get-Item -LiteralPath $Parent -Force).FullName
    if ([IO.Path]::GetDirectoryName($full) -ine $parentPath -or
        [IO.Path]::GetFileName($full) -notmatch ('^' + [regex]::Escape($Prefix) + '-[0-9a-f]{32}$')) {
        throw "Refusing to clean unexpected path: $full"
    }
    if (((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        @(Get-ChildItem -LiteralPath $full -Recurse -Force -Attributes ReparsePoint).Count) {
        Write-Warning "Build complete. Temporary directory contains a link, leaving it untouched: $full"
        return
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
