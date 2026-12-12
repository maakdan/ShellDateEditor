# Windows PowerShell 5.1 / .NET Framework 4.x. Run as the Explorer user, not as SYSTEM.
[CmdletBinding()]
param([switch]$SkipSelfTest)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Registry.ps1')
$destination = Join-Path $env:LOCALAPPDATA 'ShellDateEditor'
$exe = Join-Path $destination 'ShellDateEditor.exe'
$stage = $null
$registrationStarted = $false
$comLog = Join-Path $destination 'com-test.txt'
try {
    # Elevated COM callers may ignore HKCU COM registration. Refuse rather than hang.
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run Install.cmd as the normal Explorer user (not Run as administrator). Per-user COM activation may be disabled for elevated clients.'
    }
    # Prevent replacing an executable that has a live editor dialog. The idle COM server exits shortly after close.
    $running = @(Get-Process -Name ShellDateEditor -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
    if ($running.Count -gt 0) { throw 'Close all Shell Date Editor windows, wait a few seconds for the process to exit, and run Install.cmd again.' }
    # Local EXE COM servers must not be AnyCPU: their PE machine must match
    # the architecture of the launched process. On x64 this can cause 0x80080005.
    if ([Environment]::Is64BitOperatingSystem) {
        if (-not [Environment]::Is64BitProcess) {
            throw 'Use Install.cmd to start native 64-bit Windows PowerShell.'
        }
        if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
            throw 'This installer supports x86 and x64 Windows, not ARM64.'
        }
        $platform = 'x64'
        $expectedMachine = 0x8664
        $expectedMagic = 0x020b
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    } else {
        $platform = 'x86'
        $expectedMachine = 0x014c
        $expectedMagic = 0x010b
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw '.NET Framework 4.x C# compiler was not found. Enable/install .NET Framework 4.8 and retry.' }
    $stage = Join-Path ([IO.Path]::GetTempPath()) ('ShellDateEditor-build-' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    $build = Join-Path $stage 'ShellDateEditor.exe'
    $manifest = Join-Path $PSScriptRoot 'src\ShellDateEditor.manifest'
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | ForEach-Object FullName)
    if ($sources.Count -ne 4) { throw 'The complete ZIP must be extracted before installing.' }
    Write-Host "Compiling Shell Date Editor locally for $platform (explicit architecture)..."
    $compilerArgs = @('/nologo','/target:winexe',"/platform:$platform",'/optimize+','/utf8output','/codepage:65001',"/out:$build","/win32manifest:$manifest",'/reference:System.dll','/reference:System.Core.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll') + $sources
    & $compiler @compilerArgs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $build -PathType Leaf)) { throw 'C# compilation failed. No registry changes were made.' }
    # Inspect the generated executable, not just the compiler command line.
    # Check MZ, PE signature, machine, and PE32/PE32+ optional header magic.
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($build))
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'Missing MZ executable signature.' }
        $reader.BaseStream.Position = 0x3c
        $peOffset = $reader.ReadInt32()
        if ($peOffset -lt 0x40 -or $peOffset -gt ($reader.BaseStream.Length - 26)) { throw 'Invalid PE header offset.' }
        $reader.BaseStream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw 'Missing PE signature.' }
        $machine = $reader.ReadUInt16()
        $reader.BaseStream.Position = $peOffset + 24
        $magic = $reader.ReadUInt16()
        if ($machine -ne $expectedMachine -or $magic -ne $expectedMagic) {
            throw ('Wrong executable architecture: machine=0x{0:X4}, magic=0x{1:X4}; expected {2}. No registry changes were made.' -f $machine,$magic,$platform)
        }
        Write-Host ('PASS: PE machine 0x{0:X4}, optional header 0x{1:X4}, target {2}' -f $machine,$magic,$platform)
    } finally { $reader.Dispose() }
    if (-not $SkipSelfTest) {
        Write-Host 'Testing keyboard navigation, date parsing, time spinners, file/folder metadata and sequential editing...'
        $log = Join-Path $stage 'self-test.txt'
        $test = Start-Process -FilePath $build -ArgumentList @('--self-test', ('"{0}"' -f $log)) -PassThru
        if (-not $test.WaitForExit(60000)) {
            try { $test.Kill() } catch { }
            throw 'Local self-test timed out. No registry changes were made.'
        }
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log | ForEach-Object { Write-Host $_ } }
        if ($test.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $log)) {
            $failureLog = Join-Path ([IO.Path]::GetTempPath()) 'ShellDateEditor-self-test-failed.txt'
            if (Test-Path -LiteralPath $log) { Copy-Item -LiteralPath $log -Destination $failureLog -Force }
            throw "Self-test failed. No registry changes were made. Report: $failureLog"
        }
    }
    [void][IO.Directory]::CreateDirectory($destination)
    Copy-Item -LiteralPath $build -Destination $exe -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall.cmd') -Destination $destination -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall.ps1') -Destination $destination -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Registry.ps1') -Destination $destination -Force
    if (-not $SkipSelfTest) { Copy-Item -LiteralPath $log -Destination (Join-Path $destination 'self-test.txt') -Force }
    # Remove only our old registrations. Publish menu verbs AFTER activation succeeds.
    $registrationStarted = $true
    Remove-DateVerbs
    Notify-Explorer
    Register-DateClasses $exe
    Write-Host 'Testing registered COM servers and two-item selection (live diagnostic log)...'
    if (Test-Path -LiteralPath $comLog) { Remove-Item -LiteralPath $comLog -Force }
    Get-ChildItem -LiteralPath $destination -Filter 'server-*.log' -File -ErrorAction SilentlyContinue | Remove-Item -Force
    $comTest = Start-Process -FilePath $exe -ArgumentList @('--com-test', ('"{0}"' -f $comLog)) -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(140)
    $printed = 0
    do {
        $done = $comTest.WaitForExit(500)
        if (Test-Path -LiteralPath $comLog) {
            $lines = @(Get-Content -LiteralPath $comLog -Encoding UTF8 -ErrorAction SilentlyContinue)
            if ($lines.Count -gt $printed) {
                $lines | Select-Object -Skip $printed | ForEach-Object { Write-Host $_ }
                $printed = $lines.Count
            }
        }
    } while (-not $done -and [DateTime]::UtcNow -lt $deadline)
    if (-not $done) {
        try { $comTest.Kill() } catch { }
        throw "COM test timed out. See $comLog and server-*.log in $destination."
    }
    if ($comTest.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $comLog) -or -not (Select-String -LiteralPath $comLog -SimpleMatch 'COM TESTS PASSED' -Quiet)) {
        throw "COM test failed. See $comLog and server-*.log in $destination."
    }
    Register-DateMenus
    Notify-Explorer
    Write-Host ''
    Write-Host '설치 완료. 탐색기에서 파일 또는 폴더를 우클릭하세요.' -ForegroundColor Green
    Write-Host "Installed to: $destination"
    exit 0
} catch {
    Write-Host "INSTALL ERROR: $($_.Exception.Message)" -ForegroundColor Red
    if ($registrationStarted) {
        Write-Host 'COM host diagnostics:'
        Get-ChildItem -LiteralPath $destination -Filter 'server-*.log' -File -ErrorAction SilentlyContinue | ForEach-Object {
            Write-Host $_.Name
            Get-Content -LiteralPath $_.FullName -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_ }
        }
        try {
            Remove-DateVerbs
            Notify-Explorer
            Write-Host 'Failed installation registrations removed. Diagnostic logs and preferences retained.'
        } catch { Write-Host "Registration cleanup failed: $($_.Exception.Message). Run Uninstall.cmd." -ForegroundColor Red }
    }
    exit 1
} finally {
    if ($null -ne $stage -and (Test-Path -LiteralPath $stage)) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
