# install.ps1 - installs GitDock for the current Windows user (no administrator rights needed).
#   Install:    powershell -ExecutionPolicy Bypass -File install.ps1
#   Uninstall:  powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
# Copies GitDock.ps1 and "Start GitDock.bat" to %LOCALAPPDATA%\Programs\GitDock and makes a Start-menu shortcut.
# Your data (%LOCALAPPDATA%\GitDock: accounts, logs, backup settings, paired PCs) is never touched by either action.
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'Programs\GitDock'
$menuDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$link = Join-Path $menuDir 'GitDock.lnk'

if ($Uninstall) {
    if (Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link -Force }
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    Write-Host 'GitDock was removed. Your data in %LOCALAPPDATA%\GitDock was kept.'
    exit 0
}

$main = Join-Path $src 'GitDock.ps1'
if (-not (Test-Path -LiteralPath $main)) { throw 'GitDock.ps1 was not found next to install.ps1.' }

# refuse to install a script that does not even parse
$tokens = $null; $errs = $null
[void][System.Management.Automation.Language.Parser]::ParseFile($main, [ref]$tokens, [ref]$errs)
if ($errs -and $errs.Count -gt 0) { throw ('GitDock.ps1 does not parse, not installing: ' + $errs[0].Message) }

New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item -LiteralPath $main -Destination (Join-Path $dest 'GitDock.ps1') -Force
$bat = Join-Path $src 'Start GitDock.bat'
if (Test-Path -LiteralPath $bat) { Copy-Item -LiteralPath $bat -Destination (Join-Path $dest 'Start GitDock.bat') -Force }

New-Item -ItemType Directory -Force -Path $menuDir | Out-Null
$sh = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($link)
$lnk.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$lnk.Arguments = '-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File "' + (Join-Path $dest 'GitDock.ps1') + '"'
$lnk.WorkingDirectory = $dest
$lnk.Description = 'GitDock - GitHub, made easy'
$lnk.Save()

Write-Host ('GitDock was installed to ' + $dest)
Write-Host 'Start it from the Start menu (type "GitDock").'
