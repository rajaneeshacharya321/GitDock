# lantest-onwork.ps1 - headless test of the receiving callback (Lan-OnWork / Lan-FindProject) with real git.
# No GUI, no network, no GitHub: the "GitHub" remote is a local bare repository, the project's origin URL is faked.
$ErrorActionPreference = 'Continue'
$src = Join-Path $PSScriptRoot 'GitDock.ps1'
$errs = $null; $tok = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($src, [ref]$tok, [ref]$errs)
$want = 'Lan-FindProject', 'Lan-OnWork', 'Get-RepoDir', 'Get-OriginFull'
$found = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $want -contains $n.Name }, $true))
if ($found.Count -ne $want.Count) { throw ('Expected ' + $want.Count + ' functions in GitDock.ps1, found ' + $found.Count) }
foreach ($f in $found) { . ([scriptblock]::Create($f.Extent.Text)) }

function Run-Cmd {
    param([string]$Exe, [string[]]$Arguments, [string]$Cwd, $Env, [int]$TimeoutSec = 0)
    Push-Location $Cwd
    try { $o = (& $Exe @Arguments 2>&1 | ForEach-Object { [string]$_ }) -join "`n"; $c = $LASTEXITCODE } finally { Pop-Location }
    return [pscustomobject]@{ Code = $c; Out = $o; Err = '' }
}
$script:logs = @()
function Write-Log($m) { $script:logs += [string]$m }
function Detect-Tools { }
$script:Git = 'git'
$script:pass = 0; $script:fail = 0
function T($name, $cond) { if ($cond) { $script:pass++; Write-Host ('PASS  ' + $name) } else { $script:fail++; Write-Host ('FAIL  ' + $name) -ForegroundColor Red } }
function G($dir, [string[]]$a) { return (Run-Cmd 'git' $a $dir) }
function Work($branch, $repo, $title, $path) { return (@(Lan-OnWork @{ From = 'SENDER-PC'; Repo = $repo; Branch = $branch; Title = $title; Path = $path }) | Select-Object -Last 1) }

$root = Join-Path $env:TEMP ('gd_onwork_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $root | Out-Null
$a = Join-Path $root 'a'; $b = Join-Path $root 'b'
try {
    $null = G $root @('init', '-q', '--bare', '-b', 'main', 'remote.git')
    $null = G $root @('clone', '-q', 'remote.git', 'a'); $null = G $root @('clone', '-q', 'remote.git', 'b')
    foreach ($d in @($a, $b)) { $null = G $d @('config', 'user.email', 't@t'); $null = G $d @('config', 'user.name', 't'); $null = G $d @('config', 'core.autocrlf', 'false') }
    Set-Content -Path (Join-Path $a 'f.txt') -Value 'one'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'init'); $null = G $a @('branch', '-M', 'main'); $null = G $a @('push', '-q', '-u', 'origin', 'main')
    $null = G $a @('fetch', '-q', 'origin')
    $null = G $b @('fetch', '-q', 'origin')
    $null = G $b @('remote', 'set-url', 'origin', 'https://github.com/club/demo.git')
    $script:projects = @([pscustomobject]@{ source = (Join-Path $root 'does-not-exist'); repo = '' }, [pscustomobject]@{ source = $b; repo = '' })

    T 'project is found by its GitHub origin' ((Lan-FindProject 'club/demo') -eq $b)
    T 'project match ignores upper/lower case' ((Lan-FindProject 'Club/Demo') -eq $b)
    T 'unknown repository finds nothing' ($null -eq (Lan-FindProject 'club/other'))

    # sender makes a task and a bundle
    $null = G $a @('checkout', '-q', '-b', 'task/fix-login')
    Set-Content -Path (Join-Path $a 'g.txt') -Value 'login fix'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'Fix login')
    $bundle1 = Join-Path $root 'one.bundle'
    $r = G $a @('bundle', 'create', $bundle1, 'task/fix-login', '^origin/main')
    T 'sender can make the bundle' ($r.Code -eq 0)
    $sha1 = (G $a @('rev-parse', 'task/fix-login')).Out.Trim()

    $res = Work 'task/fix-login' 'club/demo' 'Fix login' $bundle1
    T 'good work is accepted (empty answer)' ([string]$res -eq '')
    T 'work sits in refs/gitdock/inbox/<branch>' ((G $b @('rev-parse', 'refs/gitdock/inbox/task/fix-login')).Out.Trim() -eq $sha1)
    T 'no branch of the project was created' ([string](G $b @('branch', '--list', 'task/fix-login')).Out.Trim() -eq '')
    T 'project files are untouched' (-not (Test-Path (Join-Path $b 'g.txt')))
    T 'the log says what was received' (@($script:logs | Where-Object { $_ -like 'Received "Fix login"*' }).Count -eq 1)

    $res = Work 'task/fix-login' 'Club/Demo' 'Fix login again' $bundle1
    T 'the same work again is accepted (repository name in other case)' ([string]$res -eq '')

    # newer work for the same task replaces the received copy
    Set-Content -Path (Join-Path $a 'g.txt') -Value 'login fix v2'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'Fix login v2')
    $bundle2 = Join-Path $root 'two.bundle'
    $null = G $a @('bundle', 'create', $bundle2, 'task/fix-login', '^origin/main')
    $sha2 = (G $a @('rev-parse', 'task/fix-login')).Out.Trim()
    $res = Work 'task/fix-login' 'club/demo' 'Fix login v2' $bundle2
    T 'newer work for the same task is accepted' ([string]$res -eq '')
    T 'the received copy moved to the newer work' ((G $b @('rev-parse', 'refs/gitdock/inbox/task/fix-login')).Out.Trim() -eq $sha2)

    $res = Work 'task/fix-login' 'club/other' 'x' $bundle1
    T 'unknown repository: message for the sender' ([string]$res -like '*no project connected to club/other*')
    $res = Work 'task/nope' 'club/demo' 'x' $bundle1
    T 'branch that is not in the file: message for the sender' ([string]$res -like '*does not hold the branch task/nope*')

    # a file whose earlier work the receiver does not have
    $null = G $a @('checkout', '-q', 'main')
    Set-Content -Path (Join-Path $a 'extra.txt') -Value 'only on the sender'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'extra, never pushed')
    $null = G $a @('checkout', '-q', '-b', 'task/y')
    Set-Content -Path (Join-Path $a 'y.txt') -Value 'y'
    $null = G $a @('add', '-A'); $null = G $a @('commit', '-qm', 'y')
    $bundle3 = Join-Path $root 'three.bundle'
    $r3 = G $a @('bundle', 'create', $bundle3, 'task/y', '^main')
    T 'sender can make a bundle that needs a commit the receiver lacks' ($r3.Code -eq 0)
    $res = Work 'task/y' 'club/demo' 'y' $bundle3
    T 'missing earlier work: clear message that says Get latest' ([string]$res -like '*cannot use this work file yet*' -and [string]$res -like '*Get latest*')
    T 'nothing was received for the refused file' ([string](G $b @('rev-parse', '--verify', '-q', 'refs/gitdock/inbox/task/y')).Out.Trim() -eq '')

    $res = Work 'task/fix-login' 'club/demo' 'x' (Join-Path $root 'missing.bundle')
    T 'a missing file gives a message instead of a crash' ([string]$res -ne '')
}
finally { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host ''
Write-Host ('lantest-onwork: ' + $script:pass + ' passed, ' + $script:fail + ' failed')
if ($script:fail -gt 0) { exit 1 }
