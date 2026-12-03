# parsecheck.ps1 - parse-check one or more PowerShell files without running them.
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Files)
$bad = 0
foreach ($f in $Files) {
    $tokens = $null; $errs = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path -LiteralPath $f).Path, [ref]$tokens, [ref]$errs)
    if ($errs -and $errs.Count -gt 0) { Write-Host ($f + ': ERROR ' + $errs[0].Message + ' (line ' + $errs[0].Extent.StartLineNumber + ')'); $bad++ }
    else { Write-Host ($f + ': parses cleanly') }
}
if ($bad -gt 0) { exit 1 }
