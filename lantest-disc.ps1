# lantest-disc.ps1 - loopback test for the Phase 6 part F1 discovery (no GUI, no git, no internet).
# The receiver runs in its own runspace with its own data folder; the sender runs here with another one.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$s = $src.IndexOf('# ---------------- phase 6 (part C1)')
$e = $src.IndexOf('# ---------------- phase 6 (part C3)')
if ($s -lt 0 -or $e -lt $s) { throw 'C1..F1 blocks not found in GitDock.ps1' }
$blockText = $src.Substring($s, $e - $s)

$base = Join-Path ([IO.Path]::GetTempPath()) ('gitdock-landisc-' + [guid]::NewGuid().ToString('N'))
$AppDir = Join-Path $base 'sender'
$dirR = Join-Path $base 'receiver'
New-Item -ItemType Directory -Path $AppDir, $dirR -Force | Out-Null
function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
Invoke-Expression $blockText

$pass = 0; $fail = 0
function Check($name, $ok) {
    if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) -ForegroundColor Red }
}

$secret = Lan-Hex (Lan-RandomBytes 32)
$other = Lan-Hex (Lan-RandomBytes 32)
Lan-SavePeer 'RECEIVER-PC' $secret

$recvScript = {
    param($blk, $AppDir, $port, $secret)
    $ErrorActionPreference = 'Stop'
    function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
    Invoke-Expression $blk
    Lan-SavePeer 'SENDER-PC' $secret
    $u = Lan-DiscStart $port
    Write-File (Join-Path $AppDir 'ready.txt') 'ready'
    $total = 0
    $end = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $end -and -not (Test-Path (Join-Path $AppDir 'stop.txt'))) {
        $total += [int](Lan-DiscPoll $u 'RECEIVER-PC')
        Start-Sleep -Milliseconds 30
    }
    Lan-DiscStop $u
    Write-File (Join-Path $AppDir 'result.txt') ([string]$total)
}

$port = Get-Random -Minimum 49000 -Maximum 60000
$ps = [powershell]::Create()
$null = $ps.AddScript($recvScript).AddArgument($blockText).AddArgument($dirR).AddArgument($port).AddArgument($secret)
$h = $ps.BeginInvoke()
try {
    $w = 0
    while (-not (Test-Path (Join-Path $dirR 'ready.txt')) -and $w -lt 100) { Start-Sleep -Milliseconds 100; $w++ }
    Check 'receiver is listening' (Test-Path (Join-Path $dirR 'ready.txt'))

    Check 'unknown peer name gives nothing (no network needed)' ($null -eq (Lan-DiscFind 'NOBODY-PC' $port 'SENDER-PC' 300 @('127.0.0.1')))

    $a = Lan-DiscFind 'RECEIVER-PC' $port 'SENDER-PC' 3000 @('127.0.0.1')
    Check 'paired PC is found and its address is returned' ($a -eq '127.0.0.1')

    $jk = New-Object System.Net.Sockets.UdpClient(0)
    $jb = [Text.Encoding]::UTF8.GetBytes('this is not json {{{')
    [void]$jk.Send($jb, $jb.Length, '127.0.0.1', $port)
    $jb2 = [Text.Encoding]::UTF8.GetBytes('{"t":"find","from":"SENDER-PC","n":"short"}')
    [void]$jk.Send($jb2, $jb2.Length, '127.0.0.1', $port)
    $jk.Close()
    Start-Sleep -Milliseconds 300
    $a2 = Lan-DiscFind 'RECEIVER-PC' $port 'SENDER-PC' 3000 @('127.0.0.1')
    Check 'garbage and a bad value are ignored and the receiver keeps working' ($a2 -eq '127.0.0.1')

    $t0 = Get-Date
    $st = Lan-DiscFind 'RECEIVER-PC' $port 'STRANGER-PC' 700 @('127.0.0.1')
    Check 'a PC the receiver is not paired with gets no answer' ($null -eq $st)

    Lan-SavePeer 'RECEIVER-PC' $other
    $bad = Lan-DiscFind 'RECEIVER-PC' $port 'SENDER-PC' 1200 @('127.0.0.1')
    Check 'a reply made with another secret is rejected' ($null -eq $bad)
    Lan-SavePeer 'RECEIVER-PC' $secret

    Lan-SavePeer 'OTHER-PC' $secret
    $wrongName = Lan-DiscFind 'OTHER-PC' $port 'SENDER-PC' 1200 @('127.0.0.1')
    Check 'a reply from a PC with a different name is rejected' ($null -eq $wrongName)

    $a3 = Lan-DiscFind 'RECEIVER-PC' $port 'SENDER-PC' 3000 @('127.0.0.1')
    Check 'still found after all the bad tries' ($a3 -eq '127.0.0.1')
}
finally {
    Write-File (Join-Path $dirR 'stop.txt') 'stop'
    try { [void]$ps.EndInvoke($h) } catch { Write-Host ('      (receiver runspace: ' + $_.Exception.Message + ')') }
    $ps.Dispose()
}
$res = ''
if (Test-Path (Join-Path $dirR 'result.txt')) { $res = (Get-Content -LiteralPath (Join-Path $dirR 'result.txt') -Raw).Trim() }
Write-Host ('      (receiver answered ' + $res + ' question(s))')
# answered: good find, good find after garbage, wrong-secret find (receiver does not know it is wrong), wrong-name find, last good find = 5
Check 'receiver answered only paired PCs (5 answers, none for the stranger or the garbage)' ($res -eq '5')
Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ''
Write-Host ('lantest-disc: ' + $pass + ' passed, ' + $fail + ' failed')
if ($fail -gt 0) { exit 1 }
