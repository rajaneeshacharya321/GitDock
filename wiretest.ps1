# wiretest.ps1 - builds the GitDock window WITHOUT showing it and lists every button, link label and checkbox that has
# no Click handler at all (a control that does nothing when used). No sign-in, no network.
# Run as:  powershell -NoProfile -ExecutionPolicy Bypass -STA -File wiretest.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) 'gitdock-wiretest'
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

$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$evProp = [System.Windows.Forms.Control].GetProperty('Events', $flags)
$clickKey = [System.Windows.Forms.Control].GetField('EventClick', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
$chkKey = [System.Windows.Forms.CheckBox].GetField('EVENT_CHECKEDCHANGED', [Reflection.BindingFlags]'NonPublic,Static')
if ($null -eq $evProp -or $null -eq $clickKey) { Write-Host 'FAIL: cannot read the event list'; exit 1 }

function Has-Handler($c, $key) { $h = $evProp.GetValue($c).Item($key); return ($null -ne $h) }
function Walk($ctl, $path) {
    foreach ($c in $ctl.Controls) {
        $p = $path + '/' + $(if ($c.Text) { $c.Text.Trim() } else { $c.Name })
        if ($c -is [System.Windows.Forms.Button]) {
            $has = Has-Handler $c $clickKey
            $script:buttons++
            if (-not $has) { $script:missing += ('Button "' + $c.Text.Trim() + '" in ' + $path) }
        }
        elseif ($c -is [System.Windows.Forms.CheckBox]) {
            $script:checks++
            $has = (Has-Handler $c $clickKey)
            if (-not $has -and $chkKey) { $has = (Has-Handler $c ($chkKey.GetValue($null))) }
            if (-not $has) { $script:missingChk += ('CheckBox "' + $c.Text.Trim() + '" in ' + $path) }
        }
        Walk $c $p
    }
}
$script:buttons = 0; $script:checks = 0; $script:missing = @(); $script:missingChk = @()
Walk $form 'form'
Write-Host ('buttons: ' + $script:buttons + ', checkboxes: ' + $script:checks)
foreach ($m in $script:missing) { Write-Host ('FAIL  no Click handler: ' + $m) }
foreach ($m in $script:missingChk) { Write-Host ('NOTE  checkbox with no handler (may only be read later): ' + $m) }
Write-Host ('wiretest: ' + $script:missing.Count + ' button(s) without a handler')
$form.Dispose()
if ($script:missing.Count -gt 0) { exit 1 }
