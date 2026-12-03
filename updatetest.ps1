# updatetest.ps1 - tests Test-NewerVersion from GitDock.ps1 (no window, no network, no git).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$tokens = $null; $errs = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'GitDock.ps1'), [ref]$tokens, [ref]$errs)
$fn = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-NewerVersion' }, $true) | Select-Object -First 1
if (-not $fn) { Write-Host 'FAIL: Test-NewerVersion not found in GitDock.ps1'; exit 1 }
. ([scriptblock]::Create($fn.Extent.Text))

$pass = 0; $fail = 0
function Check($name, $ok) { if ($ok) { $script:pass++ } else { $script:fail++; Write-Host ('FAIL: ' + $name) } }
function Throws($sb) { try { & $sb | Out-Null; return $false } catch { return $true } }

Check 'newer minor'            ((Test-NewerVersion '0.8.0' '0.7.0') -eq $true)
Check 'same version'           ((Test-NewerVersion '0.7.0' '0.7.0') -eq $false)
Check 'older version'          ((Test-NewerVersion '0.6.9' '0.7.0') -eq $false)
Check 'leading v'              ((Test-NewerVersion 'v1.0.0' '0.7.0') -eq $true)
Check 'leading V and spaces'   ((Test-NewerVersion ' V1.0.0 ' '0.7.0') -eq $true)
Check 'bare number is newer'   ((Test-NewerVersion '2' '0.7.0') -eq $true)
Check 'bare number same major' ((Test-NewerVersion 'v0' '0.7.0') -eq $false)
Check 'two-part version'       ((Test-NewerVersion '0.10' '0.9.0') -eq $true)
Check 'numeric not text order' ((Test-NewerVersion '0.10.0' '0.9.0') -eq $true)
Check 'beta tag throws'        (Throws { Test-NewerVersion '1.0-beta' '0.7.0' })
Check 'empty tag throws'       (Throws { Test-NewerVersion '' '0.7.0' })
Check 'garbage throws'         (Throws { Test-NewerVersion 'latest' '0.7.0' })

Write-Host ('updatetest: ' + $pass + ' passed, ' + $fail + ' failed')
if ($fail -gt 0) { exit 1 }
