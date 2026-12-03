# scopetest.ps1 - checks Get-ScopesFor with sample `gh auth status` output (no GUI, no network, no sign-in).
# Run as:  powershell -NoProfile -ExecutionPolicy Bypass -File scopetest.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$code = [IO.File]::ReadAllText((Join-Path $root 'GitDock.ps1'))
$a = $code.IndexOf('function Get-ScopesFor')
$b = $code.IndexOf('function Get-Auth {')
if ($a -lt 0 -or $b -lt $a) { Write-Host 'FAIL: function not found'; exit 1 }
. ([scriptblock]::Create($code.Substring($a, $b - $a)))

$pass = 0; $fail = 0
function Check($name, $ok) { if ($ok) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) } }

$two = @"
github.com
  X Failed to log in to github.com account alice (keyring)
  - Active account: false
  - Token scopes: 'delete_repo', 'gist', 'read:org', 'repo', 'workflow'
  ✓ Logged in to github.com account bob (keyring)
  - Active account: true
  - Git operations protocol: https
  - Token: gho_************************************
  - Token scopes: 'admin:org', 'delete_repo', 'gist', 'repo', 'workflow'
"@
$two2 = @"
github.com
  ✓ Logged in to github.com account alice (keyring)
  - Active account: true
  - Token scopes: 'delete_repo', 'gist', 'read:org', 'repo', 'workflow'

  ✓ Logged in to github.com account bob (keyring)
  - Active account: false
  - Token scopes: 'admin:org', 'gist', 'repo'
"@
$old = @"
github.com
  ✓ Logged in to github.com as carol (keyring)
  - Token scopes: 'gist', 'repo'
"@
$new1 = @"
github.com
  ✓ Logged in to github.com account dave (keyring)
  - Active account: true
  - Token scopes: 'gist', 'repo', 'workflow'
"@
$none = @"
github.com
  ✓ Logged in to github.com account erin (keyring)
  - Active account: true
  - Token: gho_****
"@

Check 'two accounts: alice gets her own scopes (no admin:org)' ((Get-ScopesFor $two 'alice') -notmatch 'admin:org' -and (Get-ScopesFor $two 'alice') -match 'workflow')
Check 'two accounts: bob gets his own scopes (admin:org)' ((Get-ScopesFor $two 'bob') -match 'admin:org')
Check 'two accounts, other order: alice has no admin:org' ((Get-ScopesFor $two2 'alice') -notmatch 'admin:org')
Check 'two accounts, other order: bob has admin:org but no workflow' ((Get-ScopesFor $two2 'bob') -match 'admin:org' -and (Get-ScopesFor $two2 'bob') -notmatch 'workflow')
Check 'two accounts: a third, unknown login gets nothing (unknown), not someone else''s scopes' ((Get-ScopesFor $two 'zed') -eq '')
Check 'old format "as NAME" with one account' ((Get-ScopesFor $old 'carol') -match 'repo')
Check 'one account: used even if the login differs in case' ((Get-ScopesFor $new1 'Dave') -match 'workflow')
Check 'no scopes line: empty' ((Get-ScopesFor $none 'erin') -eq '')
Check 'empty text: empty' ((Get-ScopesFor '' 'x') -eq '')

Write-Host ('scopetest: ' + $pass + ' passed, ' + $fail + ' failed')
if ($fail -gt 0) { exit 1 }
