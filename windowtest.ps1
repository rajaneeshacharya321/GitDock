# windowtest.ps1 - builds the GitDock window WITHOUT showing it and checks the layout (no sign-in, no network).
# Run as:  powershell -NoProfile -ExecutionPolicy Bypass -STA -File windowtest.ps1
# It points LOCALAPPDATA (and USERPROFILE when missing) at a temporary folder, so the real GitDock data is never touched.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) 'gitdock-windowtest'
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

Check 'form was built' ($null -ne $form)
Check 'sidebar was built' ($null -ne $side)
Check '18 pages exist' ($pages.Count -eq 18)

# every page has a sidebar button, all inside the sidebar
$missing = @(); $outside = @()
for ($i = 0; $i -lt 18; $i++) {
    $b = $tabBtns[$i]
    if ($null -eq $b) { $missing += $i; continue }
    if ($b.Right -gt $side.Width -or $b.Bottom -gt $side.Height -or $b.Left -lt 0) { $outside += ($i.ToString() + ' ' + $b.Text.Trim()) }
}
Check ('every page has a sidebar button' + $(if ($missing.Count) { ' (missing: ' + ($missing -join ', ') + ')' } else { '' })) ($missing.Count -eq 0)
Check ('all sidebar buttons are inside the sidebar' + $(if ($outside.Count) { ' (outside: ' + ($outside -join '; ') + ')' } else { '' })) ($outside.Count -eq 0)

# title label and Help button
$title = $null
foreach ($c in $side.Controls) { if ($c -is [System.Windows.Forms.Label] -and $c.Text -eq 'GitDock') { $title = $c } }
Check 'title label found' ($null -ne $title)
if ($title) {
    $need = [System.Windows.Forms.TextRenderer]::MeasureText('GitDock', $title.Font).Width
    Check ('title text (' + $need + ' px) fits its label (' + $title.Width + ' px)') ($need -le $title.Width)
    Check ('Help button starts after the title label (' + $title.Right + ' <= ' + $btnHelp.Left + ')') ($btnHelp.Left -ge $title.Right)
}
Check ('Help button is inside the sidebar (' + $btnHelp.Right + ' <= ' + $side.Width + ')') ($btnHelp.Right -le $side.Width)
Check 'Help button text is Help' ($btnHelp.Text -eq 'Help')

# update-check pieces exist
Check 'Check-Updates exists' ($null -ne (Get-Command Check-Updates -ErrorAction SilentlyContinue))
Check 'Test-NewerVersion exists' ($null -ne (Get-Command Test-NewerVersion -ErrorAction SilentlyContinue))
Check 'AppVersionNumber looks like a version' ($AppVersionNumber -match '^\d+(\.\d+){1,3}$')

# information only: controls that stick out of their page panel
$notes = 0
for ($i = 0; $i -lt $pages.Count; $i++) {
    foreach ($c in $pages[$i].Controls) {
        if ($c.Right -gt $pages[$i].Width -or $c.Bottom -gt $pages[$i].Height) { $notes++; Write-Host ('NOTE  page ' + $i + ': "' + $c.Text + '" (' + $c.GetType().Name + ') ends at ' + $c.Right + 'x' + $c.Bottom + ', page is ' + $pages[$i].Width + 'x' + $pages[$i].Height) }
    }
}
Write-Host ('windowtest: ' + $pass + ' passed, ' + $fail + ' failed, ' + $notes + ' layout note(s)')
$form.Dispose()
if ($fail -gt 0) { exit 1 }
