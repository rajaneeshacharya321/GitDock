# clicktest.ps1 - builds the GitDock window WITHOUT showing it and checks that clicking every sidebar button
# opens its page (no sign-in, no network). Run as:  powershell -NoProfile -ExecutionPolicy Bypass -STA -File clicktest.ps1
# It points LOCALAPPDATA at a temporary folder, so the real GitDock data is never touched.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) 'gitdock-clicktest'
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

# Button.PerformClick needs a shown form, so raise the Click event directly (protected OnClick, through reflection).
$onClick = [System.Windows.Forms.Control].GetMethod('OnClick', [Reflection.BindingFlags]'NonPublic,Instance')
Check 'OnClick found' ($null -ne $onClick)

for ($i = 0; $i -lt 18; $i++) {
    Show-Page 0
    $err = $null
    try { $null = $onClick.Invoke($tabBtns[$i], @([EventArgs]::Empty)) } catch { $err = $_.Exception.Message }
    Check ('clicking the sidebar button of page ' + $i + ' (' + $tabBtns[$i].Text.Trim() + ') opens that page' + $(if ($err) { ' (' + $err + ')' } else { '' })) (($null -eq $err) -and ($script:page -eq $i))
}

Write-Host ('clicktest: ' + $pass + ' passed, ' + $fail + ' failed')
$form.Dispose()
if ($fail -gt 0) { exit 1 }
