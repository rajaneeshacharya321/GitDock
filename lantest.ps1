# lantest.ps1 - regression test for the Phase 6 part C1 pairing core (no GUI, no network, no git).
# It cuts the "phase 6 (part C1)" block out of GitDock.ps1 and runs it with small stand-ins.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$s = $src.IndexOf('# ---------------- phase 6 (part C1)')
$e = $src.IndexOf('# ---------------- phase 6 (part C3)')
if ($s -lt 0 -or $e -lt $s) { throw 'C1 block not found in GitDock.ps1' }

$AppDir = Join-Path ([IO.Path]::GetTempPath()) ('gitdock-lantest-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $AppDir | Out-Null
function Write-File($p, $t) { [IO.File]::WriteAllText($p, [string]$t, (New-Object System.Text.UTF8Encoding($false))) }
Invoke-Expression $src.Substring($s, $e - $s)

$pass = 0; $fail = 0
function Check($name, $ok) {
    if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) -ForegroundColor Red }
}

try {
    # code shape
    $codes = 1..200 | ForEach-Object { Lan-NewCode }
    Check 'codes are 6 digits' (@($codes | Where-Object { $_ -notmatch '^\d{6}$' }).Count -eq 0)
    Check 'codes are not all the same' (@($codes | Select-Object -Unique).Count -gt 150)

    # hex round trip
    $rb = Lan-RandomBytes 16
    Check 'hex round trip' ((Lan-Hex (Lan-FromHex (Lan-Hex $rb))) -eq (Lan-Hex $rb))

    # good handshake
    $code = Lan-StartPairing
    Check 'pairing is open after start' (Lan-PairingOpen)
    $salt = [string]$script:LanPair.Salt
    $nR = Lan-Nonce; $nS = Lan-Nonce
    $rKey = Lan-DeriveKey $code $salt
    $sKey = Lan-DeriveKey $code $salt
    $recvProof = Lan-Proof $rKey 'receiver' $nR $nS
    Check 'sender accepts the receiver proof' (Lan-Same $recvProof (Lan-Proof $sKey 'receiver' $nR $nS))
    $sendProof = Lan-Proof $sKey 'sender' $nR $nS
    Check 'proofs for the two roles differ' ($recvProof -ne $sendProof)
    Check 'receiver accepts the sender proof' (Lan-ReceiverCheck $sendProof $nR $nS)
    $secR = Lan-PeerSecret $rKey $nR $nS
    $secS = Lan-PeerSecret $sKey $nR $nS
    Check 'both sides derive the same peer secret' ($secR -eq $secS -and $secR.Length -eq 64)
    Lan-EndPairing
    Check 'pairing is closed after end' (-not (Lan-PairingOpen))

    # wrong code, 3 tries then closed
    $code2 = Lan-StartPairing
    $wrong = if ($code2 -eq '000000') { '111111' } else { '000000' }
    $salt2 = [string]$script:LanPair.Salt
    $nR2 = Lan-Nonce; $nS2 = Lan-Nonce
    $badProof = Lan-Proof (Lan-DeriveKey $wrong $salt2) 'sender' $nR2 $nS2
    Check 'wrong code is refused (try 1)' (-not (Lan-ReceiverCheck $badProof $nR2 $nS2))
    Check 'wrong code is refused (try 2)' (-not (Lan-ReceiverCheck $badProof $nR2 $nS2))
    Check 'wrong code is refused (try 3)' (-not (Lan-ReceiverCheck $badProof $nR2 $nS2))
    Check 'pairing closes after 3 tries' (-not (Lan-PairingOpen))
    $goodProof2 = Lan-Proof (Lan-DeriveKey $code2 $salt2) 'sender' $nR2 $nS2
    Check 'even the right code is refused once closed' (-not (Lan-ReceiverCheck $goodProof2 $nR2 $nS2))

    # expiry
    $null = Lan-StartPairing
    $script:LanPair.Expires = (Get-Date).AddSeconds(-1)
    Check 'pairing expires after its time' (-not (Lan-PairingOpen))
    Lan-EndPairing

    # peers store
    Check 'no peers at first' (@(Lan-LoadPeers).Count -eq 0)
    Lan-SavePeer 'PC-ONE' $secR
    Lan-SavePeer 'PC-TWO' $secS
    Lan-SavePeer 'PC-ONE' $secS
    $pp = @(Lan-LoadPeers)
    Check 'two peers after saving three times (one replaced)' ($pp.Count -eq 2)
    $one = $pp | Where-Object { $_.name -eq 'PC-ONE' }
    Check 'secret is not stored in clear' ((Get-Content -LiteralPath $LanPeersFile -Raw) -notmatch $secS)
    Check 'secret can be read back' ((Lan-Unprotect $one.secret) -eq $secS)
    Lan-ForgetPeer 'PC-ONE'
    $pp = @(Lan-LoadPeers)
    Check 'forget removes only that peer' ($pp.Count -eq 1 -and $pp[0].name -eq 'PC-TWO')
    Lan-ForgetPeer 'PC-TWO'
    Check 'file with no peers loads as empty' (@(Lan-LoadPeers).Count -eq 0)
}
finally {
    Remove-Item -LiteralPath $AppDir -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host ''
Write-Host ('Result: ' + $pass + ' passed, ' + $fail + ' failed.')
if ($fail -gt 0) { exit 1 }
