[CmdletBinding()]
param([switch]$RemovePreferences)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Registry.ps1')
$destination = Join-Path $env:LOCALAPPDATA 'ShellDateEditor'
$exe = Join-Path $destination 'ShellDateEditor.exe'
try {
    $running = @(Get-Process -Name ShellDateEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
    if ($running.Count -gt 0) { throw 'Close all Shell Date Editor windows, wait a few seconds, and run Uninstall.cmd again.' }
    Remove-DateVerbs
    Notify-Explorer
    if ($RemovePreferences) {
        foreach ($view in Get-RegistryViews) {
            $root = Open-UserRegistry $view
            try { $root.DeleteSubKeyTree('Software\ShellDateEditor',$false) } finally { $root.Dispose() }
        }
    }
    # Remove only files installed by this package, not unrelated user data.
    foreach ($name in @('ShellDateEditor.exe','Uninstall.cmd','Uninstall.ps1','Registry.ps1','self-test.txt','com-test.txt')) {
        $file = Join-Path $destination $name
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file -Force }
    }
    if (Test-Path -LiteralPath $destination -PathType Container) {
        Get-ChildItem -LiteralPath $destination -Filter 'server-*.log' -File -ErrorAction SilentlyContinue | Remove-Item -Force
        if (@(Get-ChildItem -LiteralPath $destination -Force).Count -eq 0) { Remove-Item -LiteralPath $destination -Force }
    }
    Write-Host '제거 완료.' -ForegroundColor Green
    if (-not $RemovePreferences) { Write-Host 'LastYear preference retained. Use Uninstall.cmd -RemovePreferences to remove it as well.' }
    exit 0
} catch { Write-Host "UNINSTALL ERROR: $($_.Exception.Message)" -ForegroundColor Red; exit 1 }
