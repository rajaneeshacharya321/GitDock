# pagetest.ps1 - builds the GitDock window WITHOUT showing it and checks that Show-Page can switch to every page
# (no sign-in, no network, no project). Run as:  powershell -NoProfile -ExecutionPolicy Bypass -STA -File pagetest.ps1
# It points LOCALAPPDATA at a temporary folder, so the real GitDock data is never touched.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) 'gitdock-pagetest'
if (Test-Path -LiteralPath $tmpRoot) { Remove-Item -LiteralPath $tmpRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
$env:LOCALAPPDATA = $tmpRoot
if (-not $env:USERPROFILE) { $env:USERPROFILE = $tmpRoot }
if (-not $env:APPDATA) { $env:APPDATA = $tmpRoot }
$code = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$cut = $code.IndexOf('# ---------------- start ----------------')
if ($cut -lt 0) { Write-Host 'FAIL: start marker not found'; exit 1 }
$code = $code.Substring(0, $cut)
. ([scriptblock]::Create($code))

$pass = 0; $fail = 0
function Check($name, $ok) { if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) } }

# Control.Visible is always False while the form itself was never shown, so read the control's own
# visible flag (internal state bit 2) instead; this is what Show-Page sets with .Visible = ...
$getState = [System.Windows.Forms.Control].GetMethod('GetState', [Reflection.BindingFlags]'NonPublic,Instance', $null, [type[]]@([int]), $null)
function PageVis($c) { return [bool]$getState.Invoke($c, @(2)) }

$logFile = Join-Path (Join-Path $tmpRoot 'GitDock') 'activity.log'
function Log-Errors() {
    if (-not (Test-Path -LiteralPath $logFile)) { return @() }
    return @(Get-Content -LiteralPath $logFile | Where-Object { $_ -match 'ERROR' })
}

Check '18 pages exist' ($pages.Count -eq 18)
Check 'visible-flag helper works (found GetState)' ($null -ne $getState)

# 1. switch to every page, in order: exactly that page is visible and the page number is remembered
for ($i = 0; $i -lt $pages.Count; $i++) {
    $err = $null
    try { Show-Page $i } catch { $err = $_.Exception.Message }
    $visible = @($pages | Where-Object { PageVis $_ }).Count
    $okPage = ($null -eq $err) -and ($visible -eq 1) -and (PageVis $pages[$i]) -and ($script:page -eq $i)
    Check ('Show-Page ' + $i + ' works' + $(if ($err) { ' (' + $err + ')' } else { '' })) $okPage
}

# 2. switch in a mixed order, twice (pages that refresh every time are run again)
$order = 17, 3, 12, 16, 15, 0, 9, 13, 14, 11, 10, 8, 7, 6, 5, 4, 2, 1, 17, 12, 16, 15
$bad = @()
foreach ($i in $order) {
    try { Show-Page $i; if (-not (PageVis $pages[$i]) -or $script:page -ne $i) { $bad += $i } } catch { $bad += ($i.ToString() + ': ' + $_.Exception.Message) }
}
Check ('mixed order and repeated switching' + $(if ($bad.Count) { ' (bad: ' + ($bad -join '; ') + ')' } else { '' })) ($bad.Count -eq 0)

# 3. the selected sidebar button is the only one in the accent colour
Show-Page 12
$accent = @(0..17 | Where-Object { $tabBtns[$_].BackColor -eq $cAccent })
Check 'only the selected sidebar button has the accent colour' ($accent.Count -eq 1 -and $accent[0] -eq 12)

# 4. pages that need no project or sign-in were loaded (9 Accounts, 15 Activity, 16 Backups, 17 LAN transfer)
foreach ($i in 9, 15, 16, 17) { Check ('page ' + $i + ' was loaded without a project or sign-in') ([bool]$script:loaded[$i]) }

# 5. pages that need a project or sign-in must not load (and not fail) without them
foreach ($i in 1, 2, 3, 4, 5, 6, 7, 10, 11, 13, 14) { Check ('page ' + $i + ' stays unloaded without a project or sign-in') (-not [bool]$script:loaded[$i]) }

# 6. nothing was written to the log as an error while switching
$errs = Log-Errors
Check ('no ERROR lines in activity.log (' + $errs.Count + ')') ($errs.Count -eq 0)
foreach ($e in ($errs | Select-Object -First 5)) { Write-Host ('      ' + $e) }

Write-Host ('pagetest: ' + $pass + ' passed, ' + $fail + ' failed')
$form.Dispose()
if ($fail -gt 0) { exit 1 }
