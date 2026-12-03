# lantest-xfer.ps1 - loopback test for the Phase 6 part E1 transfer engine (no GUI, no git, no internet).
# Receiver runs in its own runspace with its own data folder; the sender runs here with another one.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$s = $src.IndexOf('# ---------------- phase 6 (part C1)')
$e = $src.IndexOf('# ---------------- phase 6 (part C3)')
if ($s -lt 0 -or $e -lt $s) { throw 'C1..E1 blocks not found in GitDock.ps1' }
$blockText = $src.Substring($s, $e - $s)

$base = Join-Path ([IO.Path]::GetTempPath()) ('gitdock-lanxfer-' + [guid]::NewGuid().ToString('N'))
$AppDir = Join-Path $base 'sender'
$dirR = Join-Path $base 'receiver'
$tmpR = Join-Path $base 'receiver-tmp'
New-Item -ItemType Directory -Path $AppDir, $dirR, $tmpR -Force | Out-Null
function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
Invoke-Expression $blockText

$pass = 0; $fail = 0
function Check($name, $ok) {
    if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) -ForegroundColor Red }
}
function Try-Send($name, $port, $file, $title, $myName) {
    try { return @{ Ok = [bool](Lan-SendFile $name '127.0.0.1' $port $file 'club/demo' 'task/fix-login' $title $myName); Msg = '' } }
    catch { Write-Host ('      (sender says: ' + [string]$_.Exception.Message + ')'); return @{ Ok = $false; Msg = [string]$_.Exception.Message } }
}

# the shared secret both PCs would hold after pairing
$secret = Lan-Hex (Lan-RandomBytes 32)
$other = Lan-Hex (Lan-RandomBytes 32)
Lan-SavePeer 'RECEIVER-PC' $secret '127.0.0.1'
Check 'peer address is stored' ((Lan-FindPeer 'RECEIVER-PC').addr -eq '127.0.0.1')
Lan-SavePeer 'RECEIVER-PC' $secret
Check 'peer address is kept when saving again without one' ((Lan-FindPeer 'RECEIVER-PC').addr -eq '127.0.0.1')
Lan-SetPeerAddr 'RECEIVER-PC' '10.0.0.7'
Check 'Lan-SetPeerAddr changes the address' ((Lan-FindPeer 'RECEIVER-PC').addr -eq '10.0.0.7' -and (Lan-Unprotect (Lan-FindPeer 'RECEIVER-PC').secret) -eq $secret)

$recvScript = {
    param($blk, $AppDir, $tmpDir, $port, $secret)
    $ErrorActionPreference = 'Stop'
    function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
    Invoke-Expression $blk
    Lan-SavePeer 'SENDER-PC' $secret
    $onFile = {
        param($info)
        $len = (Get-Item -LiteralPath $info.Path).Length
        Add-Content -LiteralPath (Join-Path $AppDir 'got.txt') ($info.From + '|' + $info.Repo + '|' + $info.Branch + '|' + $info.Title + '|' + $len)
        if ($info.Title -eq 'REJECT') { return 'Rejected by the test.' }
    }
    $l = Lan-ListenStart $port
    Write-File (Join-Path $AppDir 'ready.txt') 'ready'
    $log = @()
    for ($k = 0; $k -lt 4; $k++) {
        $end = (Get-Date).AddSeconds(60); $r = $null; $got = $false
        while ((Get-Date) -lt $end -and -not $got) {
            if ($l.Pending()) { $r = Lan-XferPoll $l $tmpDir $onFile; $got = $true } else { Start-Sleep -Milliseconds 50 }
        }
        $log += ('conn' + $k + '=' + $(if ($r) { $r.From + '/' + $r.Repo + '/' + $r.Branch } else { '' }))
    }
    Lan-ListenStop $l
    Write-File (Join-Path $AppDir 'result.txt') ($log -join "`n")
}

$port = Get-Random -Minimum 49000 -Maximum 60000
$ps = [powershell]::Create()
$null = $ps.AddScript($recvScript).AddArgument($blockText).AddArgument($dirR).AddArgument($tmpR).AddArgument($port).AddArgument($secret)
$h = $ps.BeginInvoke()
try {
    $w = 0
    while (-not (Test-Path (Join-Path $dirR 'ready.txt')) -and $w -lt 100) { Start-Sleep -Milliseconds 100; $w++ }
    Check 'receiver is listening' (Test-Path (Join-Path $dirR 'ready.txt'))

    # a 1.5 MB file of random bytes
    $file = Join-Path $base 'work.bundle'
    [IO.File]::WriteAllBytes($file, (Lan-RandomBytes 1572864))

    # the sender holds the receiver under the name RECEIVER-PC; the receiver holds the sender as SENDER-PC
    $r1 = Try-Send 'RECEIVER-PC' $port $file 'Fix the login screen' 'SENDER-PC'
    Check 'good transfer succeeds' $r1.Ok
    $got = (Get-Content -LiteralPath (Join-Path $dirR 'got.txt') -Raw)
    Check 'receiver got the right file size and details' ($got -match 'SENDER-PC\|club/demo\|task/fix-login\|Fix the login screen\|1572864')
    Check 'receiver temp folder is empty afterwards' (@(Get-ChildItem -LiteralPath $tmpR).Count -eq 0)

    # wrong secret on the sender side
    Lan-SavePeer 'RECEIVER-PC' $other
    $r2 = Try-Send 'RECEIVER-PC' $port $file 'Wrong secret' 'SENDER-PC'
    Check 'wrong secret is refused' (-not $r2.Ok -and $r2.Msg -match 'could not verify')
    Lan-SavePeer 'RECEIVER-PC' $secret

    # a PC the receiver does not know
    $r3 = Try-Send 'RECEIVER-PC' $port $file 'Stranger' 'STRANGER-PC'
    Check 'unpaired sender is refused' (-not $r3.Ok -and $r3.Msg -match 'not paired')

    # the receiving side's callback refuses the file
    $r4 = Try-Send 'RECEIVER-PC' $port $file 'REJECT' 'SENDER-PC'
    Check 'callback error reaches the sender' (-not $r4.Ok -and $r4.Msg -match 'Rejected by the test')

    $w = 0
    while (-not $h.IsCompleted -and $w -lt 100) { Start-Sleep -Milliseconds 100; $w++ }
    Check 'receiver finished' $h.IsCompleted
    $res = (Get-Content -LiteralPath (Join-Path $dirR 'result.txt') -Raw)
    Check 'only the good transfer was accepted' ($res -match 'conn0=SENDER-PC/club/demo/task/fix-login' -and $res -match 'conn1=\s' -and $res -match 'conn2=\s' -and $res -match 'conn3=\s*$')
    Check 'receiver temp folder is still empty' (@(Get-ChildItem -LiteralPath $tmpR).Count -eq 0)

    # local checks that need no network
    $r5 = Try-Send 'NOBODY-PC' $port $file 'x' 'SENDER-PC'
    Check 'sending to an unpaired name is refused locally' (-not $r5.Ok -and $r5.Msg -match 'not paired')
    $r6 = Try-Send 'RECEIVER-PC' ($port + 1) $file 'x' 'SENDER-PC'
    Check 'unreachable PC gives a clear message' (-not $r6.Ok -and $r6.Msg -match 'Could not reach')
}
finally {
    try { $ps.Stop() } catch { }
    $ps.Dispose()
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host ''
Write-Host ('Result: ' + $pass + ' passed, ' + $fail + ' failed.')
if ($fail -gt 0) { exit 1 }
