$ErrorActionPreference = 'Continue'
$src = Join-Path (Get-Location).Path 'GitDock.ps1'
$errs = $null; $tok = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($src, [ref]$tok, [ref]$errs)
$want = 'Flow-Ref', 'Flow-Base', 'Flow-IsShared', 'Flow-Slug', 'Flow-Dirty'
foreach ($f in $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $want -contains $n.Name }, $true)) { . ([scriptblock]::Create($f.Extent.Text)) }
function Run-Cmd {
    param([string]$Exe, [string[]]$Arguments, [string]$Cwd, $Env, [int]$TimeoutSec = 0)
    Push-Location $Cwd
    try { $o = (& $Exe @Arguments 2>&1 | ForEach-Object { [string]$_ }) -join "`n"; $c = $LASTEXITCODE } finally { Pop-Location }
    return [pscustomobject]@{ Code = $c; Out = $o; Err = '' }
}
$script:Git = 'git'; $script:Gh = $null
$script:pass = 0; $script:fail = 0
function T($name, $cond) { if ($cond) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) } }
function G($dir, [string[]]$a) { return (Run-Cmd 'git' $a $dir) }

T 'slug basic' ((Flow-Slug 'Fix Login Screen!') -eq 'fix-login-screen')
T 'slug non-ascii gives empty' ((Flow-Slug ([string][char]0x00F1 + [string][char]0x00E9)) -eq '')
T 'slug long is cut to 40' ((Flow-Slug ('word ' * 30)).Length -le 40)
T 'shared: staging' (Flow-IsShared 'staging' 'staging')
T 'shared: main' (Flow-IsShared 'main' 'staging')
T 'shared: task branch is not shared' (-not (Flow-IsShared 'task/x' 'staging'))

$root = Join-Path $env:TEMP ('gd_flowtest_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $root | Out-Null
$a = Join-Path $root 'a'; $b = Join-Path $root 'b'
try {
    $null = G $root @('init', '-q', '--bare', '-b', 'main', 'remote.git')
    $null = G $root @('clone', '-q', 'remote.git', 'a'); $null = G $root @('clone', '-q', 'remote.git', 'b')
    foreach ($d in @($a, $b)) { $null = G $d @('config', 'user.email', 't@t'); $null = G $d @('config', 'user.name', 't'); $null = G $d @('config', 'core.autocrlf', 'false') }
    Set-Content -Path (Join-Path $a 'f.txt') -Value 'one'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'init'); $null = G $a @('branch', '-M', 'main'); $null = G $a @('push', '-q', '-u', 'origin', 'main')
    $null = G $a @('fetch', 'origin', '--prune')
    T 'base is main when no staging exists' ((Flow-Base $a $null) -eq 'main')
    $null = G $a @('branch', 'staging'); $null = G $a @('push', '-q', 'origin', 'staging'); $null = G $a @('fetch', 'origin', '--prune')
    T 'base is staging once it exists' ((Flow-Base $a $null) -eq 'staging')
    T 'Flow-Ref finds origin/staging' (Flow-Ref $a 'refs/remotes/origin/staging')
    T 'Flow-Ref misses a nonsense ref' (-not (Flow-Ref $a 'refs/remotes/origin/nope'))

    # Start a task with an unsent change
    Add-Content -Path (Join-Path $a 'f.txt') -Value 'wip'
    T 'dirty count is 1' ((Flow-Dirty $a) -eq 1)
    $r = G $a @('checkout', '-b', 'task/fix-login', '--no-track', 'origin/staging')
    T 'start task: checkout ok' ($r.Code -eq 0)
    T 'start task: branch name' ((G $a @('branch', '--show-current')).Out.Trim() -eq 'task/fix-login')
    T 'start task: change came along' ((Flow-Dirty $a) -eq 1)
    # Send for review (git part)
    $null = G $a @('add', '-A')
    T 'diff --cached --quiet reports changes (code 1)' ((G $a @('diff', '--cached', '--quiet')).Code -eq 1)
    $null = G $a @('commit', '-qm', 'my work')
    T 'diff --cached --quiet clean afterwards (code 0)' ((G $a @('diff', '--cached', '--quiet')).Code -eq 0)
    T 'ahead count is 1' ((G $a @('rev-list', '--count', 'origin/staging..HEAD')).Out.Trim() -eq '1')
    $r = G $a @('push', '-u', 'origin', 'HEAD')
    T 'push task branch ok' ($r.Code -eq 0)
    $null = G $a @('fetch', 'origin', '--prune')
    T 'task branch exists on remote' (Flow-Ref $a 'refs/remotes/origin/task/fix-login')

    # Teammate advances staging (different file), then Get latest on the task
    $null = G $b @('fetch', '-q', 'origin'); $null = G $b @('checkout', '-q', 'staging')
    Set-Content -Path (Join-Path $b 'g.txt') -Value 'team'
    $null = G $b @('add', '-A'); $null = G $b @('commit', '-qm', 'team'); $null = G $b @('push', '-q', 'origin', 'staging')
    Add-Content -Path (Join-Path $a 'f.txt') -Value 'more wip'
    $null = G $a @('fetch', 'origin', '--prune')
    $c = G $a @('rev-list', '--left-right', '--count', 'origin/staging...HEAD')
    T 'left-right count parses as behind=1 ahead=1' ($c.Out.Trim() -match '^(\d+)\s+(\d+)$' -and $Matches[1] -eq '1' -and $Matches[2] -eq '1')
    $r = G $a @('merge', '--no-edit', '--autostash', 'origin/staging')
    T 'get latest: merge with autostash ok' ($r.Code -eq 0)
    T 'get latest: teammate file arrived' (Test-Path (Join-Path $a 'g.txt'))
    T 'get latest: unsent change still there' ((Get-Content (Join-Path $a 'f.txt') -Raw) -match 'more wip')

    # Back to shared version: dirty tree is detected, works when clean
    T 'back: dirty tree is detected' ((Flow-Dirty $a) -ge 1)
    $null = G $a @('commit', '-qam', 'save')
    $r = G $a @('checkout', 'staging')
    T 'back: checkout staging ok when clean' ($r.Code -eq 0)
    $r = G $a @('merge', '--ff-only', '--autostash', 'origin/staging')
    T 'get latest on shared branch: ff-only ok' ($r.Code -eq 0)

    # Conflict: both change the same line, merge is aborted and tree is left clean
    $null = G $a @('checkout', '-q', 'task/fix-login')
    Set-Content -Path (Join-Path $a 'f.txt') -Value 'mine'; $null = G $a @('commit', '-qam', 'mine')
    $null = G $b @('checkout', '-q', 'staging'); Set-Content -Path (Join-Path $b 'f.txt') -Value 'theirs'
    $null = G $b @('commit', '-qam', 'theirs'); $null = G $b @('push', '-q', 'origin', 'staging')
    $null = G $a @('fetch', 'origin', '--prune')
    $r = G $a @('merge', '--no-edit', '--autostash', 'origin/staging')
    T 'conflict: merge reports failure' ($r.Code -ne 0)
    $null = G $a @('merge', '--abort')
    T 'conflict: abort leaves a clean tree' ((Flow-Dirty $a) -eq 0)
    T 'conflict: my work is intact' ((Get-Content (Join-Path $a 'f.txt') -Raw) -match 'mine')
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host ''
Write-Host ('RESULT: ' + $script:pass + ' passed, ' + $script:fail + ' failed')
