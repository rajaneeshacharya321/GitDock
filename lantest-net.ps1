# lantest-net.ps1 - loopback test for the Phase 6 part C2 pairing exchange (no GUI, no git, no internet).
# The receiver runs in its own runspace with its own data folder; the sender runs here with another one.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$s = $src.IndexOf('# ---------------- phase 6 (part C1)')
$e = $src.IndexOf('# ---------------- phase 6 (part C3)')
if ($s -lt 0 -or $e -lt $s) { throw 'C1/C2 blocks not found in GitDock.ps1' }
$blockText = $src.Substring($s, $e - $s)

$base = Join-Path ([IO.Path]::GetTempPath()) ('gitdock-lannet-' + [guid]::NewGuid().ToString('N'))
$AppDir = Join-Path $base 'sender'
$dirR = Join-Path $base 'receiver'
New-Item -ItemType Directory -Path $AppDir, $dirR -Force | Out-Null
function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
Invoke-Expression $blockText

$pass = 0; $fail = 0
function Check($name, $ok) {
    if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) -ForegroundColor Red }
}
function Try-Pair($addr, $port, $code) {
    try { return @{ Ok = $true; Msg = (Lan-PairConnect $addr $port $code 'SENDER-PC') } }
    catch { return @{ Ok = $false; Msg = [string]$_.Exception.Message } }
}

$recvScript = {
    param($blk, $AppDir, $port)
    $ErrorActionPreference = 'Stop'
    function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
    Invoke-Expression $blk
    $l = Lan-ListenStart $port
    $code = Lan-StartPairing
    Write-File (Join-Path $AppDir 'code.txt') $code
    $log = @()
    for ($k = 0; $k -lt 3; $k++) {
        $end = (Get-Date).AddSeconds(40); $r = $null; $got = $false
        while ((Get-Date) -lt $end -and -not $got) {
            if ($l.Pending()) { $r = Lan-ListenPoll $l 'RECEIVER-PC'; $got = $true } else { Start-Sleep -Milliseconds 50 }
        }
        $log += ('conn' + $k + '=' + [string]$r + '|open=' + (Lan-PairingOpen))
    }
    Lan-ListenStop $l
    Write-File (Join-Path $AppDir 'result.txt') ($log -join "`n")
}

$port = Get-Random -Minimum 49000 -Maximum 60000
$ps = [powershell]::Create()
$null = $ps.AddScript($recvScript).AddArgument($blockText).AddArgument($dirR).AddArgument($port)
$h = $ps.BeginInvoke()
try {
    $codeFile = Join-Path $dirR 'code.txt'
    $w = 0
    while (-not (Test-Path $codeFile) -and $w -lt 100) { Start-Sleep -Milliseconds 100; $w++ }
    Check 'receiver started and showed a code' (Test-Path $codeFile)
    $code = (Get-Content -LiteralPath $codeFile -Raw).Trim()
    Check 'code has 6 digits' ($code -match '^\d{6}$')

    $wrong = if ($code -eq '000000') { '111111' } else { '000000' }
    $r1 = Try-Pair '127.0.0.1' $port $wrong
    Check 'wrong code is refused' (-not $r1.Ok)
    Check 'wrong code gives a clear message' ($r1.Msg -match 'Wrong code')
    Check 'nothing saved after a wrong code' (@(Lan-LoadPeers).Count -eq 0)

    $r2 = Try-Pair '127.0.0.1' $port $code
    Check 'right code pairs' ($r2.Ok -and $r2.Msg -eq 'RECEIVER-PC')
    $mine = @(Lan-LoadPeers)
    Check 'sender stored the receiver as a peer' ($mine.Count -eq 1 -and $mine[0].name -eq 'RECEIVER-PC')

    $r3 = Try-Pair '127.0.0.1' $port $code
    Check 'pairing is closed after success' (-not $r3.Ok -and $r3.Msg -match 'No pairing code')

    $w = 0
    while (-not $h.IsCompleted -and $w -lt 100) { Start-Sleep -Milliseconds 100; $w++ }
    Check 'receiver finished' $h.IsCompleted
    $res = (Get-Content -LiteralPath (Join-Path $dirR 'result.txt') -Raw)
    Check 'receiver reported the wrong code as no pairing' ($res -match 'conn0=\|')
    Check 'receiver reported the right code as SENDER-PC' ($res -match 'conn1=SENDER-PC')

    # compare the stored secrets of both sides (separate data folders, same Windows user)
    $recvPeers = @((Get-Content -LiteralPath (Join-Path $dirR 'lan-peers.json') -Raw | ConvertFrom-Json) | ForEach-Object { $_ })
    Check 'receiver stored the sender as a peer' ($recvPeers.Count -eq 1 -and $recvPeers[0].name -eq 'SENDER-PC')
    Check 'both sides hold the same secret' ((Lan-Unprotect $recvPeers[0].secret) -eq (Lan-Unprotect $mine[0].secret))

    # unreachable address: nothing listens on this port
    $r4 = Try-Pair '127.0.0.1' ($port + 1) $code
    Check 'unreachable PC gives a clear message' (-not $r4.Ok -and $r4.Msg -match 'Could not reach')
    $r5 = Try-Pair '127.0.0.1' $port 'abc'
    Check 'bad code format is refused before connecting' (-not $r5.Ok -and $r5.Msg -match '6 digits')
}
finally {
    try { $ps.Stop() } catch { }
    $ps.Dispose()
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host ''
Write-Host ('Result: ' + $pass + ' passed, ' + $fail + ' failed.')
if ($fail -gt 0) { exit 1 }
