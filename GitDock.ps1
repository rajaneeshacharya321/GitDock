# =====================================================================
#  GitDock
#  Commit, push and build ANY of your projects on GitHub - plus the everyday
#  GitHub extras (repos, Actions runs, releases, issues / PRs, branches).
# =====================================================================
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (-not ('DpiAware' -as [type])) {
Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public class DpiAware { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
"@
}
[void][DpiAware]::SetProcessDPIAware()
[System.Windows.Forms.Application]::EnableVisualStyles()

# ---------------- paths & state ----------------
$script:page = 0
$AppDir       = Join-Path $env:LOCALAPPDATA 'GitDock'
$WorkDir      = Join-Path $AppDir 'work'
$TmpDir       = Join-Path $AppDir 'tmp'
$SettingsFile = Join-Path $AppDir 'settings.json'
$OutRoot      = Join-Path $env:USERPROFILE 'Downloads\GitDock Builds'
$OldSettings  = Join-Path $env:LOCALAPPDATA 'PendriveSyncBuilder\settings.json'
foreach ($d in @($AppDir, $WorkDir, $TmpDir)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }

$script:Git = $null; $script:Gh = $null; $script:Adb = $null; $script:Keytool = $null
$script:Auth = $null
$script:cancel = $false; $script:busy = $false; $script:signing = $false
$script:curStep = 0
$script:lastApk = $null; $script:lastOut = $null
$script:AuthNote = ''; $script:AuthNoteLogged = ''
$script:lastCheck = (Get-Date).AddMinutes(-1)
$script:projects = New-Object System.Collections.ArrayList
$script:cur = $null
$script:suspend = $false
$script:page = 0
$script:loaded = @{}

# ---------------- look & feel ----------------
# Every position/size is multiplied by the screen scale (100%, 125%, 150%...) so nothing gets clipped.
$gfx = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero); $Scale = $gfx.DpiX / 96.0; $gfx.Dispose()
# shrink layout AND fonts together when the screen is small, so the whole window always fits
$wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$fit = [Math]::Min(1.0, [Math]::Min(($wa.Width - 20) / (1000.0 * $Scale), ($wa.Height - 70) / (776.0 * $Scale)))
if ($fit -lt 0.7) { $fit = 0.7 }
$Scale = $Scale * $fit
function S($v) { return [int][Math]::Round($v * $Scale) }
function Pt($x, $y) { return (New-Object System.Drawing.Point((S $x), (S $y))) }
function Sz($w, $h) { return (New-Object System.Drawing.Size((S $w), (S $h))) }
function C($r, $g, $b) { [System.Drawing.Color]::FromArgb($r, $g, $b) }
$cBg = C 17 21 29;  $cPanel = C 27 33 45;  $cInput = C 36 43 58;  $cBtn = C 52 61 80
$cText = C 230 234 242;  $cMuted = C 140 150 168;  $cAccent = C 66 133 244
$cOk = C 88 204 130;  $cErr = C 240 96 96;  $cWarn = C 240 190 80
$fontBase  = New-Object System.Drawing.Font('Segoe UI', (9.5 * $fit))
$fontBold  = New-Object System.Drawing.Font('Segoe UI Semibold', (10.5 * $fit))
$fontTitle = New-Object System.Drawing.Font('Segoe UI Semibold', (17 * $fit))
$fontSmall = New-Object System.Drawing.Font('Segoe UI Semibold', (8 * $fit))
$sideBg = C 11 14 20
$fontMono  = New-Object System.Drawing.Font('Consolas', (9 * $fit))
$G = @{ pending = [string][char]0x25CB; run = [string][char]0x25CF; ok = [string][char]0x2713; fail = [string][char]0x2717; skip = [string][char]0x2013 }

function New-Label($parent, $text, $x, $y, $w, $h, $muted, $font) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $text; $l.UseMnemonic = $false
    $l.Location = Pt $x $y
    $l.Size = Sz $w $h
    if ($muted) { $l.ForeColor = $cMuted } else { $l.ForeColor = $cText }
    $l.BackColor = [System.Drawing.Color]::Transparent
    if ($font) { $l.Font = $font }
    $parent.Controls.Add($l)
    return $l
}
function New-Text($parent, $x, $y, $w, $text) {
    $t = New-Object System.Windows.Forms.TextBox
    $t.Location = Pt $x $y
    $t.Width = S $w
    $t.Text = $text
    $t.BorderStyle = 'FixedSingle'
    $t.BackColor = $cInput; $t.ForeColor = $cText
    $parent.Controls.Add($t)
    return $t
}
function New-Button($parent, $text, $x, $y, $w, $h, $accent) {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $text; $b.UseMnemonic = $false
    $b.Location = Pt $x $y
    $b.Size = Sz $w $h
    $b.FlatStyle = 'Flat'; $b.FlatAppearance.BorderSize = 0
    if ($accent) { $b.BackColor = $cAccent } else { $b.BackColor = $cBtn }
    $b.ForeColor = [System.Drawing.Color]::White
    $b.Cursor = [System.Windows.Forms.Cursors]::Hand
    $parent.Controls.Add($b)
    return $b
}
function New-ButtonRow($parent, $x, $y, $labels) {
    $out = @()
    foreach ($t in $labels) {
        $w = 24 + [int](7.2 * $t.Length)
        $out += (New-Button $parent $t $x $y $w 28 $false)
        $x += $w + 8
    }
    return ,$out
}
function New-Check($parent, $text, $x, $y, $w, $checked) {
    $c = New-Object System.Windows.Forms.CheckBox
    $c.Text = $text; $c.UseMnemonic = $false
    $c.Location = Pt $x $y
    $c.Size = Sz $w 24
    $c.ForeColor = $cText; $c.BackColor = [System.Drawing.Color]::Transparent
    $c.Checked = $checked
    $parent.Controls.Add($c)
    return $c
}
function New-Combo($parent, $x, $y, $w, $items, $sel) {
    $c = New-Object System.Windows.Forms.ComboBox
    $c.Location = Pt $x $y; $c.Width = S $w
    $c.DropDownStyle = 'DropDownList'; $c.FlatStyle = 'Flat'
    $c.BackColor = $cInput; $c.ForeColor = $cText
    foreach ($i in $items) { [void]$c.Items.Add($i) }
    if ($c.Items.Count -gt 0) { $c.SelectedIndex = $sel }
    $parent.Controls.Add($c)
    return $c
}
function New-Card($parent, $title, $x, $y, $w, $h) {
    $p = New-Object System.Windows.Forms.Panel
    $p.Location = Pt $x $y
    $p.Size = Sz $w $h
    $p.BackColor = $cPanel
    $null = New-Label $p $title 16 8 ($w - 32) 26 $false $fontBold
    $parent.Controls.Add($p)
    return $p
}
function New-List($parent, $x, $y, $w, $h, $cols) {
    $lv = New-Object System.Windows.Forms.ListView
    $lv.Location = Pt $x $y; $lv.Size = Sz $w $h
    $lv.View = 'Details'; $lv.FullRowSelect = $true; $lv.HideSelection = $false; $lv.MultiSelect = $false
    $lv.BackColor = $cInput; $lv.ForeColor = $cText; $lv.BorderStyle = 'FixedSingle'
    foreach ($c in $cols) { [void]$lv.Columns.Add($c[0], (S $c[1])) }
    $parent.Controls.Add($lv)
    return $lv
}
function Fill-List($lv, $rows) {
    $lv.BeginUpdate()
    $lv.Items.Clear()
    foreach ($r in $rows) {
        $it = New-Object System.Windows.Forms.ListViewItem
        $it.Text = [string]$r.Cells[0]
        for ($i = 1; $i -lt $r.Cells.Count; $i++) { [void]$it.SubItems.Add([string]$r.Cells[$i]) }
        $it.Tag = $r.Tag
        if ($r.Color) { $it.ForeColor = $r.Color }
        [void]$lv.Items.Add($it)
    }
    $lv.EndUpdate()
}
function Sel-Tag($lv) {
    if ($lv.SelectedItems.Count -gt 0) { return $lv.SelectedItems[0].Tag }
    return $null
}

# ---------------- window ----------------
$form = New-Object System.Windows.Forms.Form
$form.Text = 'GitDock'
$form.AutoScaleMode = 'None'
$form.StartPosition = 'CenterScreen'
$form.ClientSize = Sz 1000 776
$form.BackColor = $cBg; $form.ForeColor = $cText; $form.Font = $fontBase
$form.FormBorderStyle = 'FixedSingle'; $form.MaximizeBox = $false
$form.AutoScroll = $true
$tips = New-Object System.Windows.Forms.ToolTip
$tips.AutoPopDelay = 14000

# ----- sidebar -----
$side = New-Object System.Windows.Forms.Panel
$side.Location = Pt 0 0; $side.Size = Sz 168 776; $side.BackColor = $sideBg
$form.Controls.Add($side)
$null = New-Label $side 'GitDock' 16 12 102 30 $false $fontTitle
$btnHelp = New-Button $side 'Help' 120 16 40 24 $false
$tips.SetToolTip($btnHelp, 'Version, first steps and where GitDock keeps its data.')
$null = New-Label $side 'GitHub, made easy' 18 40 140 16 $true $fontSmall
$navItems = @(
    @{ Cap = 'WORK' }, @{ Page = 12; Text = 'Simple flow' }, @{ Page = 0; Text = 'Commit && Build' }, @{ Page = 5; Text = 'History && Branches' },
    @{ Cap = 'GITHUB' }, @{ Page = 1; Text = 'Repositories' }, @{ Page = 2; Text = 'Actions' }, @{ Page = 3; Text = 'Releases' },
    @{ Page = 4; Text = 'Issues && PRs' }, @{ Page = 6; Text = 'Gists' }, @{ Page = 7; Text = 'Repo settings' }, @{ Page = 8; Text = 'Explore' },
    @{ Cap = 'TEAM' }, @{ Page = 13; Text = 'Review inbox' }, @{ Page = 14; Text = 'Pipeline' }, @{ Page = 11; Text = 'Club setup' }, @{ Page = 15; Text = 'Activity' }, @{ Page = 16; Text = 'Backups' }, @{ Page = 17; Text = 'LAN transfer' },
    @{ Cap = 'ACCOUNTS' }, @{ Page = 9; Text = 'Accounts' }, @{ Page = 10; Text = 'Migrate account' }
)
$tabBtns = New-Object 'object[]' 18
$ny = 70
foreach ($it in $navItems) {
    if ($it.Cap) { $null = New-Label $side $it.Cap 18 ($ny + 8) 130 16 $true $fontSmall; $ny += 28 }
    else {
        $b = New-Button $side ('   ' + $it.Text) 8 $ny 152 32 $false
        $b.UseMnemonic = $true; $b.TextAlign = 'MiddleLeft'; $b.BackColor = $sideBg
        $b.FlatAppearance.MouseOverBackColor = $cBtn
        $tabBtns[$it.Page] = $b
        $ny += 33
    }
}

# ----- header: project + account -----
$null = New-Label $form 'Project' 184 16 56 22 $false $null
$cmbProj = New-Combo $form 244 13 250 @() 0
$btnAddFolder = New-Button $form 'Add folder...' 500 12 110 28 $false
$btnAddZip = New-Button $form 'Add ZIP...' 616 12 96 28 $false
$btnRemove = New-Button $form 'Remove' 718 12 84 28 $false
$tips.SetToolTip($btnRemove, 'Removes the project from this list only. Your files and the GitHub repository are not touched.')
$lblChip = New-Label $form '' 812 16 172 22 $true $null
$lblChip.TextAlign = 'MiddleRight'; $lblChip.Cursor = [System.Windows.Forms.Cursors]::Hand
$tips.SetToolTip($lblChip, 'The GitHub account in use. Click to manage accounts.')
$lblTools = New-Label $form '' 184 48 800 20 $true $null

$pages = @()
for ($i = 0; $i -lt 18; $i++) {
    $pg = New-Object System.Windows.Forms.Panel
    $pg.Location = Pt 184 78; $pg.Size = Sz 800 500
    $pg.BackColor = $cBg; $pg.Visible = ($i -eq 0)
    $form.Controls.Add($pg)
    $pages += $pg
}

# ================= page 0 : commit & build =================
$pg0 = $pages[0]
$cardA = New-Card $pg0 'Project' 0 0 800 140
$null = New-Label $cardA 'Source' 16 40 90 22 $false $null
$txtSource = New-Text $cardA 112 37 480 ''
$btnSrcFolder = New-Button $cardA 'Folder...' 600 35 90 28 $false
$btnSrcZip = New-Button $cardA 'ZIP...' 696 35 88 28 $false
$null = New-Label $cardA 'Repository' 16 74 90 22 $false $null
$txtRepo = New-Text $cardA 112 71 250 ''
$chkPrivate = New-Check $cardA 'Private if new' 374 71 200 $true
$lblBranch = New-Label $cardA '' 584 74 200 20 $true $null
$null = New-Label $cardA 'Message' 16 108 90 22 $false $null
$txtMsg = New-Text $cardA 112 105 672 ''
$tips.SetToolTip($txtSource, 'A project FOLDER (worked on in place) or a project ZIP (unpacked into GitDock''s own working copy each time).')
$tips.SetToolTip($txtRepo, 'Repository name, or owner/name. Created on GitHub if it does not exist yet.')
$tips.SetToolTip($txtMsg, 'Commit message. Leave empty for an automatic "Update <date>".')

$cardB = New-Card $pg0 'Before you commit   (all optional)' 0 148 800 132
$null = New-Label $cardB 'Run command' 16 40 90 22 $false $null
$txtPre = New-Text $cardB 112 37 576 ''
$null = New-Label $cardB 'App name' 16 72 90 22 $false $null
$txtName = New-Text $cardB 112 69 190 ''
$null = New-Label $cardB 'Logo' 316 72 40 22 $false $null
$txtLogo = New-Text $cardB 358 69 240 ''
$btnLogo = New-Button $cardB 'Browse...' 604 67 84 28 $false
$chkCrop = New-Check $cardB 'Crop logo to fill' 112 98 190 $false
$btnKey = New-Button $cardB 'Create signing key' 316 96 180 28 $false
$pic = New-Object System.Windows.Forms.PictureBox
$pic.Location = Pt 700 34; $pic.Size = Sz 82 82
$pic.SizeMode = 'Zoom'; $pic.BackColor = $cInput
$cardB.Controls.Add($pic)
$tips.SetToolTip($txtPre, 'Any command to run inside the project right before the commit (for example: python make_assets.py). Leave empty to skip.')
$tips.SetToolTip($txtName, 'Android only: sets the app_name string. Leave empty to keep the project''s own name.')
$tips.SetToolTip($txtLogo, 'Android only: replaces the launcher icon (ic_launcher) with this image. Leave empty to keep it.')
$tips.SetToolTip($btnKey, 'Android: creates a debug.keystore in the project (needs Java''s keytool). Builds are then always signed with the same key, so new APKs install as updates.')

$cardC = New-Card $pg0 'Build' 0 288 800 136
$null = New-Label $cardC 'Build type' 16 41 90 22 $false $null
$cmbType = New-Combo $cardC 112 38 240 @('Just commit & push', 'Android APK (Gradle)', 'Run an existing workflow') 0
$null = New-Label $cardC 'Workflow' 366 41 70 22 $false $null
$txtWf = New-Text $cardC 440 38 130 'build.yml'
$chkRelease = New-Check $cardC 'Publish to Releases' 584 38 200 $true
$null = New-Label $cardC 'Java' 16 75 90 22 $false $null
$txtJava = New-Text $cardC 112 72 56 '17'
$null = New-Label $cardC 'Gradle' 184 75 54 22 $false $null
$txtGradle = New-Text $cardC 240 72 70 '8.9'
$null = New-Label $cardC 'Task' 326 75 40 22 $false $null
$txtTask = New-Text $cardC 368 72 160 'assembleDebug'
$chkUpload = New-Check $cardC 'Commit & push' 16 102 150 $true
$chkBuild = New-Check $cardC 'Build on GitHub' 172 102 160 $true
$chkPull = New-Check $cardC 'Pull first (rebase)' 340 102 170 $true
$chkOpen = New-Check $cardC 'Open folder when done' 516 102 160 $true
$chkStarter = New-Check $cardC 'Starter files' 678 102 106 $true
$tips.SetToolTip($chkStarter, 'Adds a README, a LICENSE (MIT) and a .gitignore if the project has none. Never overwrites your own.')
$tips.SetToolTip($cmbType, 'Just commit & push: no build.   Android APK: uses (or creates) a GitHub Actions workflow that builds the APK.   Existing workflow: triggers the workflow file you name and downloads whatever it produces.')
$tips.SetToolTip($txtWf, 'Workflow file in .github/workflows. If it is missing and the type is Android APK, GitDock writes it for you.')
$tips.SetToolTip($txtJava, 'Only used when GitDock writes a new Android workflow.')
$tips.SetToolTip($txtGradle, 'Only used when the project has no gradlew wrapper.')
$tips.SetToolTip($chkPull, 'Before pushing, rebase on top of whatever is already on GitHub, so the push is not rejected.')
$btnBuild = New-Button $pg0 'Go' 0 440 800 38 $true
$btnBuild.Font = $fontBold

# ================= page 1 : repositories =================
$pg1 = $pages[1]
$r = New-ButtonRow $pg1 0 0 @('Refresh', 'New repo...', 'Clone', 'Use for project', 'Open', 'Visibility', 'Delete...')
$btnRpRefresh = $r[0]; $btnRpNew = $r[1]; $btnRpClone = $r[2]; $btnRpUse = $r[3]; $btnRpOpen = $r[4]; $btnRpVis = $r[5]; $btnRpDel = $r[6]
$cmbOwner = New-Combo $pg1 0 37 130 @('(me)') 0
$r = New-ButtonRow $pg1 138 36 @('Fork...', 'Sync fork', 'Rename...', 'Description...', 'Archive', 'Star', 'More...')
$btnRpFork = $r[0]; $btnRpSync = $r[1]; $btnRpRename = $r[2]; $btnRpDesc = $r[3]; $btnRpArch = $r[4]; $btnRpStar = $r[5]; $btnRpMore = $r[6]
$tips.SetToolTip($btnRpClone, 'Download the selected repository to a folder and add it as a project.')
$tips.SetToolTip($btnRpUse, 'Point the current project at the selected repository.')
$tips.SetToolTip($btnRpVis, 'Switch the selected repository between public and private.')
$tips.SetToolTip($cmbOwner, 'Whose repositories to list: yours, or one of your organizations.')
$tips.SetToolTip($btnRpFork, 'Make your own copy of any public repository (type owner/name or paste its link).')
$tips.SetToolTip($btnRpSync, 'Bring a fork up to date with the repository it was forked from.')
$tips.SetToolTip($btnRpDesc, 'Edit the description, website and topics.')
$tips.SetToolTip($btnRpArch, 'Archive makes the repository read-only. Click again on an archived one to bring it back.')
$tips.SetToolTip($btnRpMore, 'Everything else: watch, pages, transfer, default branch, backup, ... (also on right-click).')
$lvRepos = New-List $pg1 0 72 800 420 @(@('Repository', 250), @('Visibility', 80), @('Updated', 130), @('Description', 334))
$mnuRepo = New-Object System.Windows.Forms.ContextMenuStrip
$mnuRepo.BackColor = $cPanel; $mnuRepo.ForeColor = $cText
$lvRepos.ContextMenuStrip = $mnuRepo

# ================= page 2 : actions =================
$pg2 = $pages[2]
$r = New-ButtonRow $pg2 0 0 @('Refresh', 'Re-run', 'Cancel run', 'Download', 'Failed log', 'Open')
$btnRunRefresh = $r[0]; $btnRunRerun = $r[1]; $btnRunCancel = $r[2]; $btnRunDl = $r[3]; $btnRunLog = $r[4]; $btnRunOpen = $r[5]
$r = New-ButtonRow $pg2 0 36 @('Run workflow...', 'Full log', 'Delete run', 'Workflows...')
$btnRunWf = $r[0]; $btnRunFull = $r[1]; $btnRunDel = $r[2]; $btnRunWfs = $r[3]
$tips.SetToolTip($btnRunDl, 'Download everything the selected run produced (artifacts).')
$tips.SetToolTip($btnRunLog, 'Show the key error lines of a failed run in the log.')
$tips.SetToolTip($btnRunWf, 'Start any workflow by hand (it needs "workflow_dispatch" in its file).')
$tips.SetToolTip($btnRunWfs, 'List the workflows of this repository and turn them on or off.')
$lvRuns = New-List $pg2 0 72 800 420 @(@('#', 55), @('Workflow', 150), @('Commit / title', 270), @('Branch', 100), @('Result', 110), @('Started', 115))

# ================= page 3 : releases =================
$pg3 = $pages[3]
$r = New-ButtonRow $pg3 0 0 @('Refresh', 'New release...', 'Edit...', 'Upload files...', 'Download', 'Delete')
$btnRelRefresh = $r[0]; $btnRelNew = $r[1]; $btnRelEdit = $r[2]; $btnRelUp = $r[3]; $btnRelDl = $r[4]; $btnRelDel = $r[5]
$r = New-ButtonRow $pg3 0 36 @('Clean old builds...', 'Open', 'Copy link')
$btnRelClean = $r[0]; $btnRelOpen = $r[1]; $btnRelCopy = $r[2]
$tips.SetToolTip($btnRelClean, 'Deletes old releases named build-<number>, keeping only the newest few.')
$tips.SetToolTip($btnRelNew, 'Publish a version with notes and files (for example an APK).')
$lvRel = New-List $pg3 0 72 800 420 @(@('Tag', 190), @('Title', 280), @('Published', 150), @('Kind', 170))

# ================= page 4 : issues & PRs =================
$pg4 = $pages[4]
$cmbKind = New-Combo $pg4 0 1 150 @('Issues', 'Pull requests') 0
$cmbState = New-Combo $pg4 160 1 110 @('open', 'closed', 'all') 0
$r = New-ButtonRow $pg4 282 0 @('Refresh', 'Open')
$btnIsRefresh = $r[0]; $btnIsOpen = $r[1]
$r = New-ButtonRow $pg4 0 36 @('New issue...', 'New PR...', 'Comment...', 'Close', 'Reopen', 'Merge PR...')
$btnIsNew = $r[0]; $btnIsPr = $r[1]; $btnIsCom = $r[2]; $btnIsClose = $r[3]; $btnIsReopen = $r[4]; $btnIsMerge = $r[5]
$r = New-ButtonRow $pg4 0 72 @('Labels...', 'Assign to me', 'Approve', 'Request changes', 'View diff', 'Checkout PR')
$btnIsLabel = $r[0]; $btnIsAssign = $r[1]; $btnIsApprove = $r[2]; $btnIsChanges = $r[3]; $btnIsDiff = $r[4]; $btnIsCheckout = $r[5]
$tips.SetToolTip($btnIsPr, 'Open a pull request from the project''s current branch into the default branch.')
$tips.SetToolTip($btnIsMerge, 'Merge the selected pull request (you choose squash, merge commit or rebase).')
$lvIssues = New-List $pg4 0 108 800 384 @(@('#', 55), @('Title', 380), @('State', 80), @('Author', 120), @('Labels / branch', 160))

# ================= page 5 : history & branches =================
$pg5 = $pages[5]
$cmbBranch = New-Combo $pg5 0 1 220 @() 0
$r = New-ButtonRow $pg5 232 0 @('Checkout', 'New branch...', 'Merge in', 'Delete branch', 'Tags...')
$btnBrCo = $r[0]; $btnBrNew = $r[1]; $btnBrMerge = $r[2]; $btnBrDel = $r[3]; $btnBrTags = $r[4]
$tips.SetToolTip($btnBrMerge, 'Merge the branch chosen in the box into the branch you are on now.')
$r = New-ButtonRow $pg5 0 36 @('Refresh', 'Status', 'Fetch', 'Pull', 'Push', 'Undo last commit')
$btnHiRefresh = $r[0]; $btnHiStatus = $r[1]; $btnHiFetch = $r[2]; $btnHiPull = $r[3]; $btnHiPush = $r[4]; $btnHiUndo = $r[5]
$tips.SetToolTip($btnHiUndo, 'Takes the last commit back but keeps all your file changes (git reset --soft).')
$r = New-ButtonRow $pg5 0 72 @('Diff...', 'Revert...', 'Cherry-pick...', 'Tag...', 'Stash', 'Pop stash', 'Reset hard...')
$btnHiDiff = $r[0]; $btnHiRevert = $r[1]; $btnHiPick = $r[2]; $btnHiTag = $r[3]; $btnHiStash = $r[4]; $btnHiPop = $r[5]; $btnHiReset = $r[6]
$tips.SetToolTip($btnHiDiff, 'Show what the selected commit changed.')
$tips.SetToolTip($btnHiRevert, 'Add a new commit that undoes the selected one (safe, keeps history).')
$tips.SetToolTip($btnHiPick, 'Copy the selected commit onto the branch you are on.')
$tips.SetToolTip($btnHiStash, 'Put your uncommitted changes aside so the folder is clean. Bring them back with Pop stash.')
$tips.SetToolTip($btnHiReset, 'DANGEROUS: makes the project exactly like the selected commit and throws away later work.')
$lvHist = New-List $pg5 0 108 800 384 @(@('Commit', 80), @('Date', 100), @('Author', 150), @('Message', 450))

# ================= page 6 : gists =================
$pg6 = $pages[6]
$r = New-ButtonRow $pg6 0 0 @('Refresh', 'New gist...', 'Open', 'Clone', 'Description...', 'Delete...')
$btnGsRefresh = $r[0]; $btnGsNew = $r[1]; $btnGsOpen = $r[2]; $btnGsClone = $r[3]; $btnGsDesc = $r[4]; $btnGsDel = $r[5]
$tips.SetToolTip($btnGsNew, 'A gist is a small snippet or note that lives on GitHub - handy for sharing code.')
$lvGists = New-List $pg6 0 40 800 452 @(@('Description', 330), @('Files', 60), @('Visibility', 80), @('Updated', 130), @('Id', 180))

# ================= page 7 : repo settings =================
$pg7 = $pages[7]
$lblSetRepo = New-Label $pg7 '' 0 2 800 22 $false $fontBold
$cmbSec = New-Combo $pg7 0 28 190 @('Secrets', 'Variables', 'Collaborators', 'Website (Pages)', 'Branch protection', 'Webhooks', 'Deploy keys') 0
$btnSet1 = New-Button $pg7 'Refresh' 200 27 90 28 $false
$btnSet2 = New-Button $pg7 'Add...' 298 27 140 28 $false
$btnSet3 = New-Button $pg7 'Delete' 446 27 120 28 $false
$btnSet4 = New-Button $pg7 'Open' 574 27 120 28 $false
$lblSecInfo = New-Label $pg7 '' 0 62 800 36 $true $null
$lvSet = New-List $pg7 0 102 800 390 @(@('Name', 230), @('Value / detail', 330), @('Updated', 140), @('More', 100))

# ================= page 8 : explore =================
$pg8 = $pages[8]
$cmbExp = New-Combo $pg8 0 1 150 @('Repositories', 'Code', 'Notifications') 0
$txtExp = New-Text $pg8 160 1 330 ''
$btnExpGo = New-Button $pg8 'Search' 498 0 90 28 $true
$r = New-ButtonRow $pg8 0 36 @('Open', 'Fork', 'Star', 'Clone', 'Watch', 'Mark all read')
$btnExOpen = $r[0]; $btnExFork = $r[1]; $btnExStar = $r[2]; $btnExClone = $r[3]; $btnExWatch = $r[4]; $btnExRead = $r[5]
$tips.SetToolTip($txtExp, 'Search all of GitHub, for example:  language:python stars:>500 downloader')
$lvExp = New-List $pg8 0 72 800 420 @(@('Name', 250), @('Stars / type', 90), @('Language / reason', 130), @('Description / title', 310))

# ================= page 9 : accounts =================
$pg9 = $pages[9]
$cardAc = New-Card $pg9 'Accounts signed in on this PC' 0 0 800 268
$lvAcc = New-List $cardAc 16 36 768 150 @(@('Account', 260), @('In use', 90), @('Projects using it', 160), @('Permissions', 240))
$r = New-ButtonRow $cardAc 16 196 @('Add account...', 'Switch to', 'Use for this project', 'Sign out', 'Open profile', 'Refresh')
$btnAcAdd = $r[0]; $btnAcSwitch = $r[1]; $btnAcProj = $r[2]; $btnAcOut = $r[3]; $btnAcOpen = $r[4]; $btnAcRefresh = $r[5]
$lblAccHint = New-Label $cardAc 'Keep as many accounts as you like. One is "in use" at a time; each project remembers its own account and GitDock switches to it for you. Migrate account copies everything between two of them.' 16 230 768 34 $true $null
$cardSet = New-Card $pg9 'Setup' 0 276 800 214
$btnInstall = New-Button $cardSet 'Install tools' 16 44 120 28 $false
$btnSign = New-Button $cardSet 'Sign in to GitHub' 144 44 170 28 $false
$btnCheck = New-Button $cardSet 'Check again' 322 44 120 28 $false
$lblSetup = New-Label $cardSet '' 16 84 768 120 $true $null

# ================= page 10 : migrate =================
$pg10 = $pages[10]
$cardM1 = New-Card $pg10 'Move everything from one account to another' 0 0 800 104
$null = New-Label $cardM1 'From' 16 44 40 22 $false $null
$cmbMigFrom = New-Combo $cardM1 60 41 200 @() 0
$null = New-Label $cardM1 'To' 276 44 26 22 $false $null
$cmbMigTo = New-Combo $cardM1 306 41 200 @() 0
$btnMigLoad = New-Button $cardM1 'Load repositories' 518 40 140 28 $true
$btnMigAll = New-Button $cardM1 'All' 666 40 54 28 $false
$btnMigNone = New-Button $cardM1 'None' 726 40 58 28 $false
$lblMigHint = New-Label $cardM1 'Both accounts must be signed in (Accounts page). Nothing is ever deleted from the old account.' 16 74 768 22 $true $null
$lvMig = New-List $pg10 0 112 800 138 @(@('Repository', 290), @('Visibility', 80), @('Fork', 50), @('Size', 80), @('Updated', 150))
$lvMig.CheckBoxes = $true
$cardM2 = New-Card $pg10 'What to copy' 0 258 800 164
$chkMgCode = New-Check $cardM2 'Code, branches, tags, full history' 16 36 250 $true; $chkMgCode.Enabled = $false
$chkMgWiki = New-Check $cardM2 'Wiki' 16 60 250 $true
$chkMgRel = New-Check $cardM2 'Releases and their files' 16 84 250 $true
$chkMgLabels = New-Check $cardM2 'Labels' 16 108 250 $true
$chkMgIssues = New-Check $cardM2 'Issues and comments' 276 36 250 $false
$chkMgPrs = New-Check $cardM2 'Pull requests (as records)' 276 60 250 $false
$chkMgVars = New-Check $cardM2 'Actions variables' 276 84 250 $true
$chkMgCollab = New-Check $cardM2 'Collaborators (sends invites)' 276 108 250 $false
$chkMgPages = New-Check $cardM2 'GitHub Pages setting' 536 36 250 $true
$chkMgStars = New-Check $cardM2 'Stars and following' 536 60 250 $true
$chkMgGists = New-Check $cardM2 'Gists' 536 84 250 $true
$chkMgPriv = New-Check $cardM2 'Make everything private' 536 108 250 $false
$null = New-Label $cardM2 'If it already exists:' 16 138 130 22 $false $null
$cmbMgExists = New-Combo $cardM2 150 134 210 @('Skip it', 'Overwrite it to match') 0
$chkMgForks = New-Check $cardM2 'Include forks' 376 134 130 $true
$chkMgArch = New-Check $cardM2 'Include archived' 510 134 150 $true
$tips.SetToolTip($chkMgIssues, 'Creates each issue again with a note of who wrote it and when. GitHub cannot back-date them. Slow, and it can notify people - @mentions are defused.')
$tips.SetToolTip($chkMgPrs, 'Pull requests cannot be re-created. They are copied as closed issues labelled "migrated-pr", with their comments.')
$tips.SetToolTip($chkMgCollab, 'Sends GitHub invitations to everyone who had direct access.')
$tips.SetToolTip($chkMgPriv, 'Creates every copied repository as private, even if the original was public.')
$btnMigPlan = New-Button $pg10 'Preview plan' 0 432 130 32 $false
$btnMigGo = New-Button $pg10 'Start migration' 138 432 200 32 $true
$btnMigBackup = New-Button $pg10 'Backup to folder...' 346 432 170 32 $false
$btnMigReport = New-Button $pg10 'Open reports' 524 432 130 32 $false
$tips.SetToolTip($btnMigBackup, 'Saves a full mirror copy (all history) of the ticked repositories to a folder on this PC.')

# ================= page 11 : club setup =================
$pg11 = $pages[11]
$cardC1 = New-Card $pg11 'Your club   (a GitHub organization is the club''s shared home)' 0 0 800 108
$null = New-Label $cardC1 'Organization' 16 44 90 22 $false $null
$cmbClubOrg = New-Combo $cardC1 110 41 190 @() 0
$btnClubOrgNew = New-Button $cardC1 'Create new...' 308 40 110 28 $false
$btnClubRefresh = New-Button $cardC1 'Refresh' 426 40 80 28 $false
$lblClubPerm = New-Label $cardC1 '' 514 44 270 22 $true $null
$null = New-Label $cardC1 'Project' 16 76 90 22 $false $null
$cmbClubRepo = New-Combo $cardC1 110 73 190 @() 0
$btnClubRepoNew = New-Button $cardC1 'New project...' 308 72 110 28 $false
$btnClubGrant = New-Button $cardC1 'Grant team permission' 514 72 180 28 $false
$cardC2 = New-Card $pg11 'People and roles' 0 116 800 196
$btnClubInvite = New-Button $cardC2 'Invite person...' 16 34 130 28 $true
$btnClubRole = New-Button $cardC2 'Change role...' 154 34 120 28 $false
$btnClubRemove = New-Button $cardC2 'Remove from club' 282 34 140 28 $false
$lvClub = New-List $cardC2 16 68 768 120 @(@('Person', 220), @('Role', 170), @('Status', 360))
$cardC3 = New-Card $pg11 'Safety rules for the selected project' 0 320 800 104
$chkRuleStg = New-Check $cardC3 'Changes to staging need an approval' 16 32 380 $true
$chkRuleMain = New-Check $cardC3 'Changes to main (production) need an approval' 16 56 380 $true
$chkRuleForce = New-Check $cardC3 'Nobody can force-push or delete these branches' 16 80 380 $true
$chkRuleOwners = New-Check $cardC3 'Only Developers and Leads can approve (not Interns)' 404 32 380 $true
$chkRuleAdmins = New-Check $cardC3 'The rules apply to admins too' 404 56 380 $false
$btnClubApply = New-Button $pg11 'Apply safety rules' 0 432 170 32 $true
$btnClubCheck = New-Button $pg11 'Check current rules' 178 432 170 32 $false
$btnClubOpen = New-Button $pg11 'Open on GitHub' 356 432 150 32 $false
$tips.SetToolTip($cmbClubOrg, 'Your club on GitHub. GitHub calls a club or company account an "organization". You must be signed in as a member of it.')
$tips.SetToolTip($btnClubOrgNew, 'GitHub does not let apps create organizations, so this opens the GitHub page for it in your browser (choose the Free plan). Come back and press Refresh afterwards.')
$tips.SetToolTip($btnClubRefresh, 'Reload the organizations, projects and people from GitHub.')
$tips.SetToolTip($cmbClubRepo, 'The club project (repository) that the roles and safety rules below apply to.')
$tips.SetToolTip($btnClubRepoNew, 'Creates a new project inside the club, with a first file and a staging branch (the safe place where work is collected before it goes live).')
$tips.SetToolTip($btnClubGrant, 'Managing teams and invitations needs one extra GitHub permission for GitDock. A black window opens: follow it once. Only club owners need this.')
$tips.SetToolTip($btnClubInvite, 'Invite someone by GitHub username or email. They get an email and must accept before they can work.')
$tips.SetToolTip($btnClubRole, 'Intern: sends work for review. Developer: also reviews others. Lead: also approves releases. Admin: runs the club.')
$tips.SetToolTip($btnClubRemove, 'Takes the person out of the club (or cancels a waiting invitation). Work they already shared stays.')
$tips.SetToolTip($lvClub, 'Everyone in the club and what they are allowed to do. Grey rows are invitations that have not been accepted yet.')
$tips.SetToolTip($chkRuleStg, 'Nobody can change staging directly. Every change goes through a request that someone else approves first.')
$tips.SetToolTip($chkRuleMain, 'Same for main, the version people actually use (production).')
$tips.SetToolTip($chkRuleForce, 'Force-pushing rewrites history and can destroy other people''s work. Deleting a branch removes it for everyone. Both are blocked.')
$tips.SetToolTip($chkRuleOwners, 'Approvals only count from Developers and Leads, so two Interns cannot approve each other. (Uses a CODEOWNERS file, written for you.)')
$tips.SetToolTip($chkRuleAdmins, 'Off: admins can override the rules in an emergency. On: nobody can skip them, not even you (you then always need a second person).')
$tips.SetToolTip($btnClubApply, 'Creates the three role teams, gives them access to the project, makes sure a staging branch exists, and switches on the rules above. Safe to run again.')
$tips.SetToolTip($btnClubCheck, 'Shows which rules are on right now, without changing anything.')
$tips.SetToolTip($btnClubOpen, 'Opens the project (or the club) on github.com.')

# ================= page 12 : simple flow (phase 2) =================
$pg12 = $pages[12]
$cardF1 = New-Card $pg12 '1   Start a task' 0 0 392 118
$null = New-Label $cardF1 'What are you going to work on?' 16 34 360 20 $true $null
$txtFlowTask = New-Text $cardF1 16 56 360 ''
$btnFlowStart = New-Button $cardF1 'Start a task' 16 84 150 28 $true
$cardF2 = New-Card $pg12 '2   Send for review' 0 126 392 232
$null = New-Label $cardF2 'Short title for your reviewer' 16 34 360 20 $true $null
$txtFlowTitle = New-Text $cardF2 16 56 360 ''
$null = New-Label $cardF2 'What did you change? (optional)' 16 88 360 20 $true $null
$txtFlowBody = New-Text $cardF2 16 110 360 ''
$txtFlowBody.Multiline = $true; $txtFlowBody.Height = S 40; $txtFlowBody.ScrollBars = 'Vertical'; $txtFlowBody.AcceptsReturn = $true
$btnFlowSend = New-Button $cardF2 'Send for review' 16 158 150 30 $true
$btnFlowBundle = New-Button $cardF2 'Save as a file (no internet)' 174 158 202 30 $false
$btnFlowLan = New-Button $cardF2 'Send to a paired PC (no internet)' 16 194 360 30 $false
$tips.SetToolTip($btnFlowLan, 'No internet? Sends your task straight to a PC you paired with on the same network (that PC must have "Accept work from paired PCs" switched on in LAN transfer). The work lands in its Review inbox and still needs a review before it joins the shared version.')
$tips.SetToolTip($btnFlowBundle, 'No internet? Saves your task as one work file that you can hand to a teammate (USB stick, chat, shared folder). They open it with Open a work file. It does not replace the review: nothing joins the shared version before it is approved.')
$cardF3 = New-Card $pg12 '3   Get latest' 0 366 392 96
$null = New-Label $cardF3 'Bring in what your teammates have finished.' 16 32 360 20 $true $null
$btnFlowLatest = New-Button $cardF3 'Get latest' 16 58 150 28 $false
$btnFlowBack = New-Button $cardF3 'Back to the shared version' 174 58 202 28 $false
$cardF4 = New-Card $pg12 'Where you are' 408 0 392 150
$btnFlowRefresh = New-Button $cardF4 'Refresh' 300 6 76 24 $false
$lblFlowProj = New-Label $cardF4 '' 16 36 360 20 $true $null
$lblFlowBranch = New-Label $cardF4 '' 16 58 360 20 $false $null
$lblFlowBase = New-Label $cardF4 '' 16 80 360 20 $true $null
$lblFlowChanges = New-Label $cardF4 '' 16 102 360 20 $true $null
$lblFlowSync = New-Label $cardF4 '' 16 124 360 20 $true $null
$cardF5 = New-Card $pg12 'Your requests waiting for review' 408 158 392 304
$lvFlow = New-List $cardF5 16 36 360 212 @(@('#', 44), @('Title', 170), @('Status', 142))
$btnFlowOpen = New-Button $cardF5 'Open on GitHub' 16 262 140 28 $false
$btnFlowImport = New-Button $cardF5 'Open a work file...' 164 262 200 28 $false
$tips.SetToolTip($btnFlowImport, 'Receives a work file a teammate saved with Save as a file. The work is kept apart from your own project, so nothing changes in your files. Your computer must already know the shared version (click Get latest once while online).')
$tips.SetToolTip($txtFlowTask, 'A few words, for example: fix login screen. GitDock turns it into a safe branch name for you.')
$tips.SetToolTip($btnFlowStart, 'Creates your own copy of the shared version to work in (GitHub calls it a branch). Nothing you do there can break anyone else''s work. Your unsaved changes come along.')
$tips.SetToolTip($txtFlowTitle, 'One line that tells your reviewer what this work is about.')
$tips.SetToolTip($txtFlowBody, 'Anything the reviewer should know. You can leave this empty.')
$tips.SetToolTip($btnFlowSend, 'Saves your changes, sends them to GitHub and opens a review request (GitHub calls it a pull request). A teammate approves it before it joins the shared version.')
$tips.SetToolTip($btnFlowLatest, 'Brings the newest work of your teammates into your project. On your own task it adds the latest shared version to it. Nothing is deleted.')
$tips.SetToolTip($btnFlowBack, 'Switches your project back to the shared version, for example after your work was sent. Send or finish your changes first.')
$tips.SetToolTip($btnFlowRefresh, 'Asks GitHub for news and updates this page.')
$tips.SetToolTip($lvFlow, 'Review requests you opened that are still open, and what the reviewers decided.')
$tips.SetToolTip($btnFlowOpen, 'Opens the selected request (or the list of all requests) on github.com.')
# ================= page 13 : review inbox (phase 3, part A) =================
$pg13 = $pages[13]
$null = New-Label $pg13 'Show' 0 5 40 22 $false $null
$cmbInbox = New-Combo $pg13 44 2 250 @('Asked me to review', 'Open requests from others', 'Work files received (no internet)') 0
$btnInRefresh = New-Button $pg13 'Refresh' 302 1 90 28 $false
$btnInRead = New-Button $pg13 'Read the changes' 400 1 150 28 $true
$btnInOpen = New-Button $pg13 'Open on GitHub' 558 1 140 28 $false
$lvInbox = New-List $pg13 0 40 800 290 @(@('#', 54), @('Title', 330), @('From', 120), @('Branch', 170), @('Opened', 122))
$null = New-Label $pg13 'Read the changes first, then approve, ask for changes or leave a comment. GitHub decides whether an approval counts (for example, you cannot approve your own request).' 0 380 800 40 $true $null
$btnInApprove = New-Button $pg13 'Approve' 0 338 120 30 $true
$btnInChanges = New-Button $pg13 'Request changes' 128 338 150 30 $false
$btnInComment = New-Button $pg13 'Comment' 286 338 120 30 $false
$tips.SetToolTip($btnInApprove, 'Says the changes are good. A request needs the approvals your club rules ask for before it can join the shared version. You cannot approve your own request.')
$tips.SetToolTip($btnInChanges, 'Sends the request back to its author with your note on what to change.')
$tips.SetToolTip($btnInComment, 'Adds a note to the request without approving it or asking for changes.')
$tips.SetToolTip($cmbInbox, 'Asked me to review: requests where GitHub named you as a reviewer. Open requests from others: everything open that someone else wrote.')
$tips.SetToolTip($btnInRefresh, 'Loads the list again from GitHub.')
$btnInPublish = New-Button $pg13 'Send to GitHub for review' 414 338 210 30 $false
$btnInDiscard = New-Button $pg13 'Discard received work' 632 338 168 30 $false
$tips.SetToolTip($btnInPublish, 'For work received as a file: needs the internet. Puts the work on GitHub and opens a normal review request, so it is approved with the same rules as everything else. It never goes straight into the shared version.')
$tips.SetToolTip($btnInDiscard, 'Throws away the selected received work from this computer. Your own files are not touched.')
$tips.SetToolTip($cmbInbox, 'Asked me to review: requests where GitHub named you as a reviewer. Open requests from others: everything open that someone else wrote. Work files received: work a teammate handed you as a file (no internet needed to read it).')
$tips.SetToolTip($btnInRead, 'Shows what the selected request changes, line by line (lines with + were added, lines with - were removed).')
$tips.SetToolTip($btnInOpen, 'Opens the selected request on github.com, where you can approve it or ask for changes.')
$tips.SetToolTip($lvInbox, 'Review requests of the selected project. Click one, then read or open it.')

# ================= page 14 : pipeline board (phase 4, part A) =================
$pg14 = $pages[14]
$pipeNames = @('Working', 'In review', 'Staging', 'Testing', 'Production')
$lblPipeBig = @(); $lblPipeSub = @()
for ($k = 0; $k -lt 5; $k++) {
    $cdP = New-Card $pg14 $pipeNames[$k] (160 * $k) 0 152 176
    $lblPipeBig += (New-Label $cdP '-' 12 40 130 40 $false $fontTitle)
    $lblPipeSub += (New-Label $cdP '' 12 88 130 80 $true $null)
}
$btnPipeRefresh = New-Button $pg14 'Refresh' 0 192 100 30 $true
$btnPipeOpen = New-Button $pg14 'Open on GitHub' 108 192 140 30 $false
$null = New-Label $pg14 'Work moves from left to right: a task is started (Working), sent for review (In review), approved into staging (Staging), checked by the automatic tests (Testing) and finally promoted to the live version (Production). Leads can promote a release, or undo the newest one, with the buttons above.' 0 234 800 60 $true $null
$btnPipePromote = New-Button $pg14 'Promote to production' 256 192 200 30 $false
$tips.SetToolTip($btnPipePromote, 'Leads only. Opens a release request that moves everything on staging to the live version. It still needs the approvals your club rules ask for.')
$btnPipeUndo = New-Button $pg14 'Undo release' 464 192 140 30 $false
$tips.SetToolTip($btnPipeUndo, 'Leads only. Opens a request that reverses the newest release. Nothing is deleted or forced: it is a normal request that still needs approval.')
$tips.SetToolTip($btnPipeRefresh, 'Reads the newest state of the selected project from GitHub.')
$tips.SetToolTip($btnPipeOpen, 'Opens the project on github.com.')

# ================= page 15 : activity (phase 5, part B) =================
$pg15 = $pages[15]
$btnActRefresh = New-Button $pg15 'Refresh' 0 1 100 28 $true
$btnActFolder = New-Button $pg15 'Open folder' 108 1 120 28 $false
$btnActCopy = New-Button $pg15 'Copy' 236 1 90 28 $false
$txtAct = New-Object System.Windows.Forms.TextBox
$txtAct.Multiline = $true; $txtAct.ReadOnly = $true; $txtAct.ScrollBars = 'Both'; $txtAct.WordWrap = $false
$txtAct.Location = Pt 0 40; $txtAct.Size = Sz 800 380
$txtAct.BackColor = (C 12 15 21); $txtAct.ForeColor = $cText; $txtAct.Font = $fontMono; $txtAct.BorderStyle = 'FixedSingle'
$pg15.Controls.Add($txtAct)
$null = New-Label $pg15 'Everything GitDock did on this computer, newest first. It is kept in a file, so it is still here after you close the app.' 0 428 800 40 $true $null
$tips.SetToolTip($btnActRefresh, 'Reads the activity file again.')
$tips.SetToolTip($btnActFolder, 'Opens the folder that holds activity.log and the other GitDock data.')
$tips.SetToolTip($btnActCopy, 'Copies what you see to the clipboard, for example to send to someone who is helping you.')
# ================= page 16 : backups (phase 5, part C) =================
$pg16 = $pages[16]
$btnBkNow = New-Button $pg16 'Back up this project now' 0 1 210 28 $true
$btnBkRefresh = New-Button $pg16 'Refresh' 218 1 90 28 $false
$btnBkFolder = New-Button $pg16 'Open folder' 316 1 120 28 $false
$lvBk = New-List $pg16 0 40 800 280 @(@('Repository', 340), @('Last backup', 160), @('Size (MB)', 100), @('Folder', 180))
$null = New-Label $pg16 'A backup is a full mirror copy of the project from GitHub: every branch, tag and the whole history, kept on this computer. Backing up again only fetches what is new, and branches that were deleted on GitHub stay in the copy. To get a copy back, run: git clone <folder>.git' 0 332 800 70 $true $null
$tips.SetToolTip($btnBkNow, 'Copies the selected project from GitHub to the backup folder (first time) or brings the existing copy up to date.')
$tips.SetToolTip($btnBkRefresh, 'Reads the list of backups again.')
$tips.SetToolTip($btnBkFolder, 'Opens the folder that holds the backups.')
$tips.SetToolTip($lvBk, 'Backups kept on this computer, one folder per project.')
$btnBkAll = New-Button $pg16 'Back up all projects now' 444 1 190 28 $false
$chkBkAuto = New-Check $pg16 'Back up all my projects automatically while GitDock is open' 0 410 520 $false
$null = New-Label $pg16 'every' 0 442 50 22 $false $null
$cmbBkEvery = New-Combo $pg16 50 438 120 @('1 hour', '6 hours', '12 hours', '24 hours') 3
$lblBkNext = New-Label $pg16 '' 180 442 600 22 $true $null
$tips.SetToolTip($btnBkAll, 'Backs up every project in your list that is connected to a GitHub repository.')
$tips.SetToolTip($chkBkAuto, 'While GitDock is open and you are signed in, all your projects are backed up on the schedule below. Nothing runs when GitDock is closed.')
$tips.SetToolTip($cmbBkEvery, 'How often the automatic backup runs.')
# ================= page 17 : LAN transfer (phase 6, part C3) =================
$pg17 = $pages[17]
$cardL1 = New-Card $pg17 'Receive from another PC' 0 0 392 190
$null = New-Label $cardL1 'Show a code here, then type it on the other PC.' 16 32 360 20 $true $null
$btnLanShow = New-Button $cardL1 'Show a pairing code' 16 58 180 28 $true
$btnLanStop = New-Button $cardL1 'Stop' 204 58 90 28 $false
$lblLanCode = New-Label $cardL1 '' 16 94 360 36 $false $fontTitle
$lblLanState = New-Label $cardL1 '' 16 134 360 48 $true $null
$cardL2 = New-Card $pg17 'Pair with another PC' 408 0 392 190
$null = New-Label $cardL2 'Address of the other PC' 16 32 360 20 $true $null
$txtLanAddr = New-Text $cardL2 16 54 360 ''
$null = New-Label $cardL2 'Code shown on the other PC' 16 88 360 20 $true $null
$txtLanCode = New-Text $cardL2 16 110 160 ''
$btnLanPair = New-Button $cardL2 'Pair' 16 146 120 30 $true
$cardL4 = New-Card $pg17 'Accept work from paired PCs' 0 198 800 82
$chkLanAccept = New-Check $cardL4 'Accept work from paired PCs while GitDock is open' 16 34 520 $false
$lblLanAccept = New-Label $cardL4 '' 16 58 768 20 $true $null
$tips.SetToolTip($chkLanAccept, 'While this is on, GitDock listens for work files sent by PCs you paired with. Received work is kept apart from your own branches and shows in the Review inbox under "Work files received"; nothing joins a shared branch without a review. It stops when GitDock is closed. Windows may ask to allow GitDock through the firewall (private networks).')
$cardL3 = New-Card $pg17 'Paired PCs' 0 288 800 174
$lvLan = New-List $cardL3 16 36 768 90 @(@('PC name', 360), @('Paired on', 380))
$btnLanForget = New-Button $cardL3 'Forget' 16 136 110 30 $false
$btnLanRefresh = New-Button $cardL3 'Refresh' 134 136 110 30 $false
$tips.SetToolTip($btnLanShow, 'Shows a 6-digit code for 5 minutes and waits for the other PC. The code is never sent over the network: both PCs only prove to each other that they know it. After 3 wrong tries it stops working.')
$tips.SetToolTip($btnLanStop, 'Stops waiting and makes the code useless.')
$tips.SetToolTip($txtLanAddr, 'The address shown on the other PC under "Receive from another PC", for example 192.168.1.20. Both PCs must be on the same network.')
$tips.SetToolTip($txtLanCode, 'The 6 digits the other PC shows.')
$tips.SetToolTip($btnLanPair, 'Connects to the other PC and pairs the two. Do this once per pair of PCs. Pairing keeps strangers on the network from sending you work; anything you receive still needs a review before it joins the shared version.')
$tips.SetToolTip($lvLan, 'PCs you have paired with. Sending work to them comes next.')
$tips.SetToolTip($btnLanForget, 'Removes the selected PC. You would have to pair again before exchanging work with it.')
# ----- bottom: progress strip + log -----
$stepNames = @('Tools & sign-in', 'Prepare project', 'Commit & push', 'Build on GitHub', 'Download result')
$stepLabels = @()
for ($i = 0; $i -lt $stepNames.Count; $i++) {
    $stepLabels += New-Label $form ($G.pending + '  ' + $stepNames[$i]) (184 + 160 * $i) 584 156 22 $true $null
}
$logBox = New-Object System.Windows.Forms.TextBox
$logBox.Multiline = $true; $logBox.ReadOnly = $true; $logBox.ScrollBars = 'Vertical'
$logBox.Location = Pt 184 610; $logBox.Size = Sz 690 120
$logBox.BackColor = (C 12 15 21); $logBox.ForeColor = $cText; $logBox.Font = $fontMono; $logBox.BorderStyle = 'FixedSingle'
$form.Controls.Add($logBox)
$btnFolder = New-Button $form 'APK folder' 882 610 102 36 $false
$btnAdb = New-Button $form 'Install APK' 882 652 102 36 $false
$btnCopy = New-Button $form 'Copy log' 882 694 102 36 $false
$lblState = New-Label $form 'Ready.' 184 738 800 20 $true $null
$bar = New-Object System.Windows.Forms.ProgressBar
$bar.Style = 'Marquee'; $bar.MarqueeAnimationSpeed = 30
$bar.Location = Pt 184 764; $bar.Size = Sz 800 5
$bar.Visible = $false
$form.Controls.Add($bar)
$btnFolder.Enabled = $false; $btnAdb.Enabled = $false
$tips.SetToolTip($btnFolder, 'Open the folder with the newest build.')
$tips.SetToolTip($btnAdb, 'Install the newest APK on a phone connected by USB.')

# ---------------- helpers ----------------
function Pump { [System.Windows.Forms.Application]::DoEvents() }
# ---------------- phase 5 (part A): activity log kept on disk ----------------
$ActivityFile = Join-Path $AppDir 'activity.log'
function Write-Activity($m) {
    try {
        $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + '  ' + (([string]$m) -replace '\r?\n', ' ')
        $enc = New-Object System.Text.UTF8Encoding($false)
        [IO.File]::AppendAllText($ActivityFile, $line + "`r`n", $enc)
        if ((Get-Item -LiteralPath $ActivityFile).Length -gt 1048576) {
            $keep = @(Get-Content -LiteralPath $ActivityFile -Tail 3000 -Encoding UTF8)
            [IO.File]::WriteAllLines($ActivityFile, $keep, $enc)
        }
    } catch { }
}function Write-Log($m) {
    Write-Activity $m
    $logBox.AppendText(('[' + (Get-Date).ToString('HH:mm:ss') + '] ' + $m + "`r`n"))
    Pump
}
function Set-State($t) { $lblState.Text = $t; Pump }
function Set-Step($i, $state) {
    if ($state -eq 'run') { $script:curStep = $i }
    $col = $cMuted
    if ($state -eq 'run') { $col = $cAccent } elseif ($state -eq 'ok') { $col = $cOk } elseif ($state -eq 'fail') { $col = $cErr }
    $stepLabels[$i].ForeColor = $col
    $stepLabels[$i].Text = $G[$state] + '  ' + $stepNames[$i]
    Pump
}
function Reset-Steps { for ($i = 0; $i -lt $stepNames.Count; $i++) { Set-Step $i 'pending' } }
function Sleep-Pump($sec) {
    $end = (Get-Date).AddSeconds($sec)
    while ((Get-Date) -lt $end) { Start-Sleep -Milliseconds 100; Pump; if ($script:cancel) { throw 'Cancelled' } }
}
function Wait-Proc($p) { while (-not $p.HasExited) { Start-Sleep -Milliseconds 150; Pump } }

function Run-Cmd {
    param([string]$Exe, [string[]]$Arguments, [string]$Cwd, [hashtable]$Env, [int]$TimeoutSec = 0)
    $q = ($Arguments | ForEach-Object { if ($_ -eq '' -or $_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $o = Join-Path $TmpDir ('o_' + [guid]::NewGuid().ToString('N') + '.txt'); $e = $o + '.err'
    if (-not $Cwd) { $Cwd = $TmpDir }
    $saved = @{}
    if ($Env) { foreach ($k in $Env.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process'); [Environment]::SetEnvironmentVariable($k, [string]$Env[$k], 'Process') } }
    try {
        if ($q) {
            $p = Start-Process -FilePath $Exe -ArgumentList $q -WorkingDirectory $Cwd -RedirectStandardOutput $o -RedirectStandardError $e -WindowStyle Hidden -PassThru
        } else {
            $p = Start-Process -FilePath $Exe -WorkingDirectory $Cwd -RedirectStandardOutput $o -RedirectStandardError $e -WindowStyle Hidden -PassThru
        }
    } finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
    }
    $null = $p.Handle
    $t0 = Get-Date; $timedOut = $false
    while (-not $p.HasExited) {
        Start-Sleep -Milliseconds 80; Pump
        if ($script:cancel) { Kill-Tree $p; throw 'Cancelled' }
        if ($TimeoutSec -gt 0 -and ((Get-Date) - $t0).TotalSeconds -gt $TimeoutSec) { Kill-Tree $p; $timedOut = $true; break }
    }
    $p.WaitForExit()
    $out = ''; $err = ''
    if (Test-Path $o) { $tx = Get-Content -LiteralPath $o -Raw -Encoding UTF8 -ErrorAction SilentlyContinue; if ($null -ne $tx) { $out = [string]$tx } }
    if (Test-Path $e) { $tx = Get-Content -LiteralPath $e -Raw -Encoding UTF8 -ErrorAction SilentlyContinue; if ($null -ne $tx) { $err = [string]$tx } }
    Remove-Item -LiteralPath $o, $e -Force -ErrorAction SilentlyContinue
    if ($timedOut) { return [pscustomobject]@{ Code = -1; Out = $out; Err = ('Timed out after ' + $TimeoutSec + ' seconds (stopped). ' + $err) } }
    return [pscustomobject]@{ Code = $p.ExitCode; Out = $out; Err = $err }
}
function Kill-Tree($p) {
    try { $null = & taskkill.exe /PID $p.Id /T /F 2>&1 } catch { }
    try { if (-not $p.HasExited) { $p.Kill() } } catch { }
}
function Must($r, $what) {
    if ($r.Code -ne 0) { throw ($what + ' failed: ' + (($r.Err + ' ' + $r.Out).Trim())) }
}
function Parse-Json($r, $what) {
    Must $r $what
    $t = $r.Out.Trim()
    if (-not $t) { return @() }
    $o = $t | ConvertFrom-Json
    if ($o -is [array]) { return $o }
    return @($o)
}
function Fmt-Date($v) {
    try { return ([datetime]$v).ToString('yyyy-MM-dd HH:mm') } catch { return [string]$v }
}
function Confirm-Box($msg, $title) {
    return ([System.Windows.Forms.MessageBox]::Show($msg, $title, 'YesNo', 'Warning') -eq 'Yes')
}
function Ask-Input($title, $prompt, $default, $multi) {
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $title; $f.StartPosition = 'CenterParent'; $f.FormBorderStyle = 'FixedDialog'
    $f.MaximizeBox = $false; $f.MinimizeBox = $false; $f.ShowInTaskbar = $false
    $f.AutoScaleMode = 'None'; $f.BackColor = $cBg; $f.ForeColor = $cText; $f.Font = $fontBase
    $by = 98; if ($multi) { $by = 196 }
    $f.ClientSize = Sz 480 ($by + 48)
    $null = New-Label $f $prompt 16 12 448 40 $false $null
    $t = New-Text $f 16 56 448 $default
    if ($multi) { $t.Multiline = $true; $t.Height = S 126; $t.ScrollBars = 'Vertical'; $t.AcceptsReturn = $true }
    $ok = New-Button $f 'OK' 284 $by 86 30 $true
    $cn = New-Button $f 'Cancel' 378 $by 86 30 $false
    $ok.DialogResult = 'OK'; $cn.DialogResult = 'Cancel'
    if (-not $multi) { $f.AcceptButton = $ok }
    $f.CancelButton = $cn
    $res = $f.ShowDialog($form)
    $val = $t.Text
    $f.Dispose()
    if ($res -eq 'OK') { return $val }
    return $null
}
function Safe-Name($s) {
    $n = ([string]$s -replace '[^A-Za-z0-9._-]+', '-').Trim('-', '.')
    if (-not $n) { $n = 'project' }
    return $n
}
function Write-File($path, $text) {
    New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
    [System.IO.File]::WriteAllText($path, $text.Replace("`r`n", "`n"), (New-Object System.Text.UTF8Encoding $false))
}

# one-at-a-time wrapper for the small GitHub / git actions
function Invoke-Safe([scriptblock]$sb) {
    if ($script:busy) { Write-Log 'Please wait - another task is still running.'; return }
    $script:busy = $true; $script:cancel = $false
    $bar.Visible = $true
    try { & $sb }
    catch {
        $m = $_.Exception.Message
        if ($m -eq 'Cancelled') { Write-Log 'Cancelled.'; Set-State 'Cancelled.' }
        else { Write-Log ('ERROR: ' + $m); Set-State 'Something went wrong. See the log.' }
    }
    finally { $script:busy = $false; $bar.Visible = $false }
}

# ---------------- tools & sign-in ----------------
function Find-Tool($name, $extra) {
    $c = Get-Command $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($c) { return $c.Source }
    foreach ($p in $extra) { if ($p -and (Test-Path $p)) { return $p } }
    return $null
}
function Detect-Tools {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    $script:Git = Find-Tool 'git' @("$env:ProgramFiles\Git\cmd\git.exe", "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe")
    $script:Gh  = Find-Tool 'gh'  @("$env:ProgramFiles\GitHub CLI\gh.exe", "$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe")
    $script:Adb = Find-Tool 'adb' @("$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe", 'C:\platform-tools\adb.exe')
    $kt = @()
    if ($env:JAVA_HOME) { $kt += (Join-Path $env:JAVA_HOME 'bin\keytool.exe') }
    foreach ($g in @("$env:ProgramFiles\Android\Android Studio\jbr\bin\keytool.exe", "$env:ProgramFiles\Eclipse Adoptium\*\bin\keytool.exe", "$env:ProgramFiles\Java\*\bin\keytool.exe", "$env:ProgramFiles\Microsoft\jdk-*\bin\keytool.exe")) {
        $kt += @(Get-ChildItem -Path $g -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    }
    $script:Keytool = Find-Tool 'keytool' $kt
}
function Get-ScopesFor($statusText, $login) {
    # `gh auth status` prints one block per signed-in account ("Logged in to github.com account NAME" ... "Token scopes: ...").
    # Return the scopes of the block of $login. Old single-account output has one block: use it. Unknown: ''.
    $cur = ''; $found = @{}; $first = ''
    foreach ($l in (([string]$statusText) -split "`r?`n")) {
        if ($l -match '[Ll]og(?:ged)? in to \S+ (?:account|as)\s+(\S+)') { $cur = $Matches[1]; continue }
        if ($l -match 'Token scopes:\s*(.+?)\s*$') {
            if (-not $first) { $first = $Matches[1] }
            if ($cur -and -not $found.ContainsKey($cur)) { $found[$cur] = $Matches[1] }
        }
    }
    if ($login -and $found.ContainsKey([string]$login)) { return [string]$found[[string]$login] }
    if ($found.Count -le 1 -and $first) { return $first }
    return ''
}
function Get-Auth {
    $script:AuthNote = ''
    if (-not $script:Gh) { return $null }
    # asking GitHub who we are is the most reliable "am I signed in" test
    $u = Run-Cmd $script:Gh @('api', 'user', '--hostname', 'github.com', '--jq', '.login')
    $login = $u.Out.Trim()
    if ($u.Code -ne 0 -or -not $login) {
        $script:AuthNote = (($u.Err + ' ' + $u.Out).Trim()); if (-not $script:AuthNote) { $script:AuthNote = ('gh exited with code ' + $u.Code) }
        return $null
    }
    $id = Run-Cmd $script:Gh @('api', 'user', '--hostname', 'github.com', '--jq', '.id')
    $st = Run-Cmd $script:Gh @('auth', 'status', '--hostname', 'github.com')
    $txt = $st.Out + ' ' + $st.Err
    $hasWf = $true
    $scopesText = ''
    if ($txt -match 'Token scopes') { $scopesText = Get-ScopesFor $txt $login; if ($scopesText) { $hasWf = ($scopesText -match 'workflow') } }
    $missing = @(Missing-Scopes $scopesText)
    return [pscustomobject]@{ Login = $login; Id = $id.Out.Trim(); HasWorkflow = $hasWf; Scopes = $scopesText; Missing = $missing }
}
function Update-Status {
    Detect-Tools
    $script:Auth = Get-Auth
    $script:lastCheck = Get-Date
    if (-not $script:Auth -and $script:Gh -and $script:AuthNote -and $script:AuthNote -ne $script:AuthNoteLogged) {
        Write-Log ('GitHub sign-in check: ' + $script:AuthNote); $script:AuthNoteLogged = $script:AuthNote
    }
    $tick = [string][char]0x2713; $cross = [string][char]0x2717
    $g1 = $cross; if ($script:Git) { $g1 = $tick }
    $g2 = $cross; if ($script:Gh) { $g2 = $tick }
    $who = 'not signed in'
    if ($script:Auth) { $who = 'signed in as ' + $script:Auth.Login; if ($script:Auth.Missing.Count -gt 0) { $who += '  (some permissions missing - see Accounts)' } }
    $lblTools.Text = "Git $g1     GitHub CLI $g2     $who"
    $btnInstall.Enabled = ((-not $script:Git) -or (-not $script:Gh))
    if (-not $script:Auth) { $btnSign.Text = 'Sign in to GitHub' }
    elseif ($script:Auth.Missing.Count -gt 0) { $btnSign.Text = 'Grant permissions' }
    else { $btnSign.Text = 'Sign in again' }
    $btnSign.Enabled = [bool]$script:Gh
    $btnAdb.Visible = [bool]$script:Adb
    Update-Chip
    if ($script:page -eq 9 -or $script:page -eq 10) { Refresh-Accounts }
}
function Install-Tools {
    $w = Get-Command winget -ErrorAction SilentlyContinue
    if (-not $w) {
        [System.Windows.Forms.MessageBox]::Show("Windows Package Manager (winget) was not found.`n`nPlease install Git (git-scm.com) and GitHub CLI (cli.github.com) manually, then reopen this tool.", 'GitDock') | Out-Null
        return
    }
    foreach ($pair in @(@('Git.Git', 'Git', $script:Git), @('GitHub.cli', 'GitHub CLI', $script:Gh))) {
        if ($pair[2]) { continue }
        Write-Log ('Installing ' + $pair[1] + ' (a Windows permission prompt may appear)...')
        $p = Start-Process winget -ArgumentList @('install', '--id', $pair[0], '-e', '--source', 'winget', '--accept-package-agreements', '--accept-source-agreements') -PassThru
        Wait-Proc $p
    }
    Update-Status
    Write-Log 'Tool check finished.'
}
function Run-GhWindow([string]$ghArgs) {
    # cmd /c ... & pause  => the window stays open until you press a key, so you can read any error
    $inner = '"' + $script:Gh + '" ' + $ghArgs + ' & echo. & echo Press any key to close this window... & pause >nul'
    $script:signing = $true
    try {
        $p = Start-Process cmd.exe -ArgumentList ('/c "' + $inner + '"') -PassThru
        $null = $p.Handle
        Wait-Proc $p
    } finally { $script:signing = $false }
}
function Sign-In {
    if (-not $script:Gh) { return }
    Write-Log 'A black window will open. Press Enter in it, copy the code into the browser page, approve, and WAIT until it says "Logged in as ...". Then press any key to close it.'
    if ($script:Auth -and $script:Auth.Missing.Count -gt 0) {
        Run-GhWindow ('auth refresh --hostname github.com --scopes ' + $script:ReqScopes)
    } else {
        Run-GhWindow ('auth login --hostname github.com --git-protocol https --web --scopes "' + $script:ReqScopes + '"')
    }
    Write-Log 'Sign-in window closed.'
    Update-Status
    if ($script:Auth) { Write-Log ('Signed in as ' + $script:Auth.Login + '.') } else { Write-Log 'Still not signed in - see the message above, then try again.' }
}
function Need-Auth {
    if (-not $script:Gh -or -not $script:Git) { Detect-Tools }
    if (-not $script:Gh) { throw 'GitHub CLI is not installed. Click "Install tools".' }
    if (-not $script:Auth) { $script:Auth = Get-Auth }
    if (-not $script:Auth) { throw 'Please click "Sign in to GitHub" first.' }
}

# ---------------- logo / icon ----------------
function Read-Img($path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $ms = New-Object System.IO.MemoryStream(, $bytes)
    return [System.Drawing.Image]::FromStream($ms)
}
function Show-Preview($path) {
    if ($pic.Image) { $pic.Image.Dispose(); $pic.Image = $null }
    if (-not $path -or -not (Test-Path -LiteralPath $path)) { return }
    try { $pic.Image = Read-Img $path }
    catch { Write-Log ("Can't read that image (" + $_.Exception.Message + '). Use PNG, JPG, BMP, GIF, TIFF or ICO; convert WebP/SVG first.') }
}
function Write-Icon($src, $dst, $px, $crop) {
    $img = Read-Img $src
    $bmp = New-Object System.Drawing.Bitmap $px, $px
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
        $g.Clear([System.Drawing.Color]::Transparent)
        $sx = $px / [double]$img.Width; $sy = $px / [double]$img.Height
        if ($crop) { $k = [Math]::Max($sx, $sy) } else { $k = [Math]::Min($sx, $sy) }
        $w = [int][Math]::Round($img.Width * $k); $h = [int][Math]::Round($img.Height * $k)
        $g.DrawImage($img, [int][Math]::Round(($px - $w) / 2), [int][Math]::Round(($px - $h) / 2), $w, $h)
        New-Item -ItemType Directory -Force -Path (Split-Path $dst) | Out-Null
        $bmp.Save($dst, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $g.Dispose(); $bmp.Dispose(); $img.Dispose() }
}

# ---------------- projects ----------------
function New-Proj($name) {
    return [pscustomobject][ordered]@{
        name = $name; source = ''; repo = ''; private = $true; msg = ''
        appName = ''; logo = ''; crop = $false; pre = ''
        type = 0; wf = 'build.yml'; java = '17'; gradle = '8.9'; task = 'assembleDebug'; release = $true
        upload = $true; build = $true; pull = $true; open = $true
        starter = $true; account = ''
    }
}
function Fix-Proj($o) {
    $d = New-Proj ''
    foreach ($pr in $d.PSObject.Properties) {
        if (-not ($o.PSObject.Properties.Name -contains $pr.Name)) { $o | Add-Member -NotePropertyName $pr.Name -NotePropertyValue $pr.Value }
    }
    return $o
}
function Import-Old {
    try {
        $s = Get-Content -LiteralPath $OldSettings -Raw -Encoding UTF8 | ConvertFrom-Json
        $p = New-Proj 'Pendrive Sync'
        if ($s.zip) { $p.source = [string]$s.zip }
        if ($s.repo) { $p.repo = [string]$s.repo } else { $p.repo = 'pendrive-sync' }
        if ($s.name) { $p.appName = [string]$s.name }
        if ($s.logo) { $p.logo = [string]$s.logo }
        if ($null -ne $s.crop) { $p.crop = [bool]$s.crop }
        if ($null -ne $s.private) { $p.private = [bool]$s.private }
        $p.type = 1
        [void]$script:projects.Add($p); $script:cur = $p
        $script:importNote = 'Imported your Pendrive Sync project from the old builder.'
    } catch { }
}
function Load-Projects {
    if (Test-Path -LiteralPath $SettingsFile) {
        try {
            $s = Get-Content -LiteralPath $SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($o in @($s.projects)) { if ($o) { [void]$script:projects.Add((Fix-Proj $o)) } }
            foreach ($p in $script:projects) { if ($p.name -eq $s.current) { $script:cur = $p } }
        } catch { }
    }
    if ($script:projects.Count -eq 0 -and (Test-Path -LiteralPath $OldSettings)) { Import-Old }
}
function Save-FormToProject {
    $p = $script:cur
    if (-not $p) { return }
    $p.source = $txtSource.Text.Trim(); $p.repo = $txtRepo.Text.Trim(); $p.private = $chkPrivate.Checked; $p.msg = $txtMsg.Text
    $p.pre = $txtPre.Text.Trim(); $p.appName = $txtName.Text.Trim(); $p.logo = $txtLogo.Text.Trim(); $p.crop = $chkCrop.Checked
    $p.type = $cmbType.SelectedIndex; $p.wf = $txtWf.Text.Trim(); $p.release = $chkRelease.Checked
    $p.java = $txtJava.Text.Trim(); $p.gradle = $txtGradle.Text.Trim(); $p.task = $txtTask.Text.Trim()
    $p.upload = $chkUpload.Checked; $p.build = $chkBuild.Checked; $p.pull = $chkPull.Checked; $p.open = $chkOpen.Checked
    $p.starter = $chkStarter.Checked
}
function Save-Projects {
    Save-FormToProject
    $cn = ''; if ($script:cur) { $cn = $script:cur.name }
    $o = [ordered]@{ current = $cn; projects = @($script:projects.ToArray()) }
    ($o | ConvertTo-Json -Depth 6) | Set-Content -LiteralPath $SettingsFile -Encoding UTF8
}
function Apply-TypeState {
    $t = $cmbType.SelectedIndex
    $txtWf.Enabled = ($t -ne 0); $chkBuild.Enabled = ($t -ne 0)
    $txtJava.Enabled = ($t -eq 1); $txtGradle.Enabled = ($t -eq 1); $txtTask.Enabled = ($t -eq 1); $chkRelease.Enabled = ($t -eq 1)
}
function Load-ProjectToForm {
    $p = $script:cur
    if (-not $p) { $p = New-Proj '' }
    $script:suspend = $true
    $txtSource.Text = [string]$p.source; $txtRepo.Text = [string]$p.repo; $chkPrivate.Checked = [bool]$p.private; $txtMsg.Text = [string]$p.msg
    $txtPre.Text = [string]$p.pre; $txtName.Text = [string]$p.appName; $txtLogo.Text = [string]$p.logo; $chkCrop.Checked = [bool]$p.crop
    $ti = [int]$p.type; if ($ti -lt 0 -or $ti -gt 2) { $ti = 0 }
    $cmbType.SelectedIndex = $ti
    $txtWf.Text = [string]$p.wf; $chkRelease.Checked = [bool]$p.release
    $txtJava.Text = [string]$p.java; $txtGradle.Text = [string]$p.gradle; $txtTask.Text = [string]$p.task
    $chkUpload.Checked = [bool]$p.upload; $chkBuild.Checked = [bool]$p.build; $chkPull.Checked = [bool]$p.pull; $chkOpen.Checked = [bool]$p.open
    $chkStarter.Checked = [bool]$p.starter
    $script:suspend = $false
    Apply-TypeState
    Show-Preview $txtLogo.Text.Trim()
    Refresh-Branch
}
function Refresh-ProjCombo {
    $script:suspend = $true
    $cmbProj.Items.Clear()
    foreach ($p in $script:projects) { [void]$cmbProj.Items.Add($p.name) }
    $i = -1
    if ($script:cur) { $i = $script:projects.IndexOf($script:cur) }
    if ($i -lt 0 -and $cmbProj.Items.Count -gt 0) { $i = 0; $script:cur = $script:projects[0] }
    if ($i -ge 0) { $cmbProj.SelectedIndex = $i } else { $script:cur = $null }
    $script:suspend = $false
    Load-ProjectToForm
    $script:loaded = @{}
}
function Unique-Name($n) {
    $name = $n; $k = 2
    while (@($script:projects | Where-Object { $_.name -eq $name }).Count -gt 0) { $name = "$n ($k)"; $k++ }
    return $name
}
function Zip-HasAndroid($zip) {
    try {
        $z = [System.IO.Compression.ZipFile]::OpenRead($zip)
        try {
            foreach ($en in $z.Entries) { if ($en.FullName -match '(^|/)settings\.gradle(\.kts)?$') { return $true } }
        } finally { $z.Dispose() }
    } catch { }
    return $false
}
function Init-FromSource($p) {
    $src = [string]$p.source
    if (-not $src -or -not (Test-Path -LiteralPath $src)) { return }
    $isZip = ($src -match '\.zip$')
    $android = $false
    if ($isZip) { $android = Zip-HasAndroid $src }
    else {
        $android = [bool](Get-ChildItem -LiteralPath $src -Filter 'settings.gradle*' -File -ErrorAction SilentlyContinue | Select-Object -First 1)
        if (-not $p.repo -and $script:Git) { $o = Get-OriginFull $src; if ($o) { $p.repo = $o } }
    }
    if (-not $p.repo) {
        if ($isZip) { $leaf = [System.IO.Path]::GetFileNameWithoutExtension($src) } else { $leaf = Split-Path $src -Leaf }
        $clean = ($leaf -replace '[\s_\-\(]*\d+[\s_\-\)]*$', '')
        if (-not $clean) { $clean = $leaf }
        $p.repo = Safe-Name $clean
    }
    $wfs = @()
    if ($isZip) { $wfs = @(Zip-Workflows $src) } else { $wfs = @(Find-Workflows $src) }
    if ($wfs.Count -gt 0 -and ($wfs -notcontains [string]$p.wf)) { $p.wf = Best-Workflow $wfs }
    if ([int]$p.type -eq 0) {
        if ($android) { $p.type = 1 }
        elseif ($wfs.Count -gt 0) { $p.type = 2 }
    }
}
function Get-RepoDir($p) {
    $src = [string]$p.source
    if ($src -match '\.zip$') {
        $n = (([string]$p.repo) -split '/')[-1]
        if (-not $n) { $n = 'project' }
        return (Join-Path $WorkDir $n)
    }
    return $src
}
function Get-OriginFull($dir) {
    if (-not $script:Git -or -not $dir -or -not (Test-Path -LiteralPath (Join-Path $dir '.git'))) { return $null }
    $r = Run-Cmd $script:Git @('remote', 'get-url', 'origin') $dir
    if ($r.Code -ne 0) { return $null }
    if ($r.Out.Trim() -match 'github\.com[:/]+([^/\s]+)/([^/\s]+?)(\.git)?$') { return ($Matches[1] + '/' + $Matches[2]) }
    return $null
}
function Get-Branch($dir) {
    $b = (Run-Cmd $script:Git @('branch', '--show-current') $dir).Out.Trim()
    if (-not $b) { $b = 'main' }
    return $b
}
function Refresh-Branch {
    $lblBranch.Text = ''
    $p = $script:cur
    if (-not $p -or -not $p.source) { return }
    if (([string]$p.source) -match '\.zip$') { $lblBranch.Text = 'branch: main'; return }
    if (-not $script:Git) { return }
    if (Test-Path -LiteralPath (Join-Path $p.source '.git')) {
        $b = (Run-Cmd $script:Git @('branch', '--show-current') $p.source).Out.Trim()
        if ($b) { $lblBranch.Text = 'branch: ' + $b } else { $lblBranch.Text = 'branch: (none yet)' }
    } else { $lblBranch.Text = 'new repository' }
}
function Resolve-Full($p) {
    $o = Get-OriginFull (Get-RepoDir $p)
    if ($o) { return $o }
    $r = [string]$p.repo
    if (-not $r) { throw 'Fill in the Repository name first.' }
    if ($r -notmatch '/') { $r = $script:Auth.Login + '/' + $r }
    return $r
}
function Need-Repo {
    if (-not $script:cur) { throw 'Add a project first.' }
    Save-FormToProject
    Need-Auth
    return (Resolve-Full $script:cur)
}
function Need-Dir {
    if (-not $script:cur) { throw 'Add a project first.' }
    Save-FormToProject
    if (-not $script:Git) { Detect-Tools }
    if (-not $script:Git) { throw 'Git is not installed. Click "Install tools".' }
    $dir = Get-RepoDir $script:cur
    if (-not $dir -or -not (Test-Path -LiteralPath (Join-Path $dir '.git'))) { throw 'This project has no git history yet. Run Commit & Build once first.' }
    return $dir
}

# ---------------- project preparation ----------------
function Mirror-Zip($zip, $dest) {
    $x = Join-Path $TmpDir 'extract'
    if (Test-Path $x) { Remove-Item $x -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $x | Out-Null
    Write-Log 'Extracting ZIP...'
    Expand-Archive -LiteralPath $zip -DestinationPath $x -Force
    $root = $x
    while ($true) {
        $kids = @(Get-ChildItem -LiteralPath $root -Force | Where-Object { $_.Name -ne '__MACOSX' })
        if ($kids.Count -eq 1 -and $kids[0].PSIsContainer -and @('app', 'src', 'lib', 'docs') -notcontains $kids[0].Name) { $root = $kids[0].FullName } else { break }
    }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    # keep an existing signing key so new APKs always install as UPDATES
    $keep = @{}
    foreach ($rel in @('debug.keystore', 'app\debug.keystore')) {
        $f = Join-Path $dest $rel
        if (Test-Path -LiteralPath $f) {
            $b = Join-Path $TmpDir ('keep_' + ($rel -replace '\\', '_'))
            Copy-Item -LiteralPath $f -Destination $b -Force
            $keep[$rel] = $b
        }
    }
    Write-Log 'Copying project into the working folder...'
    $r = Run-Cmd 'robocopy.exe' @($root, $dest, '/MIR', '/XD', '.git', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/R:1', '/W:1')
    if ($r.Code -ge 8) { throw ('Copy failed: ' + $r.Out + $r.Err) }
    foreach ($rel in $keep.Keys) {
        $f = Join-Path $dest $rel
        if ((Test-Path -LiteralPath $f) -and ((Get-FileHash -LiteralPath $f).Hash -ne (Get-FileHash -LiteralPath $keep[$rel]).Hash)) {
            Write-Log ('Keeping your existing signing key (' + $rel + ') so updates keep installing over the old app.')
        }
        New-Item -ItemType Directory -Force -Path (Split-Path $f) | Out-Null
        Copy-Item -LiteralPath $keep[$rel] -Destination $f -Force
    }
}
function Find-AndroidApp($root) {
    foreach ($f in (Get-ChildItem -LiteralPath $root -Recurse -Filter 'AndroidManifest.xml' -File -ErrorAction SilentlyContinue)) {
        if ($f.FullName -match '[\\/](build|\.gradle)[\\/]') { continue }
        if ($f.FullName -notmatch '[\\/]src[\\/]main[\\/]AndroidManifest\.xml$') { continue }
        $mod = $f.Directory.Parent.Parent.FullName
        foreach ($g in @('build.gradle.kts', 'build.gradle')) {
            $gp = Join-Path $mod $g
            if ((Test-Path -LiteralPath $gp) -and ([System.IO.File]::ReadAllText($gp) -match 'com\.android\.application')) { return $f.Directory.FullName }
        }
    }
    return $null
}
function Apply-Android($dir, $name, $logo, $crop) {
    if (-not $name -and -not $logo) { return }
    $main = Find-AndroidApp $dir
    if (-not $main) { Write-Log 'No Android app module found - app name / logo skipped.'; return }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    if ($name) {
        $esc = $name.Replace('\', '\\').Replace("'", "\'").Replace('"', '\"').Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
        $entry = '<string name="app_name">' + $esc + '</string>'
        $sp = Join-Path $main 'res\values\strings.xml'
        if (Test-Path -LiteralPath $sp) {
            $txt = [System.IO.File]::ReadAllText($sp)
            if ($txt -match '<string\s+name="app_name"[^>]*>') {
                $txt = [regex]::Replace($txt, '<string\s+name="app_name"[^>]*>.*?</string>', $entry.Replace('$', '$$'), 'Singleline')
            } elseif ($txt -match '</resources>') {
                $txt = $txt.Replace('</resources>', ('    ' + $entry + "`n</resources>"))
            } else {
                $txt = "<resources>`n    " + $entry + "`n</resources>`n"
            }
            [System.IO.File]::WriteAllText($sp, $txt, $utf8)
        } else {
            New-Item -ItemType Directory -Force -Path (Split-Path $sp) | Out-Null
            [System.IO.File]::WriteAllText($sp, ("<resources>`n    " + $entry + "`n</resources>`n"), $utf8)
        }
        Write-Log ('App name set to: ' + $name)
        $mf = Join-Path $main 'AndroidManifest.xml'
        if ([System.IO.File]::ReadAllText($mf) -notmatch 'android:label="@string/app_name"') { Write-Log 'Note: the manifest does not use @string/app_name as its label, so the visible name may not change.' }
    }
    if ($logo) {
        $res = Join-Path $main 'res'
        $dens = @{ 'mipmap-mdpi' = 48; 'mipmap-hdpi' = 72; 'mipmap-xhdpi' = 96; 'mipmap-xxhdpi' = 144; 'mipmap-xxxhdpi' = 192 }
        $done = 0
        foreach ($k in $dens.Keys) {
            $d = Join-Path $res $k
            if (-not (Test-Path -LiteralPath $d)) { continue }
            foreach ($nm in @('ic_launcher', 'ic_launcher_round')) {
                $has = (Test-Path -LiteralPath (Join-Path $d ($nm + '.png'))) -or (Test-Path -LiteralPath (Join-Path $d ($nm + '.webp')))
                if (-not $has) { continue }
                Remove-Item -LiteralPath (Join-Path $d ($nm + '.webp')) -Force -ErrorAction SilentlyContinue
                Write-Icon $logo (Join-Path $d ($nm + '.png')) $dens[$k] $crop
                $done++
            }
        }
        if ($done -eq 0) { Write-Icon $logo (Join-Path $res 'mipmap-xxxhdpi\ic_launcher.png') 192 $crop }
        Write-Log 'Logo applied to the app icon.'
        if (Test-Path -LiteralPath (Join-Path $res 'mipmap-anydpi-v26\ic_launcher.xml')) { Write-Log 'Note: this app also has an adaptive icon (mipmap-anydpi-v26) which Android prefers over the PNG icon.' }
    }
}
function Run-Pre($cmd, $dir) {
    if (-not $cmd) { return }
    Write-Log ('Running: ' + $cmd)
    $bat = Join-Path $TmpDir 'precommit.cmd'
    [System.IO.File]::WriteAllText($bat, ("@echo off`r`n" + $cmd + "`r`n"), [System.Text.Encoding]::Default)
    $r = Run-Cmd 'cmd.exe' @('/c', $bat) $dir
    foreach ($l in (($r.Out + "`n" + $r.Err) -split "`n" | Where-Object { $_.Trim() } | Select-Object -First 15)) { Write-Log ('   ' + $l.Trim()) }
    Must $r 'Your command'
}
function Ensure-GitIgnore($dir) {
    $gi = Join-Path $dir '.gitignore'
    if (Test-Path -LiteralPath $gi) { return }
    $lines = @('.DS_Store', 'Thumbs.db', 'desktop.ini', '*.log', '.env')
    $kind = 'general'
    $hasCpp = (Test-Path -LiteralPath (Join-Path $dir 'CMakeLists.txt')) -or (Test-Path -LiteralPath (Join-Path $dir 'Makefile')) -or [bool](Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in @('.c', '.cpp', '.cc', '.h', '.hpp') } | Select-Object -First 1)
    $hasPy = (Test-Path -LiteralPath (Join-Path $dir 'requirements.txt')) -or [bool](Get-ChildItem -LiteralPath $dir -Filter '*.py' -File -ErrorAction SilentlyContinue | Select-Object -First 1)
    if (Get-ChildItem -LiteralPath $dir -Filter 'settings.gradle*' -File -ErrorAction SilentlyContinue) {
        $kind = 'Android / Gradle'
        $lines += @('.gradle/', 'build/', 'local.properties', '.idea/', '*.iml', 'captures/', '.externalNativeBuild/', '.cxx/', '*.apk', '*.aab')
    } elseif (Test-Path -LiteralPath (Join-Path $dir 'package.json')) {
        $kind = 'Node'
        $lines += @('node_modules/', 'dist/', '.next/', 'coverage/', 'npm-debug.log*')
    } elseif ($hasCpp) {
        $kind = 'C / C++'
        $lines += @('build/', 'out/', 'cmake-build-*/', '*.o', '*.obj', '*.a', '*.lib', '*.so', '*.dll', '*.exe', '*.pdb', '*.ilk', '*.out', '.vs/', '.vscode/')
    } elseif ($hasPy) {
        $kind = 'Python'
        $lines += @('__pycache__/', '*.pyc', '.venv/', 'venv/', '*.egg-info/', 'dist/')
    }
    Write-File $gi (($lines -join "`n") + "`n")
    Write-Log ('No .gitignore found - created a ' + $kind + ' one.')
}
function Ensure-Workflow($p, $dir) {
    $wf = [string]$p.wf; if (-not $wf) { $wf = 'build.yml' }
    $path = Join-Path $dir ('.github\workflows\' + $wf)
    if (Test-Path -LiteralPath $path) { return }
    $java = [string]$p.java; if ($java -notmatch '^\d+$') { $java = '17' }
    $gv = [string]$p.gradle; if ($gv -notmatch '^[\d.]+$') { $gv = '8.9' }
    $task = [string]$p.task; if ($task -notmatch '^[\w:.-]+$') { $task = 'assembleDebug' }
    $wrapper = Test-Path -LiteralPath (Join-Path $dir 'gradlew')
    $art = ((([string]$p.repo) -split '/')[-1]) + '-apk'
    $L = New-Object System.Collections.Generic.List[string]
    $L.Add('name: Build APK')
    $L.Add('on:')
    $L.Add('  push:')
    $L.Add("    branches: ['**']")
    $L.Add('  workflow_dispatch:')
    $L.Add('')
    $L.Add('permissions:')
    $L.Add('  contents: write')
    $L.Add('')
    $L.Add('jobs:')
    $L.Add('  build:')
    $L.Add('    runs-on: ubuntu-latest')
    $L.Add('    steps:')
    $L.Add('      - uses: actions/checkout@v4')
    $L.Add('')
    $L.Add('      - uses: actions/setup-java@v4')
    $L.Add('        with:')
    $L.Add('          distribution: temurin')
    $L.Add("          java-version: '$java'")
    $L.Add('')
    $L.Add('      - uses: gradle/actions/setup-gradle@v4')
    if (-not $wrapper) { $L.Add('        with:'); $L.Add("          gradle-version: '$gv'") }
    $L.Add('')
    $L.Add('      - name: Use the committed debug key (if there is one)')
    $L.Add('        run: |')
    $L.Add('          for f in debug.keystore app/debug.keystore; do')
    $L.Add('            if [ -f "$f" ]; then')
    $L.Add('              mkdir -p ~/.android')
    $L.Add('              cp "$f" ~/.android/debug.keystore')
    $L.Add('              echo "Using $f"')
    $L.Add('              break')
    $L.Add('            fi')
    $L.Add('          done')
    $L.Add('')
    $L.Add('      - name: Build')
    if ($wrapper) { $L.Add("        run: chmod +x gradlew && ./gradlew $task --no-daemon") } else { $L.Add("        run: gradle $task --no-daemon") }
    $L.Add('')
    $L.Add('      - name: Keep the APK as a workflow artifact')
    $L.Add('        uses: actions/upload-artifact@v4')
    $L.Add('        with:')
    $L.Add("          name: $art")
    $L.Add("          path: '**/build/outputs/apk/**/*.apk'")
    if ($p.release) {
        $L.Add('')
        $L.Add('      - name: Publish APK to Releases')
        $L.Add('        env:')
        $L.Add('          GH_TOKEN: ${{ github.token }}')
        $L.Add('        run: |')
        $L.Add('          gh release create "build-${{ github.run_number }}" $(find . -path ''*/build/outputs/apk/*'' -name ''*.apk'') --title "Build ${{ github.run_number }}" --notes "APK built from commit ${{ github.sha }}"')
    }
    Write-File $path (($L -join "`n") + "`n")
    Write-Log ('Created the GitHub Actions workflow .github/workflows/' + $wf + '.')
}
function Check-Staged($dir) {
    $r = Run-Cmd $script:Git @('-c', 'core.quotepath=false', 'diff', '--cached', '--name-only') $dir
    $names = @($r.Out -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $big = @(); $risky = @()
    foreach ($n in $names) {
        $fp = Join-Path $dir $n
        if ((Test-Path -LiteralPath $fp -PathType Leaf) -and ((New-Object System.IO.FileInfo $fp).Length -gt 95MB)) { $big += $n }
        if ($n -match '(^|/)(\.env(\..+)?|id_rsa|id_ed25519|[^/]+\.pem|[^/]+\.pfx|[^/]+\.p12)$') { $risky += $n }
    }
    if ($big.Count -gt 0) {
        $null = Run-Cmd $script:Git @('reset') $dir
        throw ('These files are over GitHub''s 100 MB limit: ' + ($big -join ', ') + '. Add them to .gitignore (or remove them) and try again.')
    }
    if ($risky.Count -gt 0) {
        $list = (@($risky | Select-Object -First 8)) -join "`n"
        if (-not (Confirm-Box ("These files look like secrets or private keys:`n`n" + $list + "`n`nCommit them anyway?") 'GitDock - possible secrets')) {
            $null = Run-Cmd $script:Git @('reset') $dir
            throw 'Cancelled'
        }
    }
}

# ---------------- git / github ----------------
function Ensure-Repo($p, $dir, $login, $uid) {
    $full = [string]$p.repo
    if ($full -notmatch '/') { $full = "$login/$full" }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $fresh = $false
    if (-not (Test-Path -LiteralPath (Join-Path $dir '.git'))) {
        Must (Run-Cmd $script:Git @('init') $dir) 'git init'
        $null = Run-Cmd $script:Git @('checkout', '-B', 'main') $dir
        $fresh = $true
    }
    $remoteExists = $false
    $o = Get-OriginFull $dir
    if ($o) {
        if ($o -ne $full) {
            Write-Log ('This project is already linked to ' + $o + ' - using that repository.')
            $full = $o
        }
        $remoteExists = $true
    } else {
        $remoteExists = ((Run-Cmd $script:Gh @('repo', 'view', $full)).Code -eq 0)
        if ($remoteExists) {
            Write-Log ("Repository $full found - linking to it.")
            Must (Run-Cmd $script:Git @('remote', 'add', 'origin', "https://github.com/$full.git") $dir) 'git remote add'
        } else {
            Write-Log ("Creating repository $full ...")
            $vis = '--private'; if (-not $p.private) { $vis = '--public' }
            Must (Run-Cmd $script:Gh @('repo', 'create', $full, $vis, '--source', '.', '--remote', 'origin') $dir) 'Create repository'
        }
    }
    $p.repo = $full
    $txtRepo.Text = $full
    if ($fresh -and $remoteExists) {
        # line our new local history up with what is already on GitHub (files stay as they are)
        $db = (Run-Cmd $script:Gh @('repo', 'view', $full, '--json', 'defaultBranchRef', '--jq', '.defaultBranchRef.name')).Out.Trim()
        if ($db) {
            $f = Run-Cmd $script:Git @('fetch', 'origin', $db) $dir
            if ($f.Code -eq 0) {
                $null = Run-Cmd $script:Git @('checkout', '-B', $db) $dir
                $rs = Run-Cmd $script:Git @('reset', ('origin/' + $db)) $dir
                if ($rs.Code -eq 0) { Write-Log ('Linked to the existing history on branch ' + $db + '.') }
            }
        }
    }
    if (-not (Run-Cmd $script:Git @('config', '--get', 'user.name') $dir).Out.Trim()) {
        $null = Run-Cmd $script:Git @('config', 'user.name', $login) $dir
    }
    if (-not (Run-Cmd $script:Git @('config', '--get', 'user.email') $dir).Out.Trim()) {
        $null = Run-Cmd $script:Git @('config', 'user.email', "$uid+$login@users.noreply.github.com") $dir
    }
    return $full
}
function Get-Runs($dir, $full, $wf, $branch) {
    $r = Run-Cmd $script:Gh @('run', 'list', '-R', $full, '--workflow', $wf, '--branch', $branch, '--limit', '6', '--json', 'databaseId,headSha,status,conclusion,number,event') $dir
    if ($r.Code -ne 0 -or -not $r.Out.Trim()) { return @() }
    $o = $r.Out | ConvertFrom-Json
    $list = New-Object System.Collections.ArrayList
    foreach ($x in $o) { [void]$list.Add($x) }
    return $list.ToArray()
}
function Find-Workflows($dir) {
    $wd = Join-Path $dir '.github\workflows'
    if (-not (Test-Path -LiteralPath $wd)) { return @() }
    return @(Get-ChildItem -LiteralPath $wd -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in @('.yml', '.yaml') } | ForEach-Object { $_.Name })
}
function Best-Workflow($names) {
    foreach ($n in $names) { if ($n -match 'exe|release|build') { return $n } }
    return $names[0]
}
function Zip-Workflows($zip) {
    $out = @()
    try {
        $z = [System.IO.Compression.ZipFile]::OpenRead($zip)
        try { foreach ($en in $z.Entries) { if ($en.FullName -match '(^|/)\.github/workflows/([^/]+\.ya?ml)$') { $out += $Matches[2] } } }
        finally { $z.Dispose() }
    } catch { }
    return $out
}
function Get-FailLines($text) {
    $out = @()
    $lines = @($text -split "`n" | ForEach-Object { ($_ -replace '^[^\t]*\t[^\t]*\t\d{4}-\d\d-\d\dT[\d:.]+Z\s?', '').TrimEnd() })
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $l = $lines[$i]
        if ($l -match 'What went wrong') {
            $out += $l
            for ($j = $i + 1; $j -le $i + 6 -and $j -lt $lines.Count; $j++) { if ($lines[$j].Trim()) { $out += $lines[$j] } }
        } elseif ($l -match '##\[error\]|^error|\berror:|Traceback|ModuleNotFoundError|FAILED|^e: |No such file|not found') { $out += $l }
    }
    return @($out | Select-Object -Unique | Select-Object -First 30)
}

# ---------------- the whole pipeline ----------------
function Do-Build {
    $script:cancel = $false
    Save-FormToProject
    $p = $script:cur
    if (-not $p) { throw 'Add a project first (Add folder... or Add ZIP...).' }
    $src = [string]$p.source
    if (-not $src) { throw 'Choose the project folder or ZIP first.' }
    if (-not (Test-Path -LiteralPath $src)) { throw ('Not found: ' + $src) }
    $isZip = ($src -match '\.zip$')
    if ($isZip -and -not (Test-Path -LiteralPath $src -PathType Leaf)) { throw 'That ZIP path is a folder.' }
    if (-not $isZip -and -not (Test-Path -LiteralPath $src -PathType Container)) { throw 'The source must be a folder or a .zip file.' }
    if ($p.logo -and -not (Test-Path -LiteralPath $p.logo)) { throw 'The logo image was not found.' }
    if (([string]$p.repo) -notmatch '^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)?$') { throw 'Repository must look like my-project or owner/my-project (letters, numbers, dot, dash, underscore).' }
    $type = [int]$p.type
    $wf = [string]$p.wf
    if ($type -ne 0 -and $wf -notmatch '^[\w.-]+\.ya?ml$') { throw 'Workflow file must look like build.yml.' }
    $upload = [bool]$p.upload
    $build = ([bool]$p.build -and $type -ne 0)
    if ($build) { $upload = $true }
    Save-Projects
    $dir = Get-RepoDir $p

    # 0 - tools
    Set-Step 0 'run'; Set-State 'Checking tools...'
    Detect-Tools
    $login = ''; $uid = ''
    if ($upload) {
        if (-not $script:Git -or -not $script:Gh) { throw 'Git and GitHub CLI are needed. Click "Install tools" first.' }
        Ensure-ProjectAccount
        $a = Get-Auth
        if (-not $a) { throw 'Please click "Sign in to GitHub" first.' }
        if ($build -and -not $a.HasWorkflow) { throw 'GitHub needs the "workflow" permission. Click "Grant permission".' }
        $login = $a.Login; $uid = $a.Id
        $script:Auth = $a
        if (-not $p.account) { $p.account = $login; Save-Projects }
        Must (Run-Cmd $script:Gh @('auth', 'setup-git')) 'Git credential setup'
    }
    Set-Step 0 'ok'

    # 1 - prepare
    Set-Step 1 'run'; Set-State 'Preparing project...'
    $full = [string]$p.repo
    if ($upload) { $full = Ensure-Repo $p $dir $login $uid }
    if ($isZip) { Mirror-Zip $src $dir }
    Apply-Android $dir $p.appName $p.logo $p.crop
    Run-Pre ([string]$p.pre) $dir
    Ensure-GitIgnore $dir
    if ($p.starter -and $upload) { Ensure-Starter $dir $p $login }
    if ($type -ne 0 -and -not (Test-Path -LiteralPath (Join-Path $dir ('.github\workflows\' + $wf)))) {
        $isAndroid = [bool](Get-ChildItem -LiteralPath $dir -Filter 'settings.gradle*' -File -ErrorAction SilentlyContinue | Select-Object -First 1)
        $others = @(Find-Workflows $dir)
        if ($type -eq 1 -and $isAndroid) {
            Ensure-Workflow $p $dir
        } elseif ($others.Count -ge 1) {
            $pick = Best-Workflow $others
            Write-Log ('There is no ' + $wf + ' in this project - using the workflow it already has: ' + $pick)
            $wf = $pick; $p.wf = $pick; $txtWf.Text = $pick
            $type = 2; $p.type = 2; $cmbType.SelectedIndex = 2
        } elseif ($type -eq 1) {
            throw 'Build type is "Android APK" but this project has no settings.gradle, so it is not an Android project. Pick "Run an existing workflow" (if the project has its own .github/workflows file) or "Just commit & push".'
        } else {
            throw ('There is no workflow file .github/workflows/' + $wf + ' in this project. Put your workflow file there, or pick another Build type.')
        }
    }
    Save-Projects
    Set-Step 1 'ok'

    if (-not $upload) {
        for ($i = 2; $i -le 4; $i++) { Set-Step $i 'skip' }
        Write-Log ('Project prepared at: ' + $dir)
        Set-State 'Project prepared (nothing uploaded).'
        if ($p.open) { Start-Process explorer.exe ('"' + $dir + '"') }
        return
    }

    # 2 - commit & push
    Set-Step 2 'run'; Set-State 'Committing...'
    Must (Run-Cmd $script:Git @('add', '-A') $dir) 'git add'
    Check-Staged $dir
    $branch = Get-Branch $dir
    $changed = ((Run-Cmd $script:Git @('diff', '--cached', '--quiet') $dir).Code -ne 0)
    if ($changed) {
        $msg = ([string]$p.msg).Trim()
        if (-not $msg) { $msg = 'Update ' + (Get-Date -Format 'yyyy-MM-dd HH:mm') }
        $mf = Join-Path $TmpDir 'commitmsg.txt'
        Write-File $mf $msg
        Must (Run-Cmd $script:Git @('commit', '-F', $mf) $dir) 'git commit'
        Write-Log ('Committed: ' + (($msg -split "`n")[0]))
    } else {
        Write-Log 'No file changes since the last commit.'
    }
    if ((Run-Cmd $script:Git @('rev-parse', '--verify', 'HEAD') $dir).Code -ne 0) { throw 'Nothing to commit - the project is empty.' }
    if ($p.pull) {
        $lr = Run-Cmd $script:Git @('ls-remote', '--heads', 'origin', $branch) $dir
        if ($lr.Code -eq 0 -and $lr.Out.Trim()) {
            Write-Log 'Pulling remote changes first...'
            $pl = Run-Cmd $script:Git @('pull', '--rebase', 'origin', $branch) $dir
            if ($pl.Code -ne 0) {
                $null = Run-Cmd $script:Git @('rebase', '--abort') $dir
                throw ('Could not combine with the changes already on GitHub (conflict?). Nothing was pushed. ' + (($pl.Err + ' ' + $pl.Out).Trim()))
            }
        }
    }
    Set-State 'Uploading to GitHub...'
    $ps = Run-Cmd $script:Git @('push', '-u', 'origin', ('HEAD:' + $branch)) $dir
    Must $ps 'git push'
    $newPush = ((($ps.Out + ' ' + $ps.Err)) -notmatch 'up-to-date')
    $sha = (Run-Cmd $script:Git @('rev-parse', 'HEAD') $dir).Out.Trim()
    if ($newPush) { Write-Log ('Pushed to ' + $full + ' (' + $branch + ').') } else { Write-Log 'GitHub already has everything.' }
    $beforeId = 0
    if ($build -and -not $newPush) {
        $runs = @(Get-Runs $dir $full $wf $branch)
        foreach ($rr in $runs) { if ([long]$rr.databaseId -gt $beforeId) { $beforeId = [long]$rr.databaseId } }
        Must (Run-Cmd $script:Gh @('workflow', 'run', $wf, '-R', $full, '--ref', $branch) $dir) 'Start build'
    }
    Set-Step 2 'ok'
    Refresh-Branch
    if (-not $build) {
        Set-Step 3 'skip'; Set-Step 4 'skip'
        Set-State 'Uploaded.'; Write-Log 'Done. (No build requested.)'
        if ($p.open) { Start-Process ('https://github.com/' + $full) }
        return
    }

    # 3 - build
    Set-Step 3 'run'; Set-State 'Waiting for GitHub to start the build...'
    $run = $null
    $deadline = (Get-Date).AddSeconds(150)
    while (-not $run -and (Get-Date) -lt $deadline) {
        $runs = @(Get-Runs $dir $full $wf $branch)
        if ($newPush) { $run = $runs | Where-Object { $_.headSha -eq $sha } | Select-Object -First 1 }
        else { $run = $runs | Where-Object { $_.databaseId -gt $beforeId } | Select-Object -First 1 }
        if (-not $run) { Sleep-Pump 4 }
    }
    if (-not $run) { throw 'GitHub did not start a build. Check the Actions tab (is the workflow set to run on push?).' }
    $t0 = Get-Date
    Write-Log ('Build #' + $run.number + ' started on GitHub (usually 2-4 minutes).')
    $final = $null
    while ($true) {
        $v = Run-Cmd $script:Gh @('run', 'view', [string]$run.databaseId, '-R', $full, '--json', 'status,conclusion') $dir
        if ($v.Code -eq 0 -and $v.Out.Trim()) {
            $o = $v.Out | ConvertFrom-Json
            if ($o.status -eq 'completed') { $final = $o; break }
        }
        $el = (Get-Date) - $t0
        Set-State ('Building on GitHub... {0:00}:{1:00}' -f [int][Math]::Floor($el.TotalMinutes), $el.Seconds)
        if ($el.TotalMinutes -gt 25) { throw 'The build is taking too long. Check the Actions tab on GitHub.' }
        Sleep-Pump 6
    }
    if ($final.conclusion -ne 'success') {
        $lg = Run-Cmd $script:Gh @('run', 'view', [string]$run.databaseId, '-R', $full, '--log-failed') $dir
        $lines = @(Get-FailLines ($lg.Out + "`n" + $lg.Err))
        Write-Log 'The build FAILED. Key lines from GitHub:'
        foreach ($l in $lines) { Write-Log ('   ' + $l.Trim()) }
        throw 'Build failed on GitHub. Use "Copy log" and send it to Claude.'
    }
    Set-Step 3 'ok'

    # 4 - download
    Set-Step 4 'run'; Set-State 'Downloading result...'
    $dl = Join-Path $TmpDir 'dl'
    if (Test-Path $dl) { Remove-Item $dl -Recurse -Force }
    $d = Run-Cmd $script:Gh @('run', 'download', [string]$run.databaseId, '-R', $full, '-D', $dl) $dir
    $noArt = $false
    if ($d.Code -ne 0) {
        if ((($d.Err + ' ' + $d.Out)) -match 'no valid artifacts|no artifact') { $noArt = $true } else { Must $d 'Download' }
    }
    $repoLeaf = (($full -split '/')[-1])
    $outDir = Join-Path $OutRoot (Safe-Name $repoLeaf)
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $stamp = Get-Date -Format 'yyyy-MM-dd_HHmm'
    $base = ([string]$p.appName -replace '[^\w\- ]', '').Trim(); if (-not $base) { $base = $repoLeaf }
    $script:lastApk = $null; $script:lastOut = $outDir
    if ($noArt) {
        if ($type -eq 1) { throw 'The build finished but produced no APK.' }
        Set-Step 4 'ok'; Write-Log 'The workflow finished successfully (it produced no downloadable files).'
        Set-State 'Done.'
        if ($p.open) { Start-Process ('https://github.com/' + $full + '/actions') }
        return
    }
    $apks = @(Get-ChildItem -LiteralPath $dl -Recurse -Filter '*.apk' -File)
    if ($type -eq 1 -and $apks.Count -eq 0) { throw 'The build finished but no APK was found in the result.' }
    $shown = $null
    if ($apks.Count -gt 0) {
        foreach ($a in $apks) {
            $nm = $base + '_' + $stamp
            if ($apks.Count -gt 1) { $nm += '_' + $a.BaseName }
            $dst = Join-Path $outDir ($nm + '.apk')
            Copy-Item -LiteralPath $a.FullName -Destination $dst -Force
            $mb = [Math]::Round((Get-Item -LiteralPath $dst).Length / 1MB, 1)
            Write-Log ('APK ready (' + $mb + ' MB): ' + $dst)
            if (-not $shown) { $shown = $dst }
        }
        $script:lastApk = $shown
        $btnAdb.Enabled = $true
    } else {
        $target = Join-Path $outDir ('run-' + $run.number + '_' + $stamp)
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        Copy-Item -Path (Join-Path $dl '*') -Destination $target -Recurse -Force
        Write-Log ('Files from the workflow saved to: ' + $target)
        $shown = $target
    }
    Set-Step 4 'ok'
    Set-State 'Done.'
    $btnFolder.Enabled = $true
    if ($p.open) {
        if ($script:lastApk) { Start-Process explorer.exe ('/select,"' + $script:lastApk + '"') } else { Start-Process explorer.exe ('"' + $shown + '"') }
    }
}
function Set-Locked($on) {
    foreach ($c in (@($cardA, $cardB, $cardC, $cmbProj, $btnAddFolder, $btnAddZip, $btnRemove, $btnInstall, $btnSign, $btnCheck) + $tabBtns)) { $c.Enabled = (-not $on) }
    if (-not $on) { Apply-TypeState }
}
function Start-Build {
    $script:busy = $true; $script:cancel = $false
    $btnBuild.Text = 'Cancel'; $btnBuild.BackColor = $cErr
    Set-Locked $true
    $bar.Visible = $true
    Reset-Steps
    try { Do-Build }
    catch {
        $msg = $_.Exception.Message
        Set-Step $script:curStep 'fail'
        if ($msg -eq 'Cancelled') { Write-Log 'Cancelled.'; Set-State 'Cancelled.' }
        else { Write-Log ('ERROR: ' + $msg); Set-State 'Something went wrong. See the log.' }
    }
    finally {
        $script:busy = $false
        $bar.Visible = $false
        $btnBuild.BackColor = $cAccent; Update-GoText
        Set-Locked $false
        $script:loaded = @{}
        try { Update-Status } catch { }
        try { Save-Projects } catch { }
    }
}
function Update-GoText {
    $t = $cmbType.SelectedIndex
    if ($chkBuild.Checked -and $t -ne 0 -and $chkUpload.Checked) { $btnBuild.Text = 'Commit, push and build' }
    elseif ($chkUpload.Checked) { $btnBuild.Text = 'Commit and push' }
    else { $btnBuild.Text = 'Prepare only' }
}

# ---------------- GitHub features ----------------
function Refresh-Repos {
    Need-Auth
    Set-State 'Loading repositories...'
    if ($cmbOwner.Items.Count -le 1) { $script:suspend = $true; try { Load-Owners } finally { $script:suspend = $false } }
    $owner = $script:Auth.Login; if ($cmbOwner.SelectedIndex -gt 0) { $owner = [string]$cmbOwner.SelectedItem }
    $r = Run-Cmd $script:Gh @('repo', 'list', $owner, '--limit', '200', '--json', 'nameWithOwner,description,isPrivate,updatedAt,url,isArchived,isFork')
    $items = @(Parse-Json $r 'Listing repositories')
    $rows = @()
    foreach ($i in ($items | Sort-Object -Property updatedAt -Descending)) {
        $vis = 'Public'; if ($i.isPrivate) { $vis = 'Private' }
        $rows += [pscustomobject]@{ Cells = @([string]$i.nameWithOwner, $vis, (Fmt-Date $i.updatedAt), [string]$i.description); Tag = $i; Color = $null }
    }
    Fill-List $lvRepos $rows
    Set-State ('{0} repositories.' -f $rows.Count)
}
function Run-Result($r) {
    if ($r.status -eq 'completed') {
        switch ([string]$r.conclusion) {
            'success'   { return [pscustomobject]@{ Text = ($G.ok + ' success'); Color = $cOk } }
            'failure'   { return [pscustomobject]@{ Text = ($G.fail + ' failed'); Color = $cErr } }
            'cancelled' { return [pscustomobject]@{ Text = ($G.skip + ' cancelled'); Color = $cMuted } }
            default     { return [pscustomobject]@{ Text = [string]$r.conclusion; Color = $cWarn } }
        }
    }
    return [pscustomobject]@{ Text = ($G.run + ' ' + [string]$r.status); Color = $cAccent }
}
function Refresh-Runs {
    $full = Need-Repo
    Set-State 'Loading runs...'
    $r = Run-Cmd $script:Gh @('run', 'list', '-R', $full, '--limit', '30', '--json', 'databaseId,displayTitle,status,conclusion,workflowName,headBranch,createdAt,number')
    $items = @(Parse-Json $r 'Listing runs')
    $rows = @()
    foreach ($i in $items) {
        $res = Run-Result $i
        $rows += [pscustomobject]@{ Cells = @(('#' + $i.number), [string]$i.workflowName, [string]$i.displayTitle, [string]$i.headBranch, $res.Text, (Fmt-Date $i.createdAt)); Tag = $i; Color = $res.Color }
    }
    Fill-List $lvRuns $rows
    Set-State ($full + ': ' + $rows.Count + ' runs.')
}
function Refresh-Releases {
    $full = Need-Repo
    Set-State 'Loading releases...'
    $r = Run-Cmd $script:Gh @('release', 'list', '-R', $full, '--limit', '60', '--json', 'tagName,name,publishedAt,isDraft,isPrerelease')
    $items = @(Parse-Json $r 'Listing releases')
    $rows = @()
    foreach ($i in $items) {
        $kind = 'Release'; if ($i.isDraft) { $kind = 'Draft' } elseif ($i.isPrerelease) { $kind = 'Pre-release' }
        $rows += [pscustomobject]@{ Cells = @([string]$i.tagName, [string]$i.name, (Fmt-Date $i.publishedAt), $kind); Tag = $i; Color = $null }
    }
    Fill-List $lvRel $rows
    Set-State ($full + ': ' + $rows.Count + ' releases.')
}
function Refresh-Issues {
    $full = Need-Repo
    $state = [string]$cmbState.SelectedItem
    Set-State 'Loading...'
    $rows = @()
    if ($cmbKind.SelectedIndex -eq 0) {
        $r = Run-Cmd $script:Gh @('issue', 'list', '-R', $full, '--state', $state, '--limit', '60', '--json', 'number,title,state,author,labels')
        foreach ($i in @(Parse-Json $r 'Listing issues')) {
            $labels = (@($i.labels | ForEach-Object { $_.name })) -join ', '
            $rows += [pscustomobject]@{ Cells = @(('#' + $i.number), [string]$i.title, ([string]$i.state).ToLower(), [string]$i.author.login, $labels); Tag = $i; Color = $null }
        }
    } else {
        $r = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--state', $state, '--limit', '60', '--json', 'number,title,state,author,headRefName,isDraft')
        foreach ($i in @(Parse-Json $r 'Listing pull requests')) {
            $st = ([string]$i.state).ToLower(); if ($i.isDraft) { $st = 'draft' }
            $rows += [pscustomobject]@{ Cells = @(('#' + $i.number), [string]$i.title, $st, [string]$i.author.login, [string]$i.headRefName); Tag = $i; Color = $null }
        }
    }
    Fill-List $lvIssues $rows
    Set-State ($full + ': ' + $rows.Count + ' items.')
}
function Refresh-History {
    $dir = Need-Dir
    Set-State 'Loading history...'
    $cur = Get-Branch $dir
    $br = Run-Cmd $script:Git @('branch', '--format=%(refname:short)') $dir
    $script:suspend = $true
    $cmbBranch.Items.Clear()
    foreach ($b in ($br.Out -split "`n")) { if ($b.Trim()) { [void]$cmbBranch.Items.Add($b.Trim()) } }
    $ix = $cmbBranch.Items.IndexOf($cur)
    if ($ix -ge 0) { $cmbBranch.SelectedIndex = $ix } elseif ($cmbBranch.Items.Count -gt 0) { $cmbBranch.SelectedIndex = 0 }
    $script:suspend = $false
    $r = Run-Cmd $script:Git @('log', '-n', '80', '--date=short', '--pretty=format:%h%x09%ad%x09%an%x09%s') $dir
    $rows = @()
    if ($r.Code -eq 0) {
        foreach ($ln in ($r.Out -split "`n")) {
            $f = $ln.TrimEnd("`r") -split "`t"
            if ($f.Count -ge 4) { $rows += [pscustomobject]@{ Cells = @($f[0], $f[1], $f[2], $f[3]); Tag = $f[0]; Color = $null } }
        }
    }
    Fill-List $lvHist $rows
    Set-State ('On branch ' + $cur + ' - ' + $rows.Count + ' recent commits.')
}
function Show-Page($i) {
    for ($k = 0; $k -lt $pages.Count; $k++) {
        $pages[$k].Visible = ($k -eq $i)
        if ($k -eq $i) { $tabBtns[$k].BackColor = $cAccent } else { $tabBtns[$k].BackColor = $sideBg }
    }
    $script:page = $i
    if ($i -eq 0 -or $i -eq 8 -or $script:busy -or ($script:loaded[$i] -and $i -ne 12 -and $i -ne 15 -and $i -ne 16 -and $i -ne 17)) { return }
    $ok = $false
    if ($i -eq 12) { $ok = [bool]$script:cur }
    elseif ($i -eq 13 -or $i -eq 14) { $ok = [bool]($script:cur -and $script:Auth) }
    elseif ($i -in 1, 2, 3, 4) { $ok = [bool]($script:cur -and $script:Auth) }
    elseif ($i -eq 5) { $ok = [bool]$script:cur }
    elseif ($i -eq 6 -or $i -eq 10 -or $i -eq 11) { $ok = [bool]$script:Auth }
    elseif ($i -eq 7) { $ok = [bool]($script:Auth -and ($script:cur -or $script:setTarget)) }
    elseif ($i -eq 9 -or $i -eq 15 -or $i -eq 16 -or $i -eq 17) { $ok = $true }
    if (-not $ok) { return }
    $script:loaded[$i] = $true
    if ($i -eq 1) { Invoke-Safe { Refresh-Repos } }
    elseif ($i -eq 2) { Invoke-Safe { Refresh-Runs } }
    elseif ($i -eq 3) { Invoke-Safe { Refresh-Releases } }
    elseif ($i -eq 4) { Invoke-Safe { Refresh-Issues } }
    elseif ($i -eq 5) { Invoke-Safe { Refresh-History } }
    elseif ($i -eq 6) { Invoke-Safe { Refresh-Gists } }
    elseif ($i -eq 7) { Invoke-Safe { Refresh-Settings } }
    elseif ($i -eq 9 -or $i -eq 10) { Invoke-Safe { Refresh-Accounts } }
    elseif ($i -eq 11) { Invoke-Safe { Refresh-ClubOrgs } }
    elseif ($i -eq 12) { Invoke-Safe { Refresh-Flow $false } }
    elseif ($i -eq 13) { Invoke-Safe { Refresh-Inbox } }
    elseif ($i -eq 14) { Invoke-Safe { Refresh-Pipeline } }
    elseif ($i -eq 15) { Invoke-Safe { Refresh-Activity } }
    elseif ($i -eq 16) { Invoke-Safe { Refresh-Backups } }
    elseif ($i -eq 17) { Invoke-Safe { Refresh-LanPeers } }
}

# ---------------- small action helpers ----------------
function Log-Out($r) {
    foreach ($l in (($r.Out + "`n" + $r.Err) -split "`n" | Where-Object { $_.Trim() } | Select-Object -First 25)) { Write-Log ('   ' + $l.TrimEnd()) }
}
function Add-ProjectFromSource($path) {
    Save-FormToProject
    if (-not $script:Git) { Detect-Tools }
    $same = @($script:projects | Where-Object { $_.source -eq $path } | Select-Object -First 1)
    if ($same.Count -gt 0) {
        $script:cur = $same[0]
        Refresh-ProjCombo; Save-Projects; Show-Page 0
        return
    }
    if ($path -match '\.zip$') { $nm = [System.IO.Path]::GetFileNameWithoutExtension($path) } else { $nm = Split-Path $path -Leaf }
    if (-not $nm) { $nm = $path }
    $p = New-Proj (Unique-Name $nm)
    $p.source = $path
    Init-FromSource $p
    [void]$script:projects.Add($p)
    $script:cur = $p
    Refresh-ProjCombo
    Save-Projects
    Show-Page 0
}
function Source-Chosen($path) {
    if (-not $script:cur) { Add-ProjectFromSource $path; return }
    $txtSource.Text = $path
    Save-FormToProject
    Init-FromSource $script:cur
    Load-ProjectToForm
    Save-Projects
}

# ======================================================================
#  NEW IN THIS VERSION: dialogs, accounts, migration, and more GitHub features
# ======================================================================
$script:ReqScopes = 'repo,workflow,gist,read:org,delete_repo,user:follow'
$script:setTarget = ''
$script:expRows = @()
$MigDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'GitDock Migrations'

# ---------------- dialogs ----------------
function Show-Text($title, $text) {
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $title; $f.StartPosition = 'CenterParent'; $f.ShowInTaskbar = $false
    $f.AutoScaleMode = 'None'; $f.BackColor = $cBg; $f.ForeColor = $cText; $f.Font = $fontBase
    $f.ClientSize = Sz 780 540
    $t = New-Object System.Windows.Forms.TextBox
    $t.Multiline = $true; $t.ReadOnly = $true; $t.ScrollBars = 'Both'; $t.WordWrap = $false
    $t.Location = Pt 12 12; $t.Size = Sz 756 470
    $t.BackColor = (C 12 15 21); $t.ForeColor = $cText; $t.Font = $fontMono; $t.BorderStyle = 'FixedSingle'
    $t.Text = (([string]$text) -replace "`r?`n", "`r`n")
    $f.Controls.Add($t)
    $cp = New-Button $f 'Copy' 580 494 90 30 $false
    $ok = New-Button $f 'Close' 678 494 90 30 $true
    $ok.DialogResult = 'OK'; $f.AcceptButton = $ok; $f.CancelButton = $ok
    $copyBlock = { [System.Windows.Forms.Clipboard]::SetText($t.Text) }.GetNewClosure()
    $cp.Add_Click($copyBlock)
    [void]$f.ShowDialog($form)
    $f.Dispose()
}

# fields: @{ Key; Label; Type = text|check|combo; Default; Items; Multi; Secret }
function Ask-Form($title, $fields, $okText) {
    if (-not $okText) { $okText = 'OK' }
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $title; $f.StartPosition = 'CenterParent'; $f.FormBorderStyle = 'FixedDialog'
    $f.MaximizeBox = $false; $f.MinimizeBox = $false; $f.ShowInTaskbar = $false
    $f.AutoScaleMode = 'None'; $f.BackColor = $cBg; $f.ForeColor = $cText; $f.Font = $fontBase
    $y = 14; $ctl = @{}; $hasMulti = $false
    foreach ($fd in $fields) {
        $type = 'text'; if ($fd.Type) { $type = [string]$fd.Type }
        if ($type -eq 'check') {
            $c = New-Check $f ([string]$fd.Label) 16 $y 460 ([bool]$fd.Default)
            $ctl[$fd.Key] = $c; $y += 30; continue
        }
        $null = New-Label $f ([string]$fd.Label) 16 $y 460 20 $true $null; $y += 22
        if ($type -eq 'combo') {
            $sel = 0; if ($fd.Default) { $ix = @($fd.Items).IndexOf([string]$fd.Default); if ($ix -ge 0) { $sel = $ix } }
            $c = New-Combo $f 16 $y 460 $fd.Items $sel; $y += 36
        } else {
            $c = New-Text $f 16 $y 460 ([string]$fd.Default)
            if ($fd.Multi) { $c.Multiline = $true; $c.Height = S 110; $c.ScrollBars = 'Vertical'; $c.AcceptsReturn = $true; $y += 118; $hasMulti = $true } else { $y += 36 }
            if ($fd.Secret) { $c.UseSystemPasswordChar = $true }
        }
        $ctl[$fd.Key] = $c
    }
    $y += 6
    $ok = New-Button $f $okText 300 $y 100 30 $true
    $cn = New-Button $f 'Cancel' 408 $y 84 30 $false
    $ok.DialogResult = 'OK'; $cn.DialogResult = 'Cancel'
    if (-not $hasMulti) { $f.AcceptButton = $ok }
    $f.CancelButton = $cn
    $f.ClientSize = Sz 508 ($y + 46)
    $res = $f.ShowDialog($form)
    $out = $null
    if ($res -eq 'OK') {
        $out = @{}
        foreach ($k in @($ctl.Keys)) {
            $c = $ctl[$k]
            if ($c -is [System.Windows.Forms.CheckBox]) { $out[$k] = [bool]$c.Checked }
            elseif ($c -is [System.Windows.Forms.ComboBox]) { $out[$k] = [string]$c.SelectedItem; $out[$k + 'Index'] = $c.SelectedIndex }
            else { $out[$k] = [string]$c.Text }
        }
    }
    $f.Dispose()
    return $out
}

# ---------------- small helpers ----------------
function Open-Web($u) { try { Start-Process $u } catch { Write-Log ('Could not open ' + $u) } }
function Parse-RepoSpec($t) {
    $x = ([string]$t).Trim().TrimEnd('/')
    $x = $x -replace '^(https?://)?(www\.)?github\.com/', ''
    $x = $x -replace '\.git$', ''
    $p = $x -split '/'
    if ($p.Count -ge 2 -and $p[0] -and $p[1]) { return ($p[0] + '/' + $p[1]) }
    throw 'Please type a repository like owner/name or paste its GitHub link.'
}
function Temp-File($ext, $content) {
    $f = Join-Path $TmpDir ('gd_' + [guid]::NewGuid().ToString('N') + $ext)
    [System.IO.File]::WriteAllText($f, [string]$content, (New-Object System.Text.UTF8Encoding $false))
    return $f
}
function Iso($v) {
    if ($v -is [datetime]) { return ($v.ToUniversalTime().ToString('yyyy-MM-dd HH:mm') + ' UTC') }
    return [string]$v
}
function Neutralize($s) { return (([string]$s) -replace '@(?=[A-Za-z0-9])', ('@' + [string][char]0x200B)) }
function Gh-As($tok, $argv, $cwd) {
    if ($tok) { return (Run-Cmd $script:Gh $argv $cwd @{ GH_TOKEN = $tok } 900) }
    return (Run-Cmd $script:Gh $argv $cwd $null 900)
}
function Git-As($tok, $argv, $cwd, $timeout) {
    if (-not $timeout) { $timeout = 1200 }
    # No credential helper (it could wait forever, unseen). The token is sent as a header instead.
    $pre = @('-c', 'credential.helper=')
    if ($tok) {
        $b64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes('x-access-token:' + $tok))
        $pre += @('-c', ('http.extraHeader=Authorization: Basic ' + $b64))
    }
    $e = @{ GIT_TERMINAL_PROMPT = '0'; GCM_INTERACTIVE = 'never' }
    return (Run-Cmd $script:Git ($pre + $argv) $cwd $e $timeout)
}
function Api-List($endpoint, $tok) {
    $r = Gh-As $tok @('api', '--paginate', $endpoint, '--jq', '.[] | tojson') $null
    if ($r.Code -ne 0) { throw (($r.Err + ' ' + $r.Out).Trim()) }
    $o = @()
    foreach ($ln in ($r.Out -split "`n")) { $t = $ln.Trim(); if ($t) { try { $o += ($t | ConvertFrom-Json) } catch { } } }
    return $o
}
function Api-Call($method, $endpoint, $body, $tok) {
    $argv = @('api', '-X', $method, $endpoint)
    $tmp = $null
    if ($null -ne $body) { $tmp = Temp-File '.json' ($body | ConvertTo-Json -Depth 8); $argv += @('--input', $tmp) }
    try { $r = Gh-As $tok $argv $null }
    finally { if ($tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue } }
    if ($r.Code -ne 0) { throw (($r.Err + ' ' + $r.Out).Trim()) }
    if ($r.Out.Trim()) { try { return ($r.Out | ConvertFrom-Json) } catch { return $null } }
    return $null
}
function Need-Gh {
    Detect-Tools
    if (-not $script:Gh -or -not $script:Git) { throw 'Git and GitHub CLI are needed. Open Accounts and click "Install tools".' }
}

# ---------------- accounts ----------------
function Parse-HostsYaml($text) {
    $users = New-Object System.Collections.ArrayList; $active = ''
    $inHost = $false; $inUsers = $false; $usersInd = -1; $childInd = -1
    foreach ($raw in (([string]$text) -split "`n")) {
        $l = $raw.TrimEnd("`r")
        if (-not $l.Trim() -or $l.TrimStart().StartsWith('#')) { continue }
        $ind = $l.Length - $l.TrimStart().Length
        $t = $l.Trim()
        if ($ind -eq 0) { $inHost = ($t -eq 'github.com:'); $inUsers = $false; continue }
        if (-not $inHost) { continue }
        if ($inUsers) {
            if ($ind -le $usersInd) { $inUsers = $false }
            else {
                if ($childInd -lt 0) { $childInd = $ind }
                if ($ind -eq $childInd -and $t -match '^([A-Za-z0-9][A-Za-z0-9-]*):\s*$') { [void]$users.Add($Matches[1]) }
                continue
            }
        }
        if ($t -eq 'users:') { $inUsers = $true; $usersInd = $ind; $childInd = -1; continue }
        if ($t -match '^user:\s*(\S+)\s*$') { $active = $Matches[1] }
    }
    return [pscustomobject]@{ Users = @($users); Active = $active }
}
function Get-HostsFile {
    $dir = $env:GH_CONFIG_DIR
    if (-not $dir) { $dir = Join-Path $env:APPDATA 'GitHub CLI' }
    return (Join-Path $dir 'hosts.yml')
}
function Get-Accounts {
    $acc = @(); $active = ''
    $f = Get-HostsFile
    if (Test-Path -LiteralPath $f) { try { $o = Parse-HostsYaml (Get-Content -LiteralPath $f -Raw -Encoding UTF8); $acc = @($o.Users); $active = [string]$o.Active } catch { } }
    if ($script:Auth) { if ($acc -notcontains $script:Auth.Login) { $acc += $script:Auth.Login }; if (-not $active) { $active = $script:Auth.Login } }
    return [pscustomobject]@{ Users = @($acc | Sort-Object -Unique); Active = $active }
}
function Get-AccToken($login) {
    $r = Run-Cmd $script:Gh @('auth', 'token', '--hostname', 'github.com', '--user', $login)
    $t = $r.Out.Trim()
    if ($r.Code -ne 0 -or -not $t) { throw ('Could not read the sign-in of ' + $login + '. Update GitHub CLI (winget upgrade GitHub.cli) and sign in to that account again on the Accounts page. ' + $r.Err.Trim()) }
    return $t
}
function Missing-Scopes($scopesText) {
    $have = @(([string]$scopesText) -split "[,\s']+" | Where-Object { $_ })
    if ($have.Count -eq 0) { return @() }
    $miss = @()
    foreach ($q in @('repo', 'workflow', 'gist', 'read:org', 'delete_repo', 'user:follow')) {
        $ok = ($have -contains $q)
        if ($q -eq 'read:org') { $ok = ($ok -or $have -contains 'write:org' -or $have -contains 'admin:org') }
        if ($q -eq 'user:follow') { $ok = ($ok -or $have -contains 'user') }
        if (-not $ok) { $miss += $q }
    }
    return $miss
}
function Update-Chip {
    $dot = [string][char]0x25CF
    if ($script:Auth) { $lblChip.Text = $dot + ' ' + $script:Auth.Login; $lblChip.ForeColor = $cOk }
    else { $lblChip.Text = $dot + ' not signed in'; $lblChip.ForeColor = $cWarn }
}
function Switch-Account($login) {
    $r = Run-Cmd $script:Gh @('auth', 'switch', '--hostname', 'github.com', '--user', $login)
    if ($r.Code -ne 0) { throw ('Could not switch to ' + $login + ': ' + (($r.Err + ' ' + $r.Out).Trim()) + '  (GitHub CLI 2.40 or newer is needed for several accounts: winget upgrade GitHub.cli)') }
    $script:Auth = Get-Auth
    Update-Chip
    $script:loaded = @{}
}
function Ensure-ProjectAccount {
    try {
        $p = $script:cur
        if (-not $p -or -not $p.account -or -not $script:Gh) { return }
        $acc = Get-Accounts
        if ($acc.Active -eq $p.account) { return }
        if ($acc.Users -notcontains $p.account) { Write-Log ('This project belongs to ' + $p.account + ', which is not signed in here. Add it on the Accounts page.'); return }
        Write-Log ('Switching to ' + $p.account + ' (the account of this project)...')
        Switch-Account $p.account
        Update-Status
    } catch { Write-Log ('Account switch: ' + $_.Exception.Message) }
}
function Refresh-Accounts {
    $acc = Get-Accounts
    $rows = @()
    foreach ($u in $acc.Users) {
        $n = @($script:projects | Where-Object { $_.account -eq $u }).Count
        $act = ''; $col = $null; $perm = ''
        if ($u -eq $acc.Active) {
            $act = $G.run + ' in use'; $col = $cOk
            if ($script:Auth) { if ($script:Auth.Missing.Count -gt 0) { $perm = 'missing: ' + ($script:Auth.Missing -join ', ') } else { $perm = $(if (Club-HasScope) { 'all granted' } else { 'all granted, team permission not granted' }) } }
        }
        $rows += [pscustomobject]@{ Cells = @($u, $act, [string]$n, $perm); Tag = $u; Color = $col }
    }
    Fill-List $lvAcc $rows
    foreach ($c in @($cmbMigFrom, $cmbMigTo)) {
        $keep = [string]$c.SelectedItem
        $c.Items.Clear()
        foreach ($u in $acc.Users) { [void]$c.Items.Add($u) }
        $ix = $c.Items.IndexOf($keep); if ($ix -lt 0) { $ix = 0 }
        if ($c.Items.Count -gt 0) { $c.SelectedIndex = $ix }
    }
    if ($cmbMigFrom.Items.Count -gt 1 -and $cmbMigFrom.SelectedItem -eq $cmbMigTo.SelectedItem) { $cmbMigTo.SelectedIndex = ($cmbMigTo.SelectedIndex + 1) % $cmbMigTo.Items.Count }
    $tick = [string][char]0x2713; $cross = [string][char]0x2717
    $g1 = $cross; if ($script:Git) { $g1 = $tick + '  ' + $script:Git }
    $g2 = $cross; if ($script:Gh) { $g2 = $tick + '  ' + $script:Gh }
    $who = 'not signed in'; if ($script:Auth) { $who = $script:Auth.Login }
    $lblSetup.Text = "Git:  $g1`r`nGitHub CLI:  $g2`r`nActive account:  $who`r`nPermissions:  " + $(if ($script:Auth) { if ($script:Auth.Missing.Count) { 'missing ' + ($script:Auth.Missing -join ', ') + '  - click Grant permissions' } else { 'everything GitDock needs is granted' + $(if (Club-HasScope) { '' } else { '  (team permission for Club setup: not granted)' }) } } else { '-' })
}

# ---------------- starter files (README / LICENSE) ----------------
function Ensure-Starter($dir, $p, $login) {
    $made = @()
    $name = (([string]$p.repo) -split '/')[-1]
    if (-not $name) { $name = [string]$p.name }
    if (-not (Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^(README|readme)(\.md|\.txt)?$' })) {
        [System.IO.File]::WriteAllText((Join-Path $dir 'README.md'), ("# $name`n`nA short description of what this project does.`n`n## License`n`nMIT (c) " + (Get-Date).Year + " $login`n"), (New-Object System.Text.UTF8Encoding $false)); $made += 'README.md'
    }
    if (-not (Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^LICENSE' })) {
        $mit = "MIT License`n`nCopyright (c) " + (Get-Date).Year + " $login`n`nPermission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the `"Software`"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:`n`nThe above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.`n`nTHE SOFTWARE IS PROVIDED `"AS IS`", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.`n"
        [System.IO.File]::WriteAllText((Join-Path $dir 'LICENSE'), $mit, (New-Object System.Text.UTF8Encoding $false)); $made += 'LICENSE'
    }
    if ($made.Count) { Write-Log ('Starter files added: ' + ($made -join ', ')) }
}

# ====================================================================
#  ACCOUNT MIGRATION
# ====================================================================
function Mig-Add($rep, $line) { [void]$rep.Add($line) }
function Get-SrcRepos($from, $tok) {
    $all = Api-List 'user/repos?affiliation=owner&per_page=100&sort=created&direction=asc' $tok
    return @($all | Where-Object { $_.owner.login -eq $from })
}
function Migrate-One($rp, $from, $to, $tokS, $tokD, $o, $tmp, $rep) {
    $name = [string]$rp.name
    $S = $from + '/' + $name; $D = $to + '/' + $name
    $url = 'https://github.com/' + $D + '.git'
    Mig-Add $rep ('### ' + $S + '  ->  ' + $D)
    # Ask GitHub, as the NEW account, who really owns <new>/<name>. Only a repository that is truly owned by the new account counts as "already exists".
    $chk = Gh-As $tokD @('api', ('repos/' + $D), '--jq', '.full_name') $null
    $exists = ($chk.Code -eq 0 -and $chk.Out.Trim().ToLower() -eq $D.ToLower())
    $link = 'https://github.com/' + $D
    if ($exists) { Write-Log ('[' + $name + '] found on the new account: ' + $link) } else { Write-Log ('[' + $name + '] not on the new account yet (' + $link + ').') }
    if ($exists -and $o.exists -eq 'skip') { Mig-Add $rep ('- skipped: it already exists on the new account: ' + $link); Write-Log ('[' + $name + '] already exists - skipped. Open ' + $link + ' (signed in as ' + $to + ') to see it. Choose "Overwrite" in "If it already exists" to copy over it.'); return }
    $private = [bool]$rp.private; if ($o.private) { $private = $true }

    # --- code, branches, tags, full history (git mirror: dates and authors stay exactly as they were)
    Write-Log ('[' + $name + '] copying code and history...')
    $mir = Join-Path $tmp ($name + '.git')
    $c = Git-As $tokS @('clone', '--mirror', ('https://github.com/' + $S + '.git'), $mir) $tmp
    if ($c.Code -ne 0) { throw ('could not download the repository: ' + (($c.Err + ' ' + $c.Out).Trim())) }
    Write-Log ('[' + $name + '] downloaded.')
    $refs = Run-Cmd $script:Git @('for-each-ref', '--format=%(refname) %(objectname)', 'refs/heads', 'refs/tags') $mir
    $src = @{}
    foreach ($ln in ($refs.Out -split "`n")) { $t = $ln.Trim(); if ($t) { $pp = $t -split ' '; $src[$pp[0]] = $pp[1] } }
    $nBr = @($src.Keys | Where-Object { $_ -like 'refs/heads/*' }).Count
    $nTag = @($src.Keys | Where-Object { $_ -like 'refs/tags/*' }).Count
    if (-not $exists) {
        $a = @('repo', 'create', $D, $(if ($private) { '--private' } else { '--public' }))
        if ($rp.description) { $a += @('--description', [string]$rp.description) }
        if ($rp.homepage) { $a += @('--homepage', [string]$rp.homepage) }
        if (-not $rp.has_issues) { $a += '--disable-issues' }
        if (-not $rp.has_wiki) { $a += '--disable-wiki' }
        Write-Log ('[' + $name + '] creating the new repository...')
        $cr = Gh-As $tokD $a $null
        if ($cr.Code -ne 0) { throw ('could not create the new repository: ' + (($cr.Err + ' ' + $cr.Out).Trim())) }
        $vf = Gh-As $tokD @('api', ('repos/' + $D), '--jq', '.full_name') $null
        if ($vf.Code -ne 0 -or $vf.Out.Trim().ToLower() -ne $D.ToLower()) { throw ('the new repository was created but cannot be found at ' + $link + ': ' + (($vf.Err + ' ' + $vf.Out).Trim())) }
        Write-Log ('[' + $name + '] created: ' + $link)
    }
    if ($src.Count -gt 0) {
        $f = @(); if ($exists) { $f = @('--force') }
        Write-Log ('[' + $name + '] uploading ' + $nBr + ' branch(es) and ' + $nTag + ' tag(s)...')
        $p1 = Git-As $tokD (@('push', '--all') + $f + @($url)) $mir
        if ($p1.Code -ne 0) { throw ('upload of the branches failed: ' + (($p1.Err + ' ' + $p1.Out).Trim())) }
        if ($nTag -gt 0) {
            $p2 = Git-As $tokD (@('push', '--tags') + $f + @($url)) $mir
            if ($p2.Code -ne 0) { Mig-Add $rep ('- WARNING: tags were not all uploaded: ' + (($p2.Err + ' ' + $p2.Out).Trim())) }
        }
        $ls = Git-As $tokD @('ls-remote', '--heads', '--tags', $url) $mir
        $dst = @{}
        foreach ($ln in ($ls.Out -split "`n")) { $t = $ln.Trim(); if ($t -and $t -notmatch '\^\{\}$') { $pp = $t -split '\s+'; $dst[$pp[1]] = $pp[0] } }
        $bad = @($src.Keys | Where-Object { $dst[$_] -ne $src[$_] })
        if ($bad.Count -eq 0) { Mig-Add $rep ('- code: ' + $nBr + ' branch(es), ' + $nTag + ' tag(s), full history - verified identical') }
        else { Mig-Add $rep ('- WARNING: ' + $bad.Count + ' branch/tag(s) differ after upload: ' + (($bad | Select-Object -First 5) -join ', ')) }
        if ($rp.default_branch -and $src.ContainsKey('refs/heads/' + $rp.default_branch)) {
            try { $null = Api-Call 'PATCH' ('repos/' + $D) @{ default_branch = [string]$rp.default_branch } $tokD } catch { Mig-Add $rep ('- note: could not set the default branch: ' + $_.Exception.Message) }
        }
    } else { Mig-Add $rep '- code: the repository is empty' }
    if ($rp.topics -and @($rp.topics).Count) {
        try { $null = Api-Call 'PUT' ('repos/' + $D + '/topics') @{ names = @($rp.topics) } $tokD } catch { Mig-Add $rep ('- note: topics not copied: ' + $_.Exception.Message) }
    }
    if (Test-Path -LiteralPath (Join-Path $mir 'lfs')) { Mig-Add $rep '- NOTE: this repository uses Git LFS; large LFS files are not included in a plain mirror. Copy them with: git lfs fetch --all / git lfs push --all' }

    # --- wiki
    if ($o.wiki -and $rp.has_wiki) {
        $wm = Join-Path $tmp ($name + '.wiki.git')
        $w = Git-As $tokS @('clone', '--mirror', ('https://github.com/' + $S + '.wiki.git'), $wm) $tmp
        if ($w.Code -eq 0) {
            $wp = Git-As $tokD @('push', '--all', '--force', ('https://github.com/' + $D + '.wiki.git')) $wm
            if ($wp.Code -eq 0) { Mig-Add $rep '- wiki: copied' }
            else { Mig-Add $rep '- wiki: NOT copied. GitHub only creates the wiki after its first page exists: create any page on the new repository''s Wiki tab, then run this again with "Overwrite" for this repository.' }
        } else { Mig-Add $rep '- wiki: none to copy' }
    }

    # --- labels
    if ($o.labels -or $o.issues -or $o.prs) {
        try {
            $n = 0
            foreach ($lb in (Api-List ('repos/' + $S + '/labels?per_page=100') $tokS)) {
                try { $null = Api-Call 'POST' ('repos/' + $D + '/labels') @{ name = [string]$lb.name; color = [string]$lb.color; description = [string]$lb.description } $tokD; $n++ } catch { }
            }
            Mig-Add $rep ('- labels: ' + $n + ' created')
        } catch { Mig-Add $rep ('- labels: ' + $_.Exception.Message) }
    }

    if ($exists -and ($o.releases -or $o.issues -or $o.prs)) { Mig-Add $rep '- releases, issues and pull requests were NOT copied again, because the repository already existed on the new account (this avoids duplicates)' }
    # --- releases and their files
    if ($o.releases -and -not $exists) {
        try {
            $rels = @(Api-List ('repos/' + $S + '/releases?per_page=100') $tokS | Sort-Object { [datetime]$_.created_at })
            $done = 0
            foreach ($rl in $rels) {
                $tag = [string]$rl.tag_name
                $title = [string]$rl.name; if (-not $title) { $title = $tag }
                $by = ''; if ($rl.author) { $by = ' by @' + $rl.author.login }
                $notes = (Neutralize ([string]$rl.body)) + "`n`n---`n_Originally published " + (Iso $rl.published_at) + $by + ' - copied by GitDock._'
                $nf = Temp-File '.md' $notes
                $a = @('release', 'create', $tag, '--repo', $D, '--title', $title, '--notes-file', $nf)
                if ($rp.default_branch) { $a += @('--target', [string]$rp.default_branch) }
                if ($rl.draft) { $a += '--draft' }
                if ($rl.prerelease) { $a += '--prerelease' }
                $cr = Gh-As $tokD $a $null
                Remove-Item -LiteralPath $nf -Force -ErrorAction SilentlyContinue
                if ($cr.Code -ne 0) { Mig-Add $rep ('- release ' + $tag + ': ' + (($cr.Err + ' ' + $cr.Out).Trim())); continue }
                if (@($rl.assets).Count -gt 0) {
                    $ad = Join-Path $tmp ('assets_' + $name + '_' + $done)
                    New-Item -ItemType Directory -Force -Path $ad | Out-Null
                    $dl = Gh-As $tokS @('release', 'download', $tag, '-R', $S, '-D', $ad, '-p', '*', '--clobber') $null
                    $files = @(Get-ChildItem -LiteralPath $ad -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
                    if ($files.Count) { $up = Gh-As $tokD (@('release', 'upload', $tag, '-R', $D, '--clobber') + $files) $null; if ($up.Code -ne 0) { Mig-Add $rep ('- release ' + $tag + ': files not uploaded: ' + (($up.Err + ' ' + $up.Out).Trim())) } }
                    Remove-Item -LiteralPath $ad -Recurse -Force -ErrorAction SilentlyContinue
                }
                $done++
                Sleep-Pump 1
            }
            Mig-Add $rep ('- releases: ' + $done + ' of ' + $rels.Count + ' copied (GitHub shows today as their publish date; the original date is written in each description)')
        } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; Mig-Add $rep ('- releases: ' + $_.Exception.Message) }
    }

    # --- issues and pull requests (as records)
    if (($o.issues -or $o.prs) -and -not $exists) {
        try {
            $items = Api-List ('repos/' + $S + '/issues?state=all&per_page=100&sort=created&direction=asc') $tokS
            $ni = 0; $np = 0
            if ($o.prs) { try { $null = Api-Call 'POST' ('repos/' + $D + '/labels') @{ name = 'migrated-pr'; color = '8957e5'; description = 'Pull request copied from the old account' } $tokD } catch { } }
            foreach ($it in $items) {
                $isPr = [bool]$it.pull_request
                if ($isPr -and -not $o.prs) { continue }
                if (-not $isPr -and -not $o.issues) { continue }
                $kind = 'issue'; if ($isPr) { $kind = 'pull request' }
                $hdr = '> Copied from **' + $S + '#' + $it.number + '** (' + $kind + ') - originally opened by @' + $it.user.login + ' on ' + (Iso $it.created_at) + "`n> " + $it.html_url + "`n`n"
                $title = [string]$it.title; if ($isPr) { $title = '[PR #' + $it.number + '] ' + $title }
                $labels = @($it.labels | ForEach-Object { $_.name }); if ($isPr) { $labels += 'migrated-pr' }
                $made = Api-Call 'POST' ('repos/' + $D + '/issues') @{ title = $title; body = (Neutralize ($hdr + [string]$it.body)); labels = $labels } $tokD
                $num = $made.number
                if ([int]$it.comments -gt 0) {
                    foreach ($cm in (Api-List ('repos/' + $S + '/issues/' + $it.number + '/comments?per_page=100') $tokS)) {
                        $cb = '**@' + $cm.user.login + '** commented on ' + (Iso $cm.created_at) + ":`n`n" + [string]$cm.body
                        $null = Api-Call 'POST' ('repos/' + $D + '/issues/' + $num + '/comments') @{ body = (Neutralize $cb) } $tokD
                        Sleep-Pump 1
                    }
                }
                if ([string]$it.state -eq 'closed') { $null = Api-Call 'PATCH' ('repos/' + $D + '/issues/' + $num) @{ state = 'closed' } $tokD }
                if ($isPr) { $np++ } else { $ni++ }
                Write-Log ('[' + $name + '] copied ' + $kind + ' #' + $it.number)
                Sleep-Pump 1
            }
            Mig-Add $rep ('- issues: ' + $ni + ' copied; pull requests (as records): ' + $np)
        } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; Mig-Add $rep ('- issues / pull requests: ' + $_.Exception.Message) }
    }

    # --- actions variables (secrets cannot be read)
    if ($o.vars) {
        try {
            $vr = Gh-As $tokS @('variable', 'list', '-R', $S, '--json', 'name,value') $null
            if ($vr.Code -eq 0 -and $vr.Out.Trim()) {
                $vars = @($vr.Out | ConvertFrom-Json); $n = 0
                foreach ($v in $vars) { $sv = Gh-As $tokD @('variable', 'set', [string]$v.name, '--body', [string]$v.value, '-R', $D) $null; if ($sv.Code -eq 0) { $n++ } }
                if ($vars.Count) { Mig-Add $rep ('- variables: ' + $n + ' of ' + $vars.Count + ' copied') }
            }
            $sr = Gh-As $tokS @('secret', 'list', '-R', $S, '--json', 'name') $null
            if ($sr.Code -eq 0 -and $sr.Out.Trim()) {
                $names = @(($sr.Out | ConvertFrom-Json) | ForEach-Object { $_.name })
                if ($names.Count) { Mig-Add $rep ('- SECRETS to re-enter by hand (GitHub never reveals secret values): ' + ($names -join ', ')) }
            }
        } catch { Mig-Add $rep ('- variables: ' + $_.Exception.Message) }
    }

    # --- collaborators
    if ($o.collab) {
        try {
            $n = 0
            foreach ($cu in (Api-List ('repos/' + $S + '/collaborators?affiliation=direct&per_page=100') $tokS)) {
                if ($cu.login -eq $from -or $cu.login -eq $to) { continue }
                $perm = 'push'
                switch ([string]$cu.role_name) { 'read' { $perm = 'pull' } 'triage' { $perm = 'triage' } 'maintain' { $perm = 'maintain' } 'admin' { $perm = 'admin' } default { $perm = 'push' } }
                try { $null = Api-Call 'PUT' ('repos/' + $D + '/collaborators/' + $cu.login) @{ permission = $perm } $tokD; $n++ } catch { }
            }
            Mig-Add $rep ('- collaborators: ' + $n + ' invited')
        } catch { Mig-Add $rep ('- collaborators: ' + $_.Exception.Message) }
    }

    # --- pages
    if ($o.pages -and $rp.has_pages) {
        try {
            $pg = Api-Call 'GET' ('repos/' + $S + '/pages') $null $tokS
            $null = Api-Call 'POST' ('repos/' + $D + '/pages') @{ source = @{ branch = [string]$pg.source.branch; path = [string]$pg.source.path } } $tokD
            Mig-Add $rep '- website (Pages): switched on'
        } catch { Mig-Add $rep ('- website (Pages): not switched on (' + $_.Exception.Message + ')') }
    }
    if ($rp.archived) { try { $null = Api-Call 'PATCH' ('repos/' + $D) @{ archived = $true } $tokD; Mig-Add $rep '- archived, like the original' } catch { } }
    Remove-Item -LiteralPath $mir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $tmp ($name + '.wiki.git')) -Recurse -Force -ErrorAction SilentlyContinue
}

function Get-MigOptions {
    $ex = 'skip'; if ($cmbMgExists.SelectedIndex -eq 1) { $ex = 'overwrite' }
    return @{
        wiki = $chkMgWiki.Checked; releases = $chkMgRel.Checked; labels = $chkMgLabels.Checked; issues = $chkMgIssues.Checked; prs = $chkMgPrs.Checked
        vars = $chkMgVars.Checked; collab = $chkMgCollab.Checked; pages = $chkMgPages.Checked; stars = $chkMgStars.Checked; gists = $chkMgGists.Checked
        private = $chkMgPriv.Checked; exists = $ex
    }
}
function Get-MigChecked {
    $out = @()
    foreach ($it in $lvMig.Items) { if ($it.Checked) { $out += $it.Tag } }
    return $out
}
function Describe-Plan($from, $to, $repos, $o) {
    $L = New-Object System.Collections.ArrayList
    [void]$L.Add("MIGRATION PLAN`r`n  from  $from`r`n  to    $to`r`n")
    $mb = 0; foreach ($r in $repos) { $mb += [int]$r.size }
    [void]$L.Add("Repositories: $($repos.Count)   (about " + [Math]::Round($mb / 1024, 1) + " MB of code)")
    foreach ($r in $repos) { $v = 'public'; if ($r.private) { $v = 'private' }; if ($o.private) { $v = 'private' }; [void]$L.Add('   - ' + $r.name + '  (' + $v + ')') }
    [void]$L.Add("`r`nCopied for every repository:")
    [void]$L.Add('   - all branches, tags and the complete commit history (dates and authors unchanged)')
    foreach ($pair in @(@('wiki', 'wiki'), @('releases', 'releases with their files'), @('labels', 'labels'), @('issues', 'issues and comments'), @('prs', 'pull requests, as closed records'), @('vars', 'Actions variables'), @('collab', 'collaborators (invitations are sent)'), @('pages', 'GitHub Pages setting'))) { if ($o[$pair[0]]) { [void]$L.Add('   - ' + $pair[1]) } }
    [void]$L.Add("`r`nFor the whole account:")
    if ($o.stars) { [void]$L.Add('   - starred repositories and followed users') }
    if ($o.gists) { [void]$L.Add('   - gists (current content)') }
    [void]$L.Add("`r`nIf a repository already exists on $to : " + $(if ($o.exists -eq 'skip') { 'it is skipped' } else { 'it is overwritten to match (force push)' }))
    [void]$L.Add("`r`nWHAT GITHUB DOES NOT ALLOW (so it is listed in the report instead):")
    [void]$L.Add('   - back-dating issues, comments, releases: they get today as their date, with the original date written inside')
    [void]$L.Add('   - secrets (values are never readable), webhooks, deploy keys, branch-protection rules, Projects, Discussions, Packages')
    [void]$L.Add('   - commit dates are preserved, but GitHub credits commits to whichever account owns the commit EMAIL:')
    [void]$L.Add("     add the old commit email to $to under Settings > Emails, or your contribution graph stays empty")
    return ($L -join "`r`n")
}
function Invoke-Migration($from, $to, $repos, $o) {
    Need-Gh
    $tokS = Get-AccToken $from; $tokD = Get-AccToken $to
    Must (Run-Cmd $script:Gh @('auth', 'setup-git')) 'Git credential setup'
    # quick checks first, so a problem shows up in seconds instead of hanging
    $wS = (Gh-As $tokS @('api', 'user', '--jq', '.login') $null).Out.Trim()
    $wD = (Gh-As $tokD @('api', 'user', '--jq', '.login') $null).Out.Trim()
    Write-Log ('Sign-ins found: old account = ' + $wS + ', new account = ' + $wD)
    if ($wS -ne $from) { throw ('The sign-in stored for "' + $from + '" belongs to "' + $wS + '". Sign that account in again on the Accounts page.') }
    if ($wD -ne $to) { throw ('The sign-in stored for "' + $to + '" belongs to "' + $wD + '". Sign that account in again on the Accounts page.') }
    if (@($repos).Count -gt 0) {
        $t1 = Git-As $tokS @('ls-remote', '--heads', ('https://github.com/' + $from + '/' + [string]@($repos)[0].name + '.git')) $null 60
        if ($t1.Code -ne 0) { throw ('git cannot read ' + $from + '/' + [string]@($repos)[0].name + ' with that sign-in: ' + (($t1.Err + ' ' + $t1.Out).Trim())) }
        Write-Log 'Download access to the old account works.'
    }
    New-Item -ItemType Directory -Force -Path $MigDir | Out-Null
    $stamp = Get-Date -Format 'yyyy-MM-dd_HHmmss'
    $tmp = Join-Path $TmpDir ('mig_' + $stamp)
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $rep = New-Object System.Collections.ArrayList
    [void]$rep.Add("# Migration report: $from -> $to`r`nStarted $((Get-Date).ToString('yyyy-MM-dd HH:mm'))`r`n")
    $i = 0; $ok = 0; $fail = 0
    foreach ($rp in $repos) {
        $i++
        Set-State ('Repository ' + $i + ' of ' + $repos.Count + ': ' + $rp.name)
        try { Migrate-One $rp $from $to $tokS $tokD $o $tmp $rep; $ok++ }
        catch {
            if ($_.Exception.Message -eq 'Cancelled') { Mig-Add $rep '- CANCELLED'; break }
            $fail++; Mig-Add $rep ('- FAILED: ' + $_.Exception.Message); Write-Log ('[' + $rp.name + '] FAILED: ' + $_.Exception.Message)
        }
    }
    if ($o.stars) {
        Mig-Add $rep "`r`n### Stars and following"
        try {
            $n = 0
            foreach ($st in (Api-List 'user/starred?per_page=100' $tokS)) { try { $null = Api-Call 'PUT' ('user/starred/' + $st.full_name) $null $tokD; $n++ } catch { }; Pump }
            Mig-Add $rep ('- starred repositories: ' + $n)
            $m = 0
            foreach ($fo in (Api-List 'user/following?per_page=100' $tokS)) { try { $null = Api-Call 'PUT' ('user/following/' + $fo.login) $null $tokD; $m++ } catch { }; Pump }
            Mig-Add $rep ('- followed users: ' + $m)
        } catch { Mig-Add $rep ('- stars / following: ' + $_.Exception.Message) }
    }
    if ($o.gists) {
        Mig-Add $rep "`r`n### Gists"
        try {
            $n = 0
            $stateFile = Join-Path $MigDir ('gists_' + $from + '_to_' + $to + '.txt')
            $doneG = @(); if (Test-Path -LiteralPath $stateFile) { $doneG = @(Get-Content -LiteralPath $stateFile) }
            foreach ($g in (Api-List 'gists?per_page=100' $tokS)) {
                if ($doneG -contains [string]$g.id) { continue }
                try {
                    $full = Api-Call 'GET' ('gists/' + $g.id) $null $tokS
                    $files = @{}
                    foreach ($pr in $full.files.PSObject.Properties) { $files[$pr.Name] = @{ content = [string]$pr.Value.content } }
                    $null = Api-Call 'POST' 'gists' @{ description = [string]$full.description; public = [bool]$full.public; files = $files } $tokD
                    Add-Content -LiteralPath $stateFile -Value ([string]$g.id)
                    $n++
                } catch { Mig-Add $rep ('- gist ' + $g.id + ': ' + $_.Exception.Message) }
                Sleep-Pump 1
            }
            Mig-Add $rep ('- gists copied: ' + $n + ' (their edit history is not kept; gists copied in an earlier run are skipped)')
        } catch { Mig-Add $rep ('- gists: ' + $_.Exception.Message) }
    }
    Mig-Add $rep "`r`n## Still to do by hand`r`n- Add your old commit email to $to (Settings > Emails) so the copied commits count for the new account.`r`n- Re-enter repository secrets and any webhooks / deploy keys.`r`n- Check branch protection, Projects, Discussions and Packages.`r`n- Update the git remote of local folders: git remote set-url origin https://github.com/$to/<repo>.git`r`n"
    Mig-Add $rep ("`r`nFinished: $ok repositories processed, $fail failed.")
    $file = Join-Path $MigDir ($stamp + '_' + $from + '-to-' + $to + '.md')
    [System.IO.File]::WriteAllText($file, ($rep -join "`r`n"), (New-Object System.Text.UTF8Encoding $false))
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Write-Log ('Migration finished: ' + $ok + ' done, ' + $fail + ' failed. Report: ' + $file)
    return $file
}

# ====================================================================
#  MORE GITHUB FEATURES
# ====================================================================
function Load-Owners {
    $keep = [string]$cmbOwner.SelectedItem
    $cmbOwner.Items.Clear(); [void]$cmbOwner.Items.Add('(me)')
    try { foreach ($ln in ((Run-Cmd $script:Gh @('api', 'user/orgs', '--jq', '.[].login')).Out -split "`n")) { if ($ln.Trim()) { [void]$cmbOwner.Items.Add($ln.Trim()) } } } catch { }
    $ix = $cmbOwner.Items.IndexOf($keep); if ($ix -lt 0) { $ix = 0 }
    $cmbOwner.SelectedIndex = $ix
}
function Sel-Repo {
    $t = Sel-Tag $lvRepos
    if (-not $t) { throw 'Select a repository in the list first.' }
    return $t
}
function Clone-RepoTo($full) {
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Choose the folder to put the repository in (a sub-folder is created)'
    if ($d.ShowDialog() -ne 'OK') { return }
    $dest = Join-Path $d.SelectedPath (($full -split '/')[-1])
    Must (Run-Cmd $script:Gh @('repo', 'clone', $full, $dest)) 'Clone'
    Write-Log ('Cloned to ' + $dest)
    Add-ProjectFromSource $dest
}
function Add-RepoMenu($text, [scriptblock]$sb) {
    $mi = $mnuRepo.Items.Add($text)
    $mi.ForeColor = $cText; $mi.BackColor = $cPanel
    $mi.Add_Click($sb)
}
function Refresh-Gists {
    Need-Auth
    Set-State 'Loading gists...'
    $items = Api-List 'gists?per_page=100' $null
    $rows = @()
    foreach ($g in $items) {
        $names = @($g.files.PSObject.Properties | ForEach-Object { $_.Name })
        $d = [string]$g.description; if (-not $d) { $d = ($names | Select-Object -First 1) }
        $vis = 'Secret'; if ($g.public) { $vis = 'Public' }
        $rows += [pscustomobject]@{ Cells = @($d, [string]$names.Count, $vis, (Fmt-Date $g.updated_at), [string]$g.id); Tag = $g; Color = $null }
    }
    Fill-List $lvGists $rows
    Set-State ($rows.Count.ToString() + ' gists.')
}
function Get-SetRepo {
    if ($script:setTarget) { return $script:setTarget }
    return (Need-Repo)
}
function Set-SectionUi {
    $i = $cmbSec.SelectedIndex
    $t = @(
        @('Refresh', 'Add / update...', 'Delete', '', 'Secrets are write-only: GitHub never shows their values. Workflows read them as secrets.NAME.'),
        @('Refresh', 'Add / update...', 'Delete', '', 'Variables hold non-secret settings your workflows can read as vars.NAME.'),
        @('Refresh', 'Invite...', 'Remove', '', 'People with direct access to this repository. Invitations go out by e-mail.'),
        @('Refresh', 'Enable...', 'Disable', 'Open site', 'GitHub Pages: publishes HTML/CSS/JS from a branch as a free website (public repositories on free accounts).'),
        @('Refresh', 'Protect branch', 'Remove protection', '', 'Protect the selected branch: no force-push, no deletion, and changes only through pull requests (private repositories need a paid plan).'),
        @('Refresh', 'Add...', 'Delete', '', 'Webhooks tell other services when something happens in this repository.'),
        @('Refresh', 'Add...', 'Delete', '', 'Deploy keys give a server read (or write) access to just this repository.')
    )
    $x = $t[$i]
    $btnSet1.Text = $x[0]; $btnSet2.Text = $x[1]; $btnSet3.Text = $x[2]
    $btnSet4.Text = $x[3]; $btnSet4.Visible = [bool]$x[3]
    $lblSecInfo.Text = $x[4]
}
function Refresh-Settings {
    $full = Get-SetRepo
    $lblSetRepo.Text = 'Settings for ' + $full
    Set-SectionUi
    Set-State 'Loading...'
    $rows = @()
    switch ($cmbSec.SelectedIndex) {
        0 { $r = Run-Cmd $script:Gh @('secret', 'list', '-R', $full, '--json', 'name,updatedAt'); foreach ($i in @(Parse-Json $r 'Listing secrets')) { $rows += [pscustomobject]@{ Cells = @([string]$i.name, '(hidden)', (Fmt-Date $i.updatedAt), ''); Tag = $i; Color = $null } } }
        1 { $r = Run-Cmd $script:Gh @('variable', 'list', '-R', $full, '--json', 'name,value,updatedAt'); foreach ($i in @(Parse-Json $r 'Listing variables')) { $rows += [pscustomobject]@{ Cells = @([string]$i.name, [string]$i.value, (Fmt-Date $i.updatedAt), ''); Tag = $i; Color = $null } } }
        2 { foreach ($i in (Api-List ('repos/' + $full + '/collaborators?per_page=100') $null)) { $rows += [pscustomobject]@{ Cells = @([string]$i.login, [string]$i.role_name, '', ''); Tag = $i; Color = $null } } }
        3 { try { $pg = Api-Call 'GET' ('repos/' + $full + '/pages') $null $null; $rows += [pscustomobject]@{ Cells = @([string]$pg.html_url, ('branch ' + $pg.source.branch + '  folder ' + $pg.source.path), [string]$pg.status, ''); Tag = $pg; Color = $cOk } } catch { $rows += [pscustomobject]@{ Cells = @('(website is not switched on)', '', '', ''); Tag = $null; Color = $cMuted } } }
        4 { foreach ($i in (Api-List ('repos/' + $full + '/branches?per_page=100') $null)) { $pr = 'not protected'; $col = $null; if ($i.protected) { $pr = 'PROTECTED'; $col = $cOk }; $rows += [pscustomobject]@{ Cells = @([string]$i.name, $pr, '', ''); Tag = $i; Color = $col } } }
        5 { foreach ($i in (Api-List ('repos/' + $full + '/hooks?per_page=100') $null)) { $rows += [pscustomobject]@{ Cells = @([string]$i.config.url, ('events: ' + ($i.events -join ', ')), $(if ($i.active) { 'active' } else { 'off' }), [string]$i.id); Tag = $i; Color = $null } } }
        6 { foreach ($i in (Api-List ('repos/' + $full + '/keys?per_page=100') $null)) { $rw = 'read-only'; if (-not $i.read_only) { $rw = 'read + write' }; $rows += [pscustomobject]@{ Cells = @([string]$i.title, $rw, (Fmt-Date $i.created_at), [string]$i.id); Tag = $i; Color = $null } } }
    }
    Fill-List $lvSet $rows
    Set-State ($full + ': ' + $rows.Count + ' entries.')
}
function Run-Search {
    Need-Auth
    $q = $txtExp.Text.Trim()
    $rows = @()
    switch ($cmbExp.SelectedIndex) {
        0 {
            if (-not $q) { throw 'Type what to search for.' }
            Set-State 'Searching...'
            $r = Run-Cmd $script:Gh @('search', 'repos', $q, '--limit', '40', '--json', 'fullName,description,stargazersCount,language,url,updatedAt,isFork')
            foreach ($i in @(Parse-Json $r 'Search')) { $rows += [pscustomobject]@{ Cells = @([string]$i.fullName, [string]$i.stargazersCount, [string]$i.language, [string]$i.description); Tag = [pscustomobject]@{ Kind = 'repo'; Full = [string]$i.fullName; Url = [string]$i.url }; Color = $null } }
        }
        1 {
            if (-not $q) { throw 'Type what to search for.' }
            Set-State 'Searching code...'
            $r = Run-Cmd $script:Gh @('search', 'code', $q, '--limit', '30', '--json', 'path,repository,url')
            foreach ($i in @(Parse-Json $r 'Search')) { $rows += [pscustomobject]@{ Cells = @([string]$i.repository.nameWithOwner, 'code', '', [string]$i.path); Tag = [pscustomobject]@{ Kind = 'code'; Full = [string]$i.repository.nameWithOwner; Url = [string]$i.url }; Color = $null } }
        }
        2 {
            Set-State 'Loading notifications...'
            foreach ($n in (Api-List 'notifications?per_page=50' $null)) {
                $u = [string]$n.subject.url
                $web = 'https://github.com/' + [string]$n.repository.full_name
                if ($u -match 'repos/([^/]+/[^/]+)/(issues|pulls)/(\d+)') { $kind = 'issues'; if ($Matches[2] -eq 'pulls') { $kind = 'pull' }; $web = 'https://github.com/' + $Matches[1] + '/' + $kind + '/' + $Matches[3] }
                $rows += [pscustomobject]@{ Cells = @([string]$n.repository.full_name, [string]$n.subject.type, [string]$n.reason, [string]$n.subject.title); Tag = [pscustomobject]@{ Kind = 'note'; Full = [string]$n.repository.full_name; Url = $web }; Color = $null }
            }
        }
    }
    Fill-List $lvExp $rows
    Set-State ($rows.Count.ToString() + ' results.')
}
function Pick-Workflow($full) {
    $r = Run-Cmd $script:Gh @('workflow', 'list', '-R', $full, '--all', '--json', 'id,name,path,state')
    $wfs = @(Parse-Json $r 'Listing workflows')
    if ($wfs.Count -eq 0) { throw 'This repository has no workflows yet.' }
    return ,$wfs
}
function Cherry-Rows($lines) { return $lines }

# ---------------- events: top area ----------------
foreach ($pgIdx in 0..17) { $idx = $pgIdx; $tabBtns[$idx].Add_Click({ if ($idx -eq 7) { $script:setTarget = '' }; Show-Page $idx }.GetNewClosure()) }

$cmbProj.Add_SelectedIndexChanged({
    if ($script:suspend -or $cmbProj.SelectedIndex -lt 0) { return }
    Save-FormToProject
    $script:cur = $script:projects[$cmbProj.SelectedIndex]
    Load-ProjectToForm
    $script:setTarget = ''
    Ensure-ProjectAccount
    $script:loaded = @{}
    Save-Projects
    Show-Page $script:page
})
$btnAddFolder.Add_Click({
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Choose your project folder'
    if ($d.ShowDialog() -eq 'OK') { Add-ProjectFromSource $d.SelectedPath }
})
$btnAddZip.Add_Click({
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Filter = 'Project ZIP (*.zip)|*.zip|All files|*.*'
    if ($d.ShowDialog() -eq 'OK') { Add-ProjectFromSource $d.FileName }
})
$btnRemove.Add_Click({
    if (-not $script:cur) { return }
    if (-not (Confirm-Box ('Remove "' + $script:cur.name + "`" from GitDock?`n`nYour files and the GitHub repository stay untouched.") 'GitDock')) { return }
    [void]$script:projects.Remove($script:cur)
    $script:cur = $null
    Refresh-ProjCombo
    Save-Projects
})
$btnInstall.Add_Click({ try { Install-Tools } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } })
$btnSign.Add_Click({ try { Sign-In } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } })
$btnCheck.Add_Click({ try { Update-Status; Refresh-Branch; Write-Log 'Checked again.' } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } })
$form.Add_Activated({
    if (-not $script:busy -and -not $script:signing -and ((Get-Date) - $script:lastCheck).TotalSeconds -gt 8) { try { Update-Status } catch {} }
})

# ---------------- events: commit & build page ----------------
$btnSrcFolder.Add_Click({
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Choose your project folder'
    if ($d.ShowDialog() -eq 'OK') { Source-Chosen $d.SelectedPath }
})
$btnSrcZip.Add_Click({
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Filter = 'Project ZIP (*.zip)|*.zip|All files|*.*'
    if ($d.ShowDialog() -eq 'OK') { Source-Chosen $d.FileName }
})
$btnLogo.Add_Click({
    $d = New-Object System.Windows.Forms.OpenFileDialog
    $d.Filter = 'Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files|*.*'
    if ($d.ShowDialog() -eq 'OK') { $txtLogo.Text = $d.FileName; Show-Preview $d.FileName }
})
$txtLogo.Add_Leave({ Show-Preview $txtLogo.Text.Trim() })
$cmbType.Add_SelectedIndexChanged({ Apply-TypeState; Update-GoText })
$chkBuild.Add_CheckedChanged({ if ($chkBuild.Checked) { $chkUpload.Checked = $true }; Update-GoText })
$chkUpload.Add_CheckedChanged({ if (-not $chkUpload.Checked) { $chkBuild.Checked = $false }; Update-GoText })
$btnBuild.Add_Click({
    if ($script:busy) { $script:cancel = $true; Write-Log 'Cancelling...'; return }
    Start-Build
})
$btnKey.Add_Click({ Invoke-Safe {
    if (-not $script:cur) { throw 'Add a project first.' }
    Save-FormToProject
    if (-not $script:Keytool) { Detect-Tools }
    if (-not $script:Keytool) { throw 'Java''s keytool was not found. Install a JDK (for example: winget install EclipseAdoptium.Temurin.17.JDK) or Android Studio, then try again.' }
    $dir = Get-RepoDir $script:cur
    if (-not $dir) { throw 'Choose the project first.' }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $rel = 'debug.keystore'
    if (Test-Path -LiteralPath (Join-Path $dir 'app')) { $rel = 'app\debug.keystore' }
    $ks = Join-Path $dir $rel
    if (Test-Path -LiteralPath $ks) { Write-Log ('A signing key already exists: ' + $ks); return }
    $r = Run-Cmd $script:Keytool @('-genkeypair', '-v', '-keystore', $ks, '-storepass', 'android', '-alias', 'androiddebugkey', '-keypass', 'android', '-keyalg', 'RSA', '-keysize', '2048', '-validity', '10000', '-dname', 'CN=Android Debug,O=Android,C=US')
    Must $r 'keytool'
    Write-Log ('Signing key created: ' + $ks)
    Write-Log 'It gets committed with your project; GitHub builds will use it, so every new APK installs over the old one.'
} })

# ---------------- events: right column ----------------
$btnFolder.Add_Click({
    if ($script:lastApk -and (Test-Path -LiteralPath $script:lastApk)) { Start-Process explorer.exe ('/select,"' + $script:lastApk + '"') }
    elseif ($script:lastOut -and (Test-Path -LiteralPath $script:lastOut)) { Start-Process explorer.exe ('"' + $script:lastOut + '"') }
    else { New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null; Start-Process explorer.exe ('"' + $OutRoot + '"') }
})
$btnCopy.Add_Click({ if ($logBox.Text) { [System.Windows.Forms.Clipboard]::SetText($logBox.Text) }; Set-State 'Log copied to clipboard.' })
$btnAdb.Add_Click({ Invoke-Safe {
    if (-not $script:lastApk) { return }
    $d = Run-Cmd $script:Adb @('devices')
    if (@($d.Out -split "`n" | Where-Object { $_ -match "`tdevice" }).Count -eq 0) {
        Write-Log 'No phone found. Enable USB debugging, plug it in and accept the prompt on the phone.'; return
    }
    Write-Log 'Installing on the connected device...'
    $r = Run-Cmd $script:Adb @('install', '-r', $script:lastApk)
    $t = ($r.Out + $r.Err).Trim()
    Write-Log $t
    if ($t -match 'UPDATE_INCOMPATIBLE|signatures do not match') { Write-Log 'The old app was signed with a different key. Uninstall it once, then install again.' }
} })

# ---------------- events: repositories ----------------
$btnRpRefresh.Add_Click({ Invoke-Safe { Refresh-Repos } })
$btnRpNew.Add_Click({ Invoke-Safe {
    Need-Auth
    $def = ''
    if ($script:cur) { $def = (([string]$script:cur.repo) -split '/')[-1] }
    $n = Ask-Input 'New repository' 'Name of the new GitHub repository:' $def $false
    if (-not $n) { return }
    $n = $n.Trim()
    if ($n -notmatch '^[A-Za-z0-9._-]+$') { throw 'Use only letters, numbers, dot, dash and underscore.' }
    $vis = '--public'
    if (Confirm-Box ('Make "' + $n + "`" private?`n`nYes = private, No = public.") 'GitDock') { $vis = '--private' }
    Must (Run-Cmd $script:Gh @('repo', 'create', $n, $vis)) 'Create repository'
    Write-Log ('Created ' + $script:Auth.Login + '/' + $n + '.')
    Refresh-Repos
} })
$btnRpClone.Add_Click({ Invoke-Safe {
    Need-Auth
    $t = Sel-Tag $lvRepos
    if (-not $t) { throw 'Select a repository in the list first.' }
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Choose the folder to put the repository in (a sub-folder is created)'
    if ($d.ShowDialog() -ne 'OK') { return }
    $leaf = (([string]$t.nameWithOwner) -split '/')[-1]
    $dest = Join-Path $d.SelectedPath $leaf
    if (Test-Path -LiteralPath $dest) { throw ($dest + ' already exists.') }
    Set-State 'Cloning...'
    Must (Run-Cmd $script:Gh @('repo', 'clone', [string]$t.nameWithOwner, $dest)) 'Clone'
    Write-Log ('Cloned to ' + $dest)
    Save-FormToProject
    $p = New-Proj (Unique-Name $leaf)
    $p.source = $dest; $p.repo = [string]$t.nameWithOwner
    Init-FromSource $p
    [void]$script:projects.Add($p)
    $script:cur = $p
    Refresh-ProjCombo
    Save-Projects
    Show-Page 0
} })
$btnRpUse.Add_Click({ Invoke-Safe {
    $t = Sel-Tag $lvRepos
    if (-not $t) { throw 'Select a repository in the list first.' }
    if (-not $script:cur) { throw 'Add a project first.' }
    $txtRepo.Text = [string]$t.nameWithOwner
    Save-Projects
    Write-Log ('This project now points at ' + $t.nameWithOwner + '.')
} })
$btnRpOpen.Add_Click({
    $t = Sel-Tag $lvRepos
    if ($t) { Start-Process ([string]$t.url) }
})
$btnRpVis.Add_Click({ Invoke-Safe {
    Need-Auth
    $t = Sel-Tag $lvRepos
    if (-not $t) { throw 'Select a repository in the list first.' }
    $to = 'private'; if ($t.isPrivate) { $to = 'public' }
    $warn = "Make $($t.nameWithOwner) $to ?"
    if ($to -eq 'public') { $warn += "`n`nAnyone on the internet will be able to see all of its code and history." }
    if (-not (Confirm-Box $warn 'GitDock - change visibility')) { return }
    Must (Run-Cmd $script:Gh @('repo', 'edit', [string]$t.nameWithOwner, '--visibility', $to, '--accept-visibility-change-consequences')) 'Change visibility'
    Write-Log ($t.nameWithOwner + ' is now ' + $to + '.')
    Refresh-Repos
} })
$btnRpDel.Add_Click({ Invoke-Safe {
    Need-Auth
    $t = Sel-Tag $lvRepos
    if (-not $t) { throw 'Select a repository in the list first.' }
    $name = [string]$t.nameWithOwner
    $typed = Ask-Input 'Delete repository' ("This permanently deletes $name from GitHub, including its history and releases. It cannot be undone.`n`nType the full name to confirm:") '' $false
    if ($typed -ne $name) { Write-Log 'The name did not match - nothing was deleted.'; return }
    $r = Run-Cmd $script:Gh @('repo', 'delete', $name, '--yes')
    if ($r.Code -ne 0) {
        if ((($r.Err + ' ' + $r.Out)) -match 'delete_repo') {
            if (Confirm-Box 'GitHub needs one more permission (delete_repo) for this. Open the sign-in window to grant it?' 'GitDock') {
                Run-GhWindow 'auth refresh --hostname github.com --scopes delete_repo'
                Write-Log 'Permission updated - press Delete again.'
            }
            return
        }
        Must $r 'Delete'
    }
    Write-Log ('Deleted ' + $name + '.')
    Refresh-Repos
} })

# ---------------- events: actions ----------------
$btnRunRefresh.Add_Click({ Invoke-Safe { Refresh-Runs } })
$btnRunRerun.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run first.' }
    Must (Run-Cmd $script:Gh @('run', 'rerun', [string]$t.databaseId, '-R', $full)) 'Re-run'
    Write-Log ('Run #' + $t.number + ' restarted.')
    Refresh-Runs
} })
$btnRunCancel.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run first.' }
    Must (Run-Cmd $script:Gh @('run', 'cancel', [string]$t.databaseId, '-R', $full)) 'Cancel'
    Write-Log ('Run #' + $t.number + ' cancelled.')
    Refresh-Runs
} })
$btnRunDl.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run first.' }
    $dest = Join-Path (Join-Path $OutRoot (Safe-Name (($full -split '/')[-1]))) ('run-' + $t.number)
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    Set-State 'Downloading...'
    $r = Run-Cmd $script:Gh @('run', 'download', [string]$t.databaseId, '-R', $full, '-D', $dest)
    if ($r.Code -ne 0 -and (($r.Err + ' ' + $r.Out) -match 'no valid artifacts|no artifact')) { Write-Log 'That run has no downloadable files.'; return }
    Must $r 'Download'
    Write-Log ('Saved to ' + $dest)
    Start-Process explorer.exe ('"' + $dest + '"')
} })
$btnRunLog.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run first.' }
    Set-State 'Reading the log...'
    $lg = Run-Cmd $script:Gh @('run', 'view', [string]$t.databaseId, '-R', $full, '--log-failed')
    $lines = @(Get-FailLines ($lg.Out + "`n" + $lg.Err))
    if ($lines.Count -eq 0) { Write-Log 'No failed steps found in that run.'; return }
    Write-Log ('Key lines from run #' + $t.number + ':')
    foreach ($l in $lines) { Write-Log ('   ' + $l.Trim()) }
} })
$btnRunOpen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRuns
    if ($t) { Start-Process ('https://github.com/' + $full + '/actions/runs/' + $t.databaseId) } else { Start-Process ('https://github.com/' + $full + '/actions') }
} })

# ---------------- events: releases ----------------
$btnRelRefresh.Add_Click({ Invoke-Safe { Refresh-Releases } })
$btnRelDl.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRel
    if (-not $t) { throw 'Select a release first.' }
    $dest = Join-Path (Join-Path $OutRoot (Safe-Name (($full -split '/')[-1]))) ('release-' + (Safe-Name $t.tagName))
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Set-State 'Downloading...'
    Must (Run-Cmd $script:Gh @('release', 'download', [string]$t.tagName, '-R', $full, '-D', $dest, '--clobber')) 'Download'
    Write-Log ('Saved to ' + $dest)
    Start-Process explorer.exe ('"' + $dest + '"')
} })
$btnRelDel.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRel
    if (-not $t) { throw 'Select a release first.' }
    if (-not (Confirm-Box ('Delete release "' + $t.tagName + "`" (and its tag) from $full ?") 'GitDock')) { return }
    Must (Run-Cmd $script:Gh @('release', 'delete', [string]$t.tagName, '-R', $full, '--yes', '--cleanup-tag')) 'Delete release'
    Write-Log ('Deleted release ' + $t.tagName + '.')
    Refresh-Releases
} })
$btnRelClean.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $k = Ask-Input 'Clean old builds' 'How many of the newest build-<number> releases should be kept?' '3' $false
    if (-not $k) { return }
    if ($k -notmatch '^\d+$') { throw 'Please type a number.' }
    $keep = [int]$k
    $r = Run-Cmd $script:Gh @('release', 'list', '-R', $full, '--limit', '300', '--json', 'tagName')
    $all = @(Parse-Json $r 'Listing releases')
    $builds = @($all | Where-Object { $_.tagName -match '^build-\d+$' } | Sort-Object -Property @{ Expression = { [int](([string]$_.tagName) -replace '\D', '') }; Descending = $true })
    if ($builds.Count -le $keep) { Write-Log ('Only ' + $builds.Count + ' build releases exist - nothing to delete.'); return }
    $old = @($builds | Select-Object -Skip $keep)
    if (-not (Confirm-Box ('Delete ' + $old.Count + " old build releases (and their tags) from $full ?`n`nThe newest $keep stay.") 'GitDock')) { return }
    foreach ($o in $old) {
        Set-State ('Deleting ' + $o.tagName + '...')
        $d = Run-Cmd $script:Gh @('release', 'delete', [string]$o.tagName, '-R', $full, '--yes', '--cleanup-tag')
        if ($d.Code -ne 0) { Write-Log ('Could not delete ' + $o.tagName + ': ' + (($d.Err + ' ' + $d.Out).Trim())) }
    }
    Write-Log ('Deleted ' + $old.Count + ' old build releases.')
    Refresh-Releases
} })
$btnRelOpen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvRel
    if ($t) { Start-Process ('https://github.com/' + $full + '/releases/tag/' + [uri]::EscapeDataString([string]$t.tagName)) } else { Start-Process ('https://github.com/' + $full + '/releases') }
} })

# ---------------- events: issues & pull requests ----------------
$cmbKind.Add_SelectedIndexChanged({ if (-not $script:suspend) { Invoke-Safe { Refresh-Issues } } })
$cmbState.Add_SelectedIndexChanged({ if (-not $script:suspend) { Invoke-Safe { Refresh-Issues } } })
$btnIsRefresh.Add_Click({ Invoke-Safe { Refresh-Issues } })
$btnIsOpen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvIssues
    $seg = 'issues'; if ($cmbKind.SelectedIndex -eq 1) { $seg = 'pull' }
    if ($t) { Start-Process ('https://github.com/' + $full + '/' + $seg + '/' + $t.number) }
    else { if ($cmbKind.SelectedIndex -eq 1) { Start-Process ('https://github.com/' + $full + '/pulls') } else { Start-Process ('https://github.com/' + $full + '/issues') } }
} })
$btnIsNew.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $title = Ask-Input 'New issue' 'Issue title:' '' $false
    if (-not $title) { return }
    $body = Ask-Input 'New issue' 'Description (optional):' '' $true
    if ($null -eq $body) { return }
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf $body
    $r = Run-Cmd $script:Gh @('issue', 'create', '-R', $full, '--title', $title.Trim(), '--body-file', $bf)
    Must $r 'Create issue'
    Write-Log ('Issue created: ' + $r.Out.Trim())
    $script:suspend = $true; $cmbKind.SelectedIndex = 0; $script:suspend = $false
    Refresh-Issues
} })
$btnIsPr.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    $branch = Get-Branch $dir
    $base = (Run-Cmd $script:Gh @('repo', 'view', $full, '--json', 'defaultBranchRef', '--jq', '.defaultBranchRef.name')).Out.Trim()
    if (-not $base) { $base = 'main' }
    if ($branch -eq $base) { throw ('You are on ' + $base + '. Create or switch to another branch in the History tab first, commit there, then open a pull request.') }
    $title = Ask-Input 'New pull request' ('Title for the pull request  (' + $branch + ' -> ' + $base + '):') '' $false
    if (-not $title) { return }
    $body = Ask-Input 'New pull request' 'Description (optional):' '' $true
    if ($null -eq $body) { return }
    Set-State 'Pushing the branch...'
    Must (Run-Cmd $script:Git @('push', '-u', 'origin', 'HEAD') $dir) 'git push'
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf $body
    $r = Run-Cmd $script:Gh @('pr', 'create', '-R', $full, '--head', $branch, '--base', $base, '--title', $title.Trim(), '--body-file', $bf)
    Must $r 'Create pull request'
    Write-Log ('Pull request created: ' + $r.Out.Trim())
    $script:suspend = $true; $cmbKind.SelectedIndex = 1; $script:suspend = $false
    Refresh-Issues
} })
$btnIsCom.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select an item first.' }
    $txt = Ask-Input 'Comment' ('Comment on #' + $t.number + ':') '' $true
    if (-not $txt) { return }
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf $txt
    $kind = 'issue'; if ($cmbKind.SelectedIndex -eq 1) { $kind = 'pr' }
    Must (Run-Cmd $script:Gh @($kind, 'comment', [string]$t.number, '-R', $full, '--body-file', $bf)) 'Comment'
    Write-Log ('Comment added to #' + $t.number + '.')
} })
$btnIsClose.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select an item first.' }
    $kind = 'issue'; if ($cmbKind.SelectedIndex -eq 1) { $kind = 'pr' }
    Must (Run-Cmd $script:Gh @($kind, 'close', [string]$t.number, '-R', $full)) 'Close'
    Write-Log ('#' + $t.number + ' closed.')
    Refresh-Issues
} })
$btnIsReopen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select an item first.' }
    $kind = 'issue'; if ($cmbKind.SelectedIndex -eq 1) { $kind = 'pr' }
    Must (Run-Cmd $script:Gh @($kind, 'reopen', [string]$t.number, '-R', $full)) 'Reopen'
    Write-Log ('#' + $t.number + ' reopened.')
    Refresh-Issues
} })
$btnIsMerge.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    if ($cmbKind.SelectedIndex -ne 1) { throw 'Switch the list to "Pull requests" and select one first.' }
    $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select a pull request first.' }
    $v = Ask-Form ('Merge pull request #' + $t.number) @(
        @{ Key = 'how'; Label = [string]$t.title; Type = 'combo'; Items = @('Squash and merge (one tidy commit)', 'Merge commit (keep every commit)', 'Rebase and merge (straight line)') },
        @{ Key = 'del'; Label = 'Delete the branch afterwards'; Type = 'check'; Default = $true }) 'Merge'
    if (-not $v) { return }
    $flag = @('--squash', '--merge', '--rebase')[$v.howIndex]
    $a = @('pr', 'merge', [string]$t.number, '-R', $full, $flag)
    if ($v.del) { $a += '--delete-branch' }
    Must (Run-Cmd $script:Gh $a) 'Merge'
    Write-Log ('Pull request #' + $t.number + ' merged.')
    Refresh-Issues
} })

# ---------------- events: history & branches ----------------
$btnHiRefresh.Add_Click({ Invoke-Safe { Refresh-History } })
$btnHiStatus.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $r = Run-Cmd $script:Git @('status', '-sb') $dir
    Write-Log 'Status:'
    Log-Out $r
} })
$btnHiFetch.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    Must (Run-Cmd $script:Git @('fetch', '--all', '--prune') $dir) 'Fetch'
    Write-Log 'Fetched the latest from GitHub.'
    Refresh-History
} })
$btnHiPull.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    Set-State 'Pulling...'
    $r = Run-Cmd $script:Git @('pull', '--rebase') $dir
    if ($r.Code -ne 0) {
        $null = Run-Cmd $script:Git @('rebase', '--abort') $dir
        throw ('Pull failed (nothing was changed): ' + (($r.Err + ' ' + $r.Out).Trim()))
    }
    Log-Out $r
    Refresh-History
} })
$btnHiPush.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    Set-State 'Pushing...'
    $r = Run-Cmd $script:Git @('push', '-u', 'origin', 'HEAD') $dir
    Must $r 'Push'
    Write-Log 'Pushed.'
    Log-Out $r
    Refresh-History
} })
$btnHiUndo.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    if (-not (Confirm-Box "Take back the last commit?`n`nAll your file changes stay in place; only the commit is undone. If it was already pushed, GitHub keeps it until you push again." 'GitDock - undo last commit')) { return }
    Must (Run-Cmd $script:Git @('reset', '--soft', 'HEAD~1') $dir) 'Undo'
    Write-Log 'Last commit undone (your changes are kept).'
    Refresh-History
} })
$btnBrCo.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $b = [string]$cmbBranch.SelectedItem
    if (-not $b) { throw 'Choose a branch in the box first.' }
    Must (Run-Cmd $script:Git @('checkout', $b) $dir) 'Checkout'
    Write-Log ('Switched to ' + $b + '.')
    Refresh-History; Refresh-Branch
} })
$btnBrNew.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $n = Ask-Input 'New branch' 'Name of the new branch (created from where you are now):' '' $false
    if (-not $n) { return }
    $n = $n.Trim()
    if ($n -notmatch '^[A-Za-z0-9._/-]+$') { throw 'Use only letters, numbers, dot, dash, underscore and slash.' }
    Must (Run-Cmd $script:Git @('checkout', '-b', $n) $dir) 'Create branch'
    Write-Log ('Created and switched to ' + $n + '.')
    Refresh-History; Refresh-Branch
} })
$btnBrMerge.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $b = [string]$cmbBranch.SelectedItem
    $cur = Get-Branch $dir
    if (-not $b) { throw 'Choose a branch in the box first.' }
    if ($b -eq $cur) { throw 'Choose a different branch than the one you are on.' }
    if (-not (Confirm-Box ('Merge ' + $b + ' into ' + $cur + '?') 'GitDock - merge')) { return }
    $r = Run-Cmd $script:Git @('merge', $b, '--no-edit') $dir
    if ($r.Code -ne 0) {
        $null = Run-Cmd $script:Git @('merge', '--abort') $dir
        throw ('Merge had conflicts and was cancelled (nothing changed). Resolve it in your editor or with git. ' + (($r.Err + ' ' + $r.Out).Trim()))
    }
    Write-Log ('Merged ' + $b + ' into ' + $cur + '.')
    Refresh-History
} })
$btnBrDel.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $b = [string]$cmbBranch.SelectedItem
    $cur = Get-Branch $dir
    if (-not $b) { throw 'Choose a branch in the box first.' }
    if ($b -eq $cur) { throw 'You cannot delete the branch you are on.' }
    if (-not (Confirm-Box ('Delete the local branch ' + $b + '?') 'GitDock - delete branch')) { return }
    Must (Run-Cmd $script:Git @('branch', '-d', $b) $dir) 'Delete branch (git refuses if it is not merged yet)'
    Write-Log ('Deleted branch ' + $b + '.')
    Refresh-History
} })

$form.Add_FormClosing({
    $script:cancel = $true
    try { Save-Projects } catch { }
})
$form.Add_Shown({
    Write-Log 'Welcome! Add a project folder or ZIP, then press the big button.'
    if ($script:importNote) { Write-Log $script:importNote }
    Set-State 'Checking tools...'
    try { Update-Status } catch { Write-Log ('ERROR: ' + $_.Exception.Message) }
    try { Refresh-Branch } catch { }
    Set-State 'Ready.'
})

# ======================================================================
#  NEW EVENTS
# ======================================================================
$lblChip.Add_Click({ Show-Page 9 })

# ---------------- accounts ----------------
$btnAcRefresh.Add_Click({ try { Update-Status; Refresh-Accounts } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } })
$btnAcAdd.Add_Click({ Invoke-Safe {
    Need-Gh
    Write-Log 'Adding another account. In the browser page that opens, make sure you are signed in to the NEW account on github.com (a private/incognito window is the easiest way).'
    $script:signing = $true
    try { Run-GhWindow ('auth login --hostname github.com --git-protocol https --web --scopes "' + $script:ReqScopes + '"') } finally { $script:signing = $false }
    Update-Status; Refresh-Accounts
    if ($script:Auth) { Write-Log ('Now using ' + $script:Auth.Login + '.') }
} })
$btnAcSwitch.Add_Click({ Invoke-Safe {
    Need-Gh
    $u = Sel-Tag $lvAcc
    if (-not $u) { throw 'Select an account in the list first.' }
    Switch-Account ([string]$u); Update-Status; Refresh-Accounts
    Write-Log ('Now using ' + $u + '.')
} })
$btnAcProj.Add_Click({ Invoke-Safe {
    Need-Gh
    $u = Sel-Tag $lvAcc
    if (-not $u) { throw 'Select an account in the list first.' }
    if (-not $script:cur) { throw 'Add a project first.' }
    $script:cur.account = [string]$u; Save-Projects
    Switch-Account ([string]$u); Update-Status; Refresh-Accounts
    Write-Log ('"' + $script:cur.name + '" will always use the account ' + $u + '.')
} })
$btnAcOut.Add_Click({ Invoke-Safe {
    Need-Gh
    $u = Sel-Tag $lvAcc
    if (-not $u) { throw 'Select an account in the list first.' }
    if (-not (Confirm-Box ('Sign out of ' + $u + ' on this PC?' + "`n`nYour GitHub account and its repositories are not affected.") 'GitDock')) { return }
    Must (Run-Cmd $script:Gh @('auth', 'logout', '--hostname', 'github.com', '--user', [string]$u)) 'Sign out'
    $script:Auth = $null; Update-Status; Refresh-Accounts
    Write-Log ('Signed out of ' + $u + '.')
} })
$btnAcOpen.Add_Click({ $u = Sel-Tag $lvAcc; if ($u) { Open-Web ('https://github.com/' + $u) } })

# ---------------- repositories: more actions ----------------
$cmbOwner.Add_SelectedIndexChanged({ if ($script:suspend) { return }; if ($script:Auth) { Invoke-Safe { Refresh-Repos } } })
$btnRpFork.Add_Click({ Invoke-Safe {
    Need-Auth
    $v = Ask-Input 'Fork a repository' 'Repository to fork (owner/name, or paste its GitHub link):' '' $false
    if (-not $v) { return }
    $spec = Parse-RepoSpec $v
    Must (Run-Cmd $script:Gh @('repo', 'fork', $spec, '--clone=false')) 'Fork'
    Write-Log ('Forked ' + $spec + ' into your account.')
    Refresh-Repos
} })
$btnRpSync.Add_Click({ Invoke-Safe {
    Need-Auth; $t = Sel-Repo
    Must (Run-Cmd $script:Gh @('repo', 'sync', [string]$t.nameWithOwner)) 'Sync fork'
    Write-Log ($t.nameWithOwner + ' is now up to date with the repository it was forked from.')
} })
$btnRpRename.Add_Click({ Invoke-Safe {
    Need-Auth; $t = Sel-Repo
    $new = Ask-Input 'Rename repository' ('New name for ' + $t.nameWithOwner + ':') (([string]$t.nameWithOwner -split '/')[-1]) $false
    if (-not $new) { return }
    if ($new.Trim() -notmatch '^[A-Za-z0-9._-]+$') { throw 'Use only letters, numbers, dot, dash and underscore.' }
    Must (Run-Cmd $script:Gh @('repo', 'rename', $new.Trim(), '-R', [string]$t.nameWithOwner, '--yes')) 'Rename'
    Write-Log 'Renamed. (Folders that still point to the old address keep working: GitHub redirects.)'
    Refresh-Repos
} })
$btnRpDesc.Add_Click({ Invoke-Safe {
    Need-Auth; $t = Sel-Repo; $full = [string]$t.nameWithOwner
    $d = Parse-Json (Run-Cmd $script:Gh @('repo', 'view', $full, '--json', 'description,homepageUrl,repositoryTopics')) 'Reading repository'
    $topics = (@($d.repositoryTopics | ForEach-Object { if ($_.name) { $_.name } else { $_.topic.name } }) -join ', ')
    $v = Ask-Form ('Edit ' + $full) @(
        @{ Key = 'desc'; Label = 'Description'; Default = [string]$d.description },
        @{ Key = 'home'; Label = 'Website'; Default = [string]$d.homepageUrl },
        @{ Key = 'topics'; Label = 'Topics (comma separated)'; Default = $topics }) 'Save'
    if (-not $v) { return }
    Must (Run-Cmd $script:Gh @('repo', 'edit', $full, '--description', $v.desc, '--homepage', $v.home)) 'Edit'
    $names = @($v.topics -split '[,\s]+' | Where-Object { $_ } | ForEach-Object { $_.ToLower() })
    $null = Api-Call 'PUT' ('repos/' + $full + '/topics') @{ names = $names } $null
    Write-Log 'Saved.'; Refresh-Repos
} })
$btnRpArch.Add_Click({ Invoke-Safe {
    Need-Auth; $t = Sel-Repo; $full = [string]$t.nameWithOwner
    $to = -not [bool]$t.isArchived
    $q = 'Archive ' + $full + "?`n`nIt becomes read-only (you can undo this)."; if (-not $to) { $q = 'Bring ' + $full + ' back from the archive?' }
    if (-not (Confirm-Box $q 'GitDock')) { return }
    $null = Api-Call 'PATCH' ('repos/' + $full) @{ archived = $to } $null
    Write-Log ($full + $(if ($to) { ' archived.' } else { ' is active again.' }))
    Refresh-Repos
} })
$btnRpStar.Add_Click({ Invoke-Safe { Need-Auth; $t = Sel-Repo; $null = Api-Call 'PUT' ('user/starred/' + $t.nameWithOwner) $null $null; Write-Log ('Starred ' + $t.nameWithOwner + '.') } })
$btnRpMore.Add_Click({ $mnuRepo.Show($btnRpMore, (New-Object System.Drawing.Point(0, $btnRpMore.Height))) })
Add-RepoMenu 'Open on GitHub' { try { $t = Sel-Repo; Open-Web ([string]$t.url) } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } }
Add-RepoMenu 'Settings, secrets, access, website...' { try { $t = Sel-Repo; $script:setTarget = [string]$t.nameWithOwner; $script:loaded[7] = $false; Show-Page 7 } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } }
Add-RepoMenu 'Unstar' { Invoke-Safe { Need-Auth; $t = Sel-Repo; $null = Api-Call 'DELETE' ('user/starred/' + $t.nameWithOwner) $null $null; Write-Log ('Unstarred ' + $t.nameWithOwner + '.') } }
Add-RepoMenu 'Watch (get notifications)' { Invoke-Safe { Need-Auth; $t = Sel-Repo; $null = Api-Call 'PUT' ('repos/' + $t.nameWithOwner + '/subscription') @{ subscribed = $true } $null; Write-Log ('Watching ' + $t.nameWithOwner + '.') } }
Add-RepoMenu 'Stop watching' { Invoke-Safe { Need-Auth; $t = Sel-Repo; $null = Api-Call 'DELETE' ('repos/' + $t.nameWithOwner + '/subscription') $null $null; Write-Log ('Stopped watching ' + $t.nameWithOwner + '.') } }
Add-RepoMenu 'Change default branch...' { Invoke-Safe {
    Need-Auth; $t = Sel-Repo
    $b = Ask-Input 'Default branch' ('Name of the branch that should become the default of ' + $t.nameWithOwner + ':') 'main' $false
    if (-not $b) { return }
    $null = Api-Call 'PATCH' ('repos/' + $t.nameWithOwner) @{ default_branch = $b.Trim() } $null
    Write-Log ('Default branch is now ' + $b.Trim() + '.')
} }
Add-RepoMenu 'Transfer ownership...' { Invoke-Safe {
    Need-Auth; $t = Sel-Repo; $full = [string]$t.nameWithOwner
    $nu = Ask-Input 'Transfer ownership' ('Give ' + $full + ' to which GitHub user or organization?') '' $false
    if (-not $nu) { return }
    if (-not (Confirm-Box ('Transfer ' + $full + ' to ' + $nu.Trim() + '?' + "`n`nThey have to accept it. After that you may lose access.") 'GitDock')) { return }
    $null = Api-Call 'POST' ('repos/' + $full + '/transfer') @{ new_owner = $nu.Trim() } $null
    Write-Log ('Transfer to ' + $nu.Trim() + ' requested.')
} }
Add-RepoMenu 'Copy clone link' { try { $t = Sel-Repo; [System.Windows.Forms.Clipboard]::SetText([string]$t.url + '.git'); Set-State 'Link copied.' } catch { Write-Log ('ERROR: ' + $_.Exception.Message) } }
Add-RepoMenu 'Backup (full mirror) to a folder...' { Invoke-Safe {
    Need-Auth; $t = Sel-Repo; $full = [string]$t.nameWithOwner
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Where should the backup go?'
    if ($d.ShowDialog() -ne 'OK') { return }
    $dest = Join-Path $d.SelectedPath ((($full -split '/')[-1]) + '.git')
    Must (Git-As $null @('clone', '--mirror', ('https://github.com/' + $full + '.git'), $dest) $d.SelectedPath) 'Backup'
    Write-Log ('Backup saved to ' + $dest + ' (all branches, tags and history).')
} }

# ---------------- actions: more ----------------
$btnRunWf.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $wfs = Pick-Workflow $full
    $names = @($wfs | ForEach-Object { [string]$_.name + '   (' + [string]$_.path + ')' })
    $branch = 'main'; try { $d = Get-RepoDir $script:cur; $b = Get-Branch $d; if ($b) { $branch = $b } } catch { }
    $v = Ask-Form 'Run workflow' @(
        @{ Key = 'wf'; Label = 'Workflow'; Type = 'combo'; Items = $names },
        @{ Key = 'ref'; Label = 'Branch or tag to run on'; Default = $branch },
        @{ Key = 'inputs'; Label = 'Inputs, one name=value per line (optional)'; Multi = $true; Default = '' }) 'Run'
    if (-not $v) { return }
    $a = @('workflow', 'run', [string]$wfs[$v.wfIndex].id, '-R', $full, '--ref', $v.ref.Trim())
    foreach ($ln in ($v.inputs -split "`n")) { $t = $ln.Trim(); if ($t -match '^[^=\s]+=.*$') { $a += @('-f', $t) } }
    Must (Run-Cmd $script:Gh $a) 'Run workflow'
    Write-Log 'Workflow started.'; Sleep-Pump 3; Refresh-Runs
} })
$btnRunWfs.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $wfs = Pick-Workflow $full
    $names = @($wfs | ForEach-Object { [string]$_.name + '   [' + [string]$_.state + ']' })
    $v = Ask-Form 'Workflows' @(
        @{ Key = 'wf'; Label = 'Workflow'; Type = 'combo'; Items = $names },
        @{ Key = 'act'; Label = 'Action'; Type = 'combo'; Items = @('Turn on', 'Turn off') }) 'Apply'
    if (-not $v) { return }
    $verb = 'enable'; if ($v.actIndex -eq 1) { $verb = 'disable' }
    Must (Run-Cmd $script:Gh @('workflow', $verb, [string]$wfs[$v.wfIndex].id, '-R', $full)) 'Workflow'
    Write-Log ('Workflow ' + $verb + 'd.')
} })
$btnRunFull.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run in the list first.' }
    Set-State 'Loading the log...'
    $r = Run-Cmd $script:Gh @('run', 'view', [string]$t.databaseId, '-R', $full, '--log')
    $lines = @(($r.Out + "`n" + $r.Err) -split "`n")
    $txt = ($lines | Select-Object -First 4000) -join "`r`n"
    if ($lines.Count -gt 4000) { $txt += "`r`n`r`n... (" + ($lines.Count - 4000) + ' more lines - open the run on GitHub for the rest)' }
    Show-Text ('Log of run #' + $t.number) $txt
} })
$btnRunDel.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvRuns
    if (-not $t) { throw 'Select a run in the list first.' }
    if (-not (Confirm-Box ('Delete run #' + $t.number + ' and its logs?') 'GitDock')) { return }
    Must (Run-Cmd $script:Gh @('run', 'delete', [string]$t.databaseId, '-R', $full)) 'Delete run'
    Refresh-Runs
} })

# ---------------- releases: more ----------------
$btnRelNew.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $next = 'v1.0.0'
    try {
        $d = Get-RepoDir $script:cur
        foreach ($t in ((Run-Cmd $script:Git @('tag', '--sort=-v:refname') $d).Out -split "`n")) {
            if ($t.Trim() -match '^(v?)(\d+)\.(\d+)\.(\d+)$') { $next = $Matches[1] + $Matches[2] + '.' + $Matches[3] + '.' + ([int]$Matches[4] + 1); break }
        }
    } catch { }
    $v = Ask-Form 'New release' @(
        @{ Key = 'tag'; Label = 'Version tag'; Default = $next },
        @{ Key = 'title'; Label = 'Title (optional)'; Default = '' },
        @{ Key = 'notes'; Label = 'What is new'; Multi = $true; Default = '' },
        @{ Key = 'gen'; Label = 'Also write notes automatically from the changes'; Type = 'check'; Default = $false },
        @{ Key = 'draft'; Label = 'Save as draft (not public yet)'; Type = 'check'; Default = $false },
        @{ Key = 'pre'; Label = 'Mark as pre-release'; Type = 'check'; Default = $false }) 'Publish'
    if (-not $v) { return }
    if (-not $v.tag.Trim()) { throw 'Enter a version tag.' }
    $files = @()
    if (Confirm-Box 'Attach files (for example an APK) to this release?' 'GitDock') {
        $d2 = New-Object System.Windows.Forms.OpenFileDialog; $d2.Multiselect = $true
        if ($d2.ShowDialog() -eq 'OK') { $files = @($d2.FileNames) }
    }
    $a = @('release', 'create', $v.tag.Trim()) + $files + @('-R', $full)
    if ($v.title.Trim()) { $a += @('--title', $v.title.Trim()) }
    $nf = $null
    if ($v.notes.Trim()) { $nf = Temp-File '.md' $v.notes; $a += @('--notes-file', $nf) } elseif (-not $v.gen) { $a += @('--notes', ' ') }
    if ($v.gen) { $a += '--generate-notes' }
    if ($v.draft) { $a += '--draft' }
    if ($v.pre) { $a += '--prerelease' }
    $r = Run-Cmd $script:Gh $a
    if ($nf) { Remove-Item -LiteralPath $nf -Force -ErrorAction SilentlyContinue }
    Must $r 'Create release'
    Write-Log ('Release ' + $v.tag.Trim() + ' published.'); Refresh-Releases
} })
$btnRelEdit.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvRel
    if (-not $t) { throw 'Select a release in the list first.' }
    $d = Parse-Json (Run-Cmd $script:Gh @('release', 'view', [string]$t.tagName, '-R', $full, '--json', 'name,body,isDraft,isPrerelease')) 'Reading release'
    $v = Ask-Form ('Edit ' + $t.tagName) @(
        @{ Key = 'title'; Label = 'Title'; Default = [string]$d.name },
        @{ Key = 'notes'; Label = 'Notes'; Multi = $true; Default = ([string]$d.body -replace "`r?`n", "`r`n") },
        @{ Key = 'draft'; Label = 'Draft'; Type = 'check'; Default = [bool]$d.isDraft },
        @{ Key = 'pre'; Label = 'Pre-release'; Type = 'check'; Default = [bool]$d.isPrerelease }) 'Save'
    if (-not $v) { return }
    $nf = Temp-File '.md' $v.notes
    $r = Run-Cmd $script:Gh @('release', 'edit', [string]$t.tagName, '-R', $full, '--title', $v.title, '--notes-file', $nf, ('--draft=' + $v.draft.ToString().ToLower()), ('--prerelease=' + $v.pre.ToString().ToLower()))
    Remove-Item -LiteralPath $nf -Force -ErrorAction SilentlyContinue
    Must $r 'Edit release'
    Write-Log 'Release updated.'; Refresh-Releases
} })
$btnRelUp.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvRel
    if (-not $t) { throw 'Select a release in the list first.' }
    $d2 = New-Object System.Windows.Forms.OpenFileDialog; $d2.Multiselect = $true; $d2.Title = 'Files to add to the release'
    if ($d2.ShowDialog() -ne 'OK') { return }
    Must (Run-Cmd $script:Gh (@('release', 'upload', [string]$t.tagName, '-R', $full, '--clobber') + @($d2.FileNames))) 'Upload'
    Write-Log ($d2.FileNames.Count.ToString() + ' file(s) added to ' + $t.tagName + '.')
} })
$btnRelCopy.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvRel
    if (-not $t) { throw 'Select a release in the list first.' }
    [System.Windows.Forms.Clipboard]::SetText('https://github.com/' + $full + '/releases/tag/' + $t.tagName); Set-State 'Link copied.'
} })

# ---------------- issues & pull requests: more ----------------
$btnIsLabel.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select an item in the list first.' }
    $l = Ask-Input 'Add labels' 'Labels to add (comma separated, e.g. bug, help wanted):' '' $false
    if (-not $l) { return }
    $kind = 'issue'; if ($cmbKind.SelectedIndex -eq 1) { $kind = 'pr' }
    Must (Run-Cmd $script:Gh @($kind, 'edit', [string]$t.number, '-R', $full, '--add-label', ($l.Trim()))) 'Add labels'
    Refresh-Issues
} })
$btnIsAssign.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues
    if (-not $t) { throw 'Select an item in the list first.' }
    $kind = 'issue'; if ($cmbKind.SelectedIndex -eq 1) { $kind = 'pr' }
    Must (Run-Cmd $script:Gh @($kind, 'edit', [string]$t.number, '-R', $full, '--add-assignee', '@me')) 'Assign'
    Write-Log ('Assigned #' + $t.number + ' to you.')
} })
$btnIsApprove.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues
    if (-not $t -or $cmbKind.SelectedIndex -ne 1) { throw 'Switch to "Pull requests" and select one first.' }
    Must (Run-Cmd $script:Gh @('pr', 'review', [string]$t.number, '-R', $full, '--approve')) 'Approve'
    Write-Log ('Approved #' + $t.number + '.')
} })
$btnIsChanges.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues
    if (-not $t -or $cmbKind.SelectedIndex -ne 1) { throw 'Switch to "Pull requests" and select one first.' }
    $c = Ask-Input 'Request changes' 'What should be changed?' '' $true
    if (-not $c) { return }
    Must (Run-Cmd $script:Gh @('pr', 'review', [string]$t.number, '-R', $full, '--request-changes', '-b', $c)) 'Review'
    Write-Log ('Asked for changes on #' + $t.number + '.')
} })
$btnIsDiff.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues
    if (-not $t -or $cmbKind.SelectedIndex -ne 1) { throw 'Switch to "Pull requests" and select one first.' }
    $r = Run-Cmd $script:Gh @('pr', 'diff', [string]$t.number, '-R', $full)
    $lines = @($r.Out -split "`n")
    Show-Text ('Changes in #' + $t.number) (($lines | Select-Object -First 5000) -join "`r`n")
} })
$btnIsCheckout.Add_Click({ Invoke-Safe {
    $full = Need-Repo; $t = Sel-Tag $lvIssues; $dir = Need-Dir
    if (-not $t -or $cmbKind.SelectedIndex -ne 1) { throw 'Switch to "Pull requests" and select one first.' }
    Must (Run-Cmd $script:Gh @('pr', 'checkout', [string]$t.number, '-R', $full) $dir) 'Checkout'
    Write-Log ('Your project folder now has the changes of #' + $t.number + '.')
} })

# ---------------- history: more ----------------
$btnHiDiff.Add_Click({ Invoke-Safe {
    $dir = Need-Dir; $h = Sel-Tag $lvHist
    if (-not $h) { throw 'Select a commit in the list first.' }
    $r = Run-Cmd $script:Git @('show', '--stat', '--patch', '--format=fuller', [string]$h) $dir
    Show-Text ('Commit ' + $h) ((@($r.Out -split "`n") | Select-Object -First 5000) -join "`r`n")
} })
$btnHiRevert.Add_Click({ Invoke-Safe {
    $dir = Need-Dir; $h = Sel-Tag $lvHist
    if (-not $h) { throw 'Select a commit in the list first.' }
    if (-not (Confirm-Box ('Add a new commit that undoes ' + $h + '?') 'GitDock')) { return }
    $r = Run-Cmd $script:Git @('revert', '--no-edit', [string]$h) $dir
    if ($r.Code -ne 0) { $null = Run-Cmd $script:Git @('revert', '--abort') $dir; throw ('Could not undo it automatically: ' + $r.Err.Trim()) }
    Write-Log ('Commit ' + $h + ' undone (new commit created). Use Push to send it.'); Refresh-History
} })
$btnHiPick.Add_Click({ Invoke-Safe {
    $dir = Need-Dir; $h = Sel-Tag $lvHist
    if (-not $h) { throw 'Select a commit in the list first.' }
    $r = Run-Cmd $script:Git @('cherry-pick', [string]$h) $dir
    if ($r.Code -ne 0) { $null = Run-Cmd $script:Git @('cherry-pick', '--abort') $dir; throw ('Could not copy it without conflicts: ' + $r.Err.Trim()) }
    Write-Log ('Commit ' + $h + ' copied onto this branch.'); Refresh-History
} })
$btnHiTag.Add_Click({ Invoke-Safe {
    $dir = Need-Dir; $h = Sel-Tag $lvHist
    $v = Ask-Form 'New tag' @(
        @{ Key = 'name'; Label = 'Tag name (for example v1.2.0)'; Default = '' },
        @{ Key = 'msg'; Label = 'Message (optional)'; Default = '' },
        @{ Key = 'push'; Label = 'Send the tag to GitHub right away'; Type = 'check'; Default = $true }) 'Create'
    if (-not $v) { return }
    if ($v.name.Trim() -notmatch '^[\w./-]+$') { throw 'Use letters, numbers, dot, dash and slash only.' }
    $a = @('tag', '-a', $v.name.Trim(), '-m', $(if ($v.msg.Trim()) { $v.msg.Trim() } else { $v.name.Trim() }))
    if ($h) { $a += [string]$h }
    Must (Run-Cmd $script:Git $a $dir) 'Tag'
    if ($v.push) { Must (Run-Cmd $script:Git @('push', 'origin', $v.name.Trim()) $dir) 'Push tag' }
    Write-Log ('Tag ' + $v.name.Trim() + ' created.')
} })
$btnBrTags.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $v = Ask-Form 'Tags' @(
        @{ Key = 'act'; Label = 'What do you want to do?'; Type = 'combo'; Items = @('Show all tags', 'Send all tags to GitHub', 'Delete a tag (here and on GitHub)') },
        @{ Key = 'name'; Label = 'Tag name (only for delete)'; Default = '' }) 'Go'
    if (-not $v) { return }
    switch ($v.actIndex) {
        0 { Show-Text 'Tags' ((Run-Cmd $script:Git @('tag', '-n', '--sort=-creatordate') $dir).Out) }
        1 { Must (Run-Cmd $script:Git @('push', 'origin', '--tags') $dir) 'Push tags'; Write-Log 'All tags sent.' }
        2 {
            $n = $v.name.Trim(); if (-not $n) { throw 'Type the tag name to delete.' }
            if (-not (Confirm-Box ('Delete tag ' + $n + ' here and on GitHub?') 'GitDock')) { return }
            $null = Run-Cmd $script:Git @('tag', '-d', $n) $dir
            $null = Run-Cmd $script:Git @('push', 'origin', '--delete', $n) $dir
            Write-Log ('Tag ' + $n + ' deleted.')
        }
    }
} })
$btnHiStash.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $r = Run-Cmd $script:Git @('stash', 'push', '-u', '-m', ('GitDock ' + (Get-Date -Format 'yyyy-MM-dd HH:mm'))) $dir
    Must $r 'Stash'; Write-Log ($r.Out.Trim())
} })
$btnHiPop.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $r = Run-Cmd $script:Git @('stash', 'pop') $dir
    if ($r.Code -ne 0) { throw ('Could not bring the changes back: ' + (($r.Err + ' ' + $r.Out).Trim())) }
    Write-Log 'Stashed changes are back.'
} })
$btnHiReset.Add_Click({ Invoke-Safe {
    $dir = Need-Dir; $h = Sel-Tag $lvHist
    if (-not $h) { throw 'Select a commit in the list first.' }
    $typed = Ask-Input 'Reset hard - DANGEROUS' ("This makes the project exactly like commit $h and THROWS AWAY everything after it, including unsaved changes.`nA safety branch is created first.`n`nType RESET to continue:") '' $false
    if ($typed -cne 'RESET') { Write-Log 'Reset cancelled.'; return }
    $bk = 'gitdock-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
    Must (Run-Cmd $script:Git @('branch', $bk) $dir) 'Safety branch'
    Must (Run-Cmd $script:Git @('reset', '--hard', [string]$h) $dir) 'Reset'
    Write-Log ('Project reset to ' + $h + '. If you change your mind: checkout branch ' + $bk + '.'); Refresh-History
} })

# ---------------- gists ----------------
$btnGsRefresh.Add_Click({ Invoke-Safe { Refresh-Gists } })
$btnGsNew.Add_Click({ Invoke-Safe {
    Need-Auth
    $v = Ask-Form 'New gist' @(
        @{ Key = 'desc'; Label = 'Description'; Default = '' },
        @{ Key = 'file'; Label = 'File name'; Default = 'notes.txt' },
        @{ Key = 'text'; Label = 'Content'; Multi = $true; Default = '' },
        @{ Key = 'pub'; Label = 'Public (everyone can find it). Unticked = secret link only'; Type = 'check'; Default = $false }) 'Create'
    if (-not $v) { return }
    if (-not $v.file.Trim() -or -not $v.text.Trim()) { throw 'A gist needs a file name and some content.' }
    $files = @{}; $files[$v.file.Trim()] = @{ content = $v.text }
    $g = Api-Call 'POST' 'gists' @{ description = $v.desc; public = [bool]$v.pub; files = $files } $null
    Write-Log ('Gist created: ' + $g.html_url); Refresh-Gists
} })
$btnGsOpen.Add_Click({ $g = Sel-Tag $lvGists; if ($g) { Open-Web ([string]$g.html_url) } })
$btnGsClone.Add_Click({ Invoke-Safe {
    $g = Sel-Tag $lvGists
    if (-not $g) { throw 'Select a gist in the list first.' }
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($d.ShowDialog() -ne 'OK') { return }
    $dest = Join-Path $d.SelectedPath ([string]$g.id)
    Must (Run-Cmd $script:Gh @('gist', 'clone', [string]$g.id, $dest)) 'Clone gist'
    Write-Log ('Gist saved to ' + $dest)
} })
$btnGsDesc.Add_Click({ Invoke-Safe {
    $g = Sel-Tag $lvGists
    if (-not $g) { throw 'Select a gist in the list first.' }
    $d = Ask-Input 'Gist description' 'New description:' ([string]$g.description) $false
    if ($null -eq $d) { return }
    $null = Api-Call 'PATCH' ('gists/' + $g.id) @{ description = $d } $null
    Refresh-Gists
} })
$btnGsDel.Add_Click({ Invoke-Safe {
    $g = Sel-Tag $lvGists
    if (-not $g) { throw 'Select a gist in the list first.' }
    if (-not (Confirm-Box 'Delete this gist for good?' 'GitDock')) { return }
    $null = Api-Call 'DELETE' ('gists/' + $g.id) $null $null
    Write-Log 'Gist deleted.'; Refresh-Gists
} })

# ---------------- repo settings ----------------
function Set-Action2 {
    $full = Get-SetRepo; $sel = Sel-Tag $lvSet
    switch ($cmbSec.SelectedIndex) {
        0 {
            $def = ''; if ($sel) { $def = [string]$sel.name }
            $v = Ask-Form 'Secret' @(@{ Key = 'n'; Label = 'Name (capital letters and underscores, e.g. API_KEY)'; Default = $def }, @{ Key = 'v'; Label = 'Value (hidden; GitHub will never show it again)'; Secret = $true; Default = '' }) 'Save'
            if (-not $v) { return }
            if ($v.n.Trim() -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') { throw 'The name may only contain letters, digits and underscores.' }
            $esc = ($v.v -replace '\\', '\\' -replace '"', '\"' -replace "`r?`n", '\n')
            $f = Temp-File '.env' ($v.n.Trim() + '="' + $esc + '"')
            try { Must (Run-Cmd $script:Gh @('secret', 'set', '--env-file', $f, '-R', $full)) 'Save secret' } finally { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue }
            Write-Log ('Secret ' + $v.n.Trim() + ' saved.')
        }
        1 {
            $def = ''; $dv = ''; if ($sel) { $def = [string]$sel.name; $dv = [string]$sel.value }
            $v = Ask-Form 'Variable' @(@{ Key = 'n'; Label = 'Name'; Default = $def }, @{ Key = 'v'; Label = 'Value'; Default = $dv }) 'Save'
            if (-not $v) { return }
            Must (Run-Cmd $script:Gh @('variable', 'set', $v.n.Trim(), '--body', $v.v, '-R', $full)) 'Save variable'
            Write-Log ('Variable ' + $v.n.Trim() + ' saved.')
        }
        2 {
            $v = Ask-Form 'Invite a collaborator' @(@{ Key = 'u'; Label = 'GitHub username'; Default = '' }, @{ Key = 'p'; Label = 'Permission'; Type = 'combo'; Items = @('read', 'triage', 'write', 'maintain', 'admin'); Default = 'write' }) 'Invite'
            if (-not $v) { return }
            $perm = @{ read = 'pull'; triage = 'triage'; write = 'push'; maintain = 'maintain'; admin = 'admin' }[$v.p]
            $null = Api-Call 'PUT' ('repos/' + $full + '/collaborators/' + $v.u.Trim()) @{ permission = $perm } $null
            Write-Log ('Invitation sent to ' + $v.u.Trim() + '.')
        }
        3 {
            $v = Ask-Form 'Publish a website' @(@{ Key = 'b'; Label = 'Branch with the site'; Default = 'main' }, @{ Key = 'p'; Label = 'Folder'; Type = 'combo'; Items = @('/ (repository root)', '/docs') }) 'Publish'
            if (-not $v) { return }
            $path = '/'; if ($v.pIndex -eq 1) { $path = '/docs' }
            $body = @{ source = @{ branch = $v.b.Trim(); path = $path } }
            try { $null = Api-Call 'POST' ('repos/' + $full + '/pages') $body $null } catch { $null = Api-Call 'PUT' ('repos/' + $full + '/pages') $body $null }
            Write-Log 'Website switched on. It can take a minute or two to appear.'
        }
        4 {
            if (-not $sel) { throw 'Select a branch in the list first.' }
            $body = @{ required_status_checks = $null; enforce_admins = $false; required_pull_request_reviews = @{ required_approving_review_count = 0 }; restrictions = $null; allow_force_pushes = $false; allow_deletions = $false }
            $null = Api-Call 'PUT' ('repos/' + $full + '/branches/' + $sel.name + '/protection') $body $null
            Write-Log ('Branch ' + $sel.name + ' is protected.')
        }
        5 {
            $v = Ask-Form 'New webhook' @(@{ Key = 'u'; Label = 'Payload URL'; Default = 'https://' }, @{ Key = 'e'; Label = 'Events (comma separated)'; Default = 'push' }) 'Create'
            if (-not $v) { return }
            $ev = @($v.e -split '[,\s]+' | Where-Object { $_ })
            $null = Api-Call 'POST' ('repos/' + $full + '/hooks') @{ name = 'web'; active = $true; events = $ev; config = @{ url = $v.u.Trim(); content_type = 'json' } } $null
            Write-Log 'Webhook created.'
        }
        6 {
            $v = Ask-Form 'New deploy key' @(@{ Key = 't'; Label = 'Title'; Default = '' }, @{ Key = 'k'; Label = 'Public key (ssh-ed25519 AAAA... )'; Multi = $true; Default = '' }, @{ Key = 'ro'; Label = 'Read-only'; Type = 'check'; Default = $true }) 'Add'
            if (-not $v) { return }
            $null = Api-Call 'POST' ('repos/' + $full + '/keys') @{ title = $v.t.Trim(); key = $v.k.Trim(); read_only = [bool]$v.ro } $null
            Write-Log 'Deploy key added.'
        }
    }
    Refresh-Settings
}
function Set-Action3 {
    $full = Get-SetRepo; $sel = Sel-Tag $lvSet
    $i = $cmbSec.SelectedIndex
    if ($i -ne 3 -and -not $sel) { throw 'Select an entry in the list first.' }
    switch ($i) {
        0 { if (Confirm-Box ('Delete secret ' + $sel.name + '?') 'GitDock') { Must (Run-Cmd $script:Gh @('secret', 'delete', [string]$sel.name, '-R', $full)) 'Delete' } }
        1 { if (Confirm-Box ('Delete variable ' + $sel.name + '?') 'GitDock') { Must (Run-Cmd $script:Gh @('variable', 'delete', [string]$sel.name, '-R', $full)) 'Delete' } }
        2 { if (Confirm-Box ('Remove ' + $sel.login + ' from this repository?') 'GitDock') { $null = Api-Call 'DELETE' ('repos/' + $full + '/collaborators/' + $sel.login) $null $null } }
        3 { if (Confirm-Box 'Switch the website off?' 'GitDock') { $null = Api-Call 'DELETE' ('repos/' + $full + '/pages') $null $null } }
        4 { $null = Api-Call 'DELETE' ('repos/' + $full + '/branches/' + $sel.name + '/protection') $null $null }
        5 { if (Confirm-Box 'Delete this webhook?' 'GitDock') { $null = Api-Call 'DELETE' ('repos/' + $full + '/hooks/' + $sel.id) $null $null } }
        6 { if (Confirm-Box 'Delete this deploy key?' 'GitDock') { $null = Api-Call 'DELETE' ('repos/' + $full + '/keys/' + $sel.id) $null $null } }
    }
    Refresh-Settings
}
$cmbSec.Add_SelectedIndexChanged({ if ($script:suspend) { return }; Set-SectionUi; if ($script:Auth -and ($script:cur -or $script:setTarget)) { Invoke-Safe { Refresh-Settings } } })
$btnSet1.Add_Click({ Invoke-Safe { Refresh-Settings } })
$btnSet2.Add_Click({ Invoke-Safe { Set-Action2 } })
$btnSet3.Add_Click({ Invoke-Safe { Set-Action3 } })
$btnSet4.Add_Click({ $s = Sel-Tag $lvSet; if ($s -and $s.html_url) { Open-Web ([string]$s.html_url) } })

# ---------------- explore ----------------
$btnExpGo.Add_Click({ Invoke-Safe { Run-Search } })
$txtExp.Add_KeyDown({ if ($_.KeyCode -eq 'Return') { $_.SuppressKeyPress = $true; Invoke-Safe { Run-Search } } })
$cmbExp.Add_SelectedIndexChanged({ $txtExp.Enabled = ($cmbExp.SelectedIndex -ne 2); if ($cmbExp.SelectedIndex -eq 2 -and $script:Auth) { Invoke-Safe { Run-Search } } })
function Sel-Hit {
    $t = Sel-Tag $lvExp
    if (-not $t) { throw 'Select a result in the list first.' }
    return $t
}
$btnExOpen.Add_Click({ $t = Sel-Tag $lvExp; if ($t -and $t.Url) { Open-Web $t.Url } })
$btnExFork.Add_Click({ Invoke-Safe { Need-Auth; $t = Sel-Hit; Must (Run-Cmd $script:Gh @('repo', 'fork', [string]$t.Full, '--clone=false')) 'Fork'; Write-Log ('Forked ' + $t.Full + '.') } })
$btnExStar.Add_Click({ Invoke-Safe { Need-Auth; $t = Sel-Hit; $null = Api-Call 'PUT' ('user/starred/' + $t.Full) $null $null; Write-Log ('Starred ' + $t.Full + '.') } })
$btnExClone.Add_Click({ Invoke-Safe { Need-Auth; $t = Sel-Hit; Clone-RepoTo ([string]$t.Full) } })
$btnExWatch.Add_Click({ Invoke-Safe { Need-Auth; $t = Sel-Hit; $null = Api-Call 'PUT' ('repos/' + $t.Full + '/subscription') @{ subscribed = $true } $null; Write-Log ('Watching ' + $t.Full + '.') } })
$btnExRead.Add_Click({ Invoke-Safe { Need-Auth; $null = Api-Call 'PUT' 'notifications' @{ read = $true } $null; Write-Log 'All notifications marked as read.' } })

# ---------------- migrate account ----------------
$btnMigLoad.Add_Click({ Invoke-Safe {
    Need-Gh
    $from = [string]$cmbMigFrom.SelectedItem
    if (-not $from) { throw 'Pick the account to copy FROM (sign in to it on the Accounts page first).' }
    $tok = Get-AccToken $from
    Set-State ('Loading the repositories of ' + $from + '...')
    $repos = Get-SrcRepos $from $tok
    $lvMig.Items.Clear()
    foreach ($r in ($repos | Sort-Object { $_.name })) {
        if ($r.fork -and -not $chkMgForks.Checked) { continue }
        if ($r.archived -and -not $chkMgArch.Checked) { continue }
        $vis = 'Public'; if ($r.private) { $vis = 'Private' }
        $it = New-Object System.Windows.Forms.ListViewItem([string]$r.name)
        [void]$it.SubItems.Add($vis); [void]$it.SubItems.Add($(if ($r.fork) { 'yes' } else { '' }))
        [void]$it.SubItems.Add(([Math]::Round([double]$r.size / 1024, 1)).ToString() + ' MB'); [void]$it.SubItems.Add((Fmt-Date $r.pushed_at))
        $it.Tag = $r; $it.Checked = $true
        [void]$lvMig.Items.Add($it)
    }
    Set-State ($lvMig.Items.Count.ToString() + ' repositories of ' + $from + '.')
} })
$btnMigAll.Add_Click({ foreach ($it in $lvMig.Items) { $it.Checked = $true } })
$btnMigNone.Add_Click({ foreach ($it in $lvMig.Items) { $it.Checked = $false } })
$btnMigPlan.Add_Click({ Invoke-Safe {
    $from = [string]$cmbMigFrom.SelectedItem; $to = [string]$cmbMigTo.SelectedItem
    $repos = @(Get-MigChecked)
    if ($repos.Count -eq 0) { throw 'Tick at least one repository (use "Load repositories" first).' }
    Show-Text 'Migration plan' (Describe-Plan $from $to $repos (Get-MigOptions))
} })
$btnMigGo.Add_Click({ if ($script:busy) { $script:cancel = $true; Write-Log 'Stopping... (ending the current step)'; return }; Invoke-Safe {
    Need-Gh
    $from = [string]$cmbMigFrom.SelectedItem; $to = [string]$cmbMigTo.SelectedItem
    if (-not $from -or -not $to) { throw 'Pick both accounts.' }
    if ($from -eq $to) { throw 'The two accounts must be different.' }
    $repos = @(Get-MigChecked)
    if ($repos.Count -eq 0) { throw 'Tick at least one repository (use "Load repositories" first).' }
    $o = Get-MigOptions
    $extra = ''
    if ($o.issues -or $o.prs -or $o.collab) { $extra = "`n`nIssues, comments and invitations are created one by one. This is slow and can send notifications." }
    $msg = 'Copy ' + $repos.Count + ' repositories from ' + $from + ' to ' + $to + '?' + "`n`nNothing is deleted or changed on " + $from + '. The copies are created on ' + $to + '.' + $extra + "`n`nYou can cancel at any time. Continue?"
    if (-not (Confirm-Box $msg 'GitDock - migrate account')) { return }
    $btnMigGo.Text = 'Stop migration'
    try { $file = Invoke-Migration $from $to $repos $o } finally { $btnMigGo.Text = 'Start migration' }
    Set-State 'Migration finished.'
    Show-Text 'Migration report' ([System.IO.File]::ReadAllText($file))
} })
$btnMigBackup.Add_Click({ Invoke-Safe {
    Need-Gh
    $from = [string]$cmbMigFrom.SelectedItem
    $repos = @(Get-MigChecked)
    if (-not $from) { throw 'Pick the account first.' }
    if ($repos.Count -eq 0) { throw 'Tick at least one repository (use "Load repositories" first).' }
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    $d.Description = 'Where should the backups go? (one sub-folder per repository)'
    if ($d.ShowDialog() -ne 'OK') { return }
    $tok = Get-AccToken $from
    Must (Run-Cmd $script:Gh @('auth', 'setup-git')) 'Git credential setup'
    $root = Join-Path $d.SelectedPath ($from + '_backup_' + (Get-Date -Format 'yyyy-MM-dd'))
    New-Item -ItemType Directory -Force -Path $root | Out-Null
    $i = 0
    foreach ($r in $repos) {
        $i++; Set-State ('Backup ' + $i + ' of ' + $repos.Count + ': ' + $r.name)
        $dest = Join-Path $root ([string]$r.name + '.git')
        $c = Git-As $tok @('clone', '--mirror', ('https://github.com/' + $from + '/' + $r.name + '.git'), $dest) $root
        if ($c.Code -ne 0) { Write-Log ('[' + $r.name + '] FAILED: ' + (($c.Err + ' ' + $c.Out).Trim())) } else { Write-Log ('[' + $r.name + '] saved.') }
    }
    Write-Log ('Backups are in ' + $root + '  (restore any of them with: git clone <folder>.git)')
} })
$btnMigReport.Add_Click({ New-Item -ItemType Directory -Force -Path $MigDir | Out-Null; Start-Process explorer.exe $MigDir })

# ====================================================================
#  CLUB SETUP  (organization, people, roles, safety rules)
# ====================================================================
$script:clubLoading = $false
$script:ClubRoles = @(
    @{ Name = 'Intern';    Slug = 'club-interns';    Perm = 'push';     Label = 'Intern - sends work for review' },
    @{ Name = 'Developer'; Slug = 'club-developers'; Perm = 'push';     Label = 'Developer - also reviews others' },
    @{ Name = 'Lead';      Slug = 'club-leads';      Perm = 'maintain'; Label = 'Lead - also approves releases' }
)
$script:AdminLabel = 'Admin - runs the club'

function Club-Org {
    $o = [string]$cmbClubOrg.SelectedItem
    if (-not $o) { throw 'Pick your club (organization) first. If you have none yet, click "Create new...", then "Refresh".' }
    return $o
}
function Club-Repo {
    $r = [string]$cmbClubRepo.SelectedItem
    if (-not $r) { throw 'Pick a project first, or click "New project...".' }
    return $r
}
function Club-HasScope {
    $t = ''
    if ($script:Auth) { $t = [string]$script:Auth.Scopes }
    if (-not $t.Trim()) { return $true }
    $have = @($t -split "[,\s']+" | Where-Object { $_ })
    return ($have -contains 'admin:org')
}
function Update-ClubPerm {
    if (Club-HasScope) { $lblClubPerm.Text = 'Team permission: granted'; $lblClubPerm.ForeColor = $cOk; $btnClubGrant.Enabled = $false }
    else { $lblClubPerm.Text = 'Team permission: needed for setup'; $lblClubPerm.ForeColor = $cWarn; $btnClubGrant.Enabled = $true }
}
function Need-ClubPerm {
    if (-not (Club-HasScope)) { throw 'Managing a club needs one extra GitHub permission. Click "Grant team permission" first.' }
}
function Club-Explain($m) {
    $t = [string]$m
    if ($t -match 'Upgrade to GitHub|upgrade your plan|make this repository public') {
        return ('GitHub only allows protection rules on PRIVATE projects with a paid plan. Make the project public, or upgrade (students can apply for GitHub Education). Details: ' + $t)
    }
    if ($t -match 'admin:org|Must have admin rights|Resource not accessible|HTTP 403') {
        return ('GitHub said no. You must be an OWNER of this organization, and the "Grant team permission" step must be done. Details: ' + $t)
    }
    return $t
}
function Club-Try($method, $endpoint, $body) {
    try { return (Api-Call $method $endpoint $body $null) } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; return $null }
}
function Club-TryList($endpoint) {
    try { return @(Api-List $endpoint $null) } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; return @() }
}

function Refresh-ClubRepos {
    $org = [string]$cmbClubOrg.SelectedItem
    $prev = [string]$cmbClubRepo.SelectedItem
    $cmbClubRepo.Items.Clear()
    if (-not $org) { return }
    $names = @(Api-List ('orgs/' + $org + '/repos?per_page=100&type=all') $null | ForEach-Object { [string]$_.name } | Sort-Object)
    foreach ($n in $names) { [void]$cmbClubRepo.Items.Add($n) }
    if ($names.Count -gt 0) { $cmbClubRepo.SelectedIndex = [Math]::Max(0, $cmbClubRepo.Items.IndexOf($prev)) }
}
function Refresh-ClubMembers {
    $org = [string]$cmbClubOrg.SelectedItem
    $lvClub.Items.Clear()
    if (-not $org) { return }
    $me = ''; if ($script:Auth) { $me = [string]$script:Auth.Login }
    $rows = @(); $seen = @{}
    foreach ($a in (Club-TryList ('orgs/' + $org + '/members?role=admin&per_page=100'))) {
        $lg = [string]$a.login; $seen[$lg.ToLower()] = $true
        $who = $lg; if ($lg -eq $me) { $who = $lg + '  (you)' }
        $rows += [pscustomobject]@{ Cells = @($who, 'Admin', 'Active'); Tag = @{ Login = $lg; Role = 'Admin'; Pending = $false; Id = '' }; Color = $null }
    }
    foreach ($r in $script:ClubRoles) {
        foreach ($m in (Club-TryList ('orgs/' + $org + '/teams/' + $r.Slug + '/members?per_page=100'))) {
            $lg = [string]$m.login
            if ($seen[$lg.ToLower()]) { continue }
            $seen[$lg.ToLower()] = $true
            $who = $lg; if ($lg -eq $me) { $who = $lg + '  (you)' }
            $rows += [pscustomobject]@{ Cells = @($who, $r.Name, 'Active'); Tag = @{ Login = $lg; Role = $r.Name; Pending = $false; Id = '' }; Color = $null }
        }
    }
    foreach ($m in (Club-TryList ('orgs/' + $org + '/members?per_page=100'))) {
        $lg = [string]$m.login
        if ($seen[$lg.ToLower()]) { continue }
        $seen[$lg.ToLower()] = $true
        $rows += [pscustomobject]@{ Cells = @($lg, 'No role yet', 'In the organization but has no club role - use "Change role"'); Tag = @{ Login = $lg; Role = ''; Pending = $false; Id = '' }; Color = $cWarn }
    }
    foreach ($inv in (Club-TryList ('orgs/' + $org + '/invitations?per_page=100'))) {
        $lg = [string]$inv.login; if (-not $lg) { $lg = [string]$inv.email }
        $role = 'No role yet'
        if ([string]$inv.role -eq 'admin') { $role = 'Admin' }
        else {
            foreach ($t in (Club-TryList ('orgs/' + $org + '/invitations/' + [string]$inv.id + '/teams'))) {
                foreach ($r in $script:ClubRoles) { if ([string]$t.slug -eq $r.Slug) { $role = $r.Name } }
            }
        }
        $rows += [pscustomobject]@{ Cells = @($lg, $role, 'Invited - waiting for them to accept'); Tag = @{ Login = $lg; Role = $role; Pending = $true; Id = [string]$inv.id }; Color = $cMuted }
    }
    Fill-List $lvClub $rows
}
function Refresh-ClubOrgs {
    Need-Auth
    Update-ClubPerm
    $prev = [string]$cmbClubOrg.SelectedItem
    $orgs = @(Api-List 'user/orgs?per_page=100' $null | ForEach-Object { [string]$_.login } | Sort-Object)
    $script:clubLoading = $true
    try {
        $cmbClubOrg.Items.Clear()
        foreach ($o in $orgs) { [void]$cmbClubOrg.Items.Add($o) }
        if ($orgs.Count -gt 0) { $cmbClubOrg.SelectedIndex = [Math]::Max(0, $cmbClubOrg.Items.IndexOf($prev)) }
    } finally { $script:clubLoading = $false }
    if ($orgs.Count -eq 0) {
        $cmbClubRepo.Items.Clear(); $lvClub.Items.Clear()
        Set-State 'No organizations yet. Click "Create new..." to make your club, then "Refresh".'
        return
    }
    Refresh-ClubRepos
    Refresh-ClubMembers
    Set-State ('Club: ' + [string]$cmbClubOrg.SelectedItem)
}

function Ensure-ClubTeams($org) {
    $ids = @{}
    foreach ($r in $script:ClubRoles) {
        $t = Club-Try 'GET' ('orgs/' + $org + '/teams/' + $r.Slug) $null
        if (-not $t) {
            Write-Log ('Creating the team "' + $r.Slug + '"...')
            $t = Api-Call 'POST' ('orgs/' + $org + '/teams') @{ name = $r.Slug; description = ('GitDock club role: ' + $r.Name); privacy = 'closed' } $null
        }
        $ids[$r.Slug] = $t.id
    }
    return $ids
}
function Grant-ClubTeams($org, $repo) {
    foreach ($r in $script:ClubRoles) {
        $null = Api-Call 'PUT' ('orgs/' + $org + '/teams/' + $r.Slug + '/repos/' + $org + '/' + $repo) @{ permission = $r.Perm } $null
    }
}
function Ensure-StagingBranch($org, $repo, $def) {
    $have = Club-Try 'GET' ('repos/' + $org + '/' + $repo + '/git/ref/heads/staging') $null
    if ($have) { return $false }
    $base = Api-Call 'GET' ('repos/' + $org + '/' + $repo + '/git/ref/heads/' + $def) $null $null
    $null = Api-Call 'POST' ('repos/' + $org + '/' + $repo + '/git/refs') @{ ref = 'refs/heads/staging'; sha = [string]$base.object.sha } $null
    return $true
}
function Set-ClubFile($org, $repo, $branch, $path, $text, $msg) {
    $ep = 'repos/' + $org + '/' + $repo + '/contents/' + $path
    $cur = Club-Try 'GET' ($ep + '?ref=' + $branch) $null
    $b64 = [Convert]::ToBase64String((New-Object System.Text.UTF8Encoding $false).GetBytes($text))
    if ($cur -and (([string]$cur.content) -replace '\s', '') -eq $b64) { return $false }
    $body = @{ message = $msg; content = $b64; branch = $branch }
    if ($cur) { $body.sha = [string]$cur.sha }
    $null = Api-Call 'PUT' $ep $body $null
    return $true
}
function Set-ClubRole($org, $login, $ri) {
    $null = Ensure-ClubTeams $org
    $repo = [string]$cmbClubRepo.SelectedItem
    if ($repo) { Grant-ClubTeams $org $repo }
    $keep = ''
    if ($ri -ge $script:ClubRoles.Count) {
        $keep = 'club-leads'
        $null = Api-Call 'PUT' ('orgs/' + $org + '/memberships/' + $login) @{ role = 'admin' } $null
        $null = Api-Call 'PUT' ('orgs/' + $org + '/teams/' + $keep + '/memberships/' + $login) @{ role = 'member' } $null
    } else {
        $keep = $script:ClubRoles[$ri].Slug
        $null = Api-Call 'PUT' ('orgs/' + $org + '/memberships/' + $login) @{ role = 'member' } $null
        $null = Api-Call 'PUT' ('orgs/' + $org + '/teams/' + $keep + '/memberships/' + $login) @{ role = 'member' } $null
    }
    foreach ($r in $script:ClubRoles) {
        if ($r.Slug -ne $keep) { $null = Club-Try 'DELETE' ('orgs/' + $org + '/teams/' + $r.Slug + '/memberships/' + $login) $null }
    }
}

function Apply-ClubRules($org, $repo) {
    $L = New-Object System.Collections.ArrayList
    $info = Api-Call 'GET' ('repos/' + $org + '/' + $repo) $null $null
    $def = [string]$info.default_branch
    $head = Club-Try 'GET' ('repos/' + $org + '/' + $repo + '/git/ref/heads/' + $def) $null
    if (-not $head) { throw 'This project has no commits yet. Make a first commit (Commit & Build page), then apply the safety rules.' }
    [void]$L.Add('SAFETY RULES for ' + $org + '/' + $repo + "`r`n")
    Write-Log 'Setting up the roles...'
    $null = Ensure-ClubTeams $org
    Grant-ClubTeams $org $repo
    $null = Club-Try 'PUT' ('orgs/' + $org + '/teams/club-leads/memberships/' + [string]$script:Auth.Login) @{ role = 'member' }
    [void]$L.Add($G.ok + '  Roles ready. Interns and Developers can write, Leads can maintain (teams club-interns, club-developers, club-leads). Admins are also put in club-leads so their approvals count.')
    $co = '# Written by GitDock. Only these teams can approve changes.' + "`n" + '* @' + $org + '/club-developers @' + $org + '/club-leads' + "`n"
    if ($chkRuleOwners.Checked) {
        try {
            $ch = Set-ClubFile $org $repo $def '.github/CODEOWNERS' $co 'GitDock: only Developers and Leads approve changes'
            if ($ch) { [void]$L.Add($G.ok + '  CODEOWNERS written on ' + $def + '.') } else { [void]$L.Add($G.ok + '  CODEOWNERS already up to date on ' + $def + '.') }
        } catch { [void]$L.Add($G.fail + '  Could not write CODEOWNERS on ' + $def + ': ' + (Club-Explain $_.Exception.Message)) }
    }
    $created = Ensure-StagingBranch $org $repo $def
    if ($created) { [void]$L.Add($G.ok + '  Created the staging branch from ' + $def + '.') } else { [void]$L.Add($G.ok + '  The staging branch already exists.') }
    if ($chkRuleOwners.Checked -and -not $created) {
        try { $null = Set-ClubFile $org $repo 'staging' '.github/CODEOWNERS' $co 'GitDock: only Developers and Leads approve changes' }
        catch { [void]$L.Add($G.fail + '  Could not update CODEOWNERS on staging: ' + (Club-Explain $_.Exception.Message)) }
    }
    $adm = [bool]$chkRuleAdmins.Checked
    $force = [bool]$chkRuleForce.Checked
    $owners = [bool]$chkRuleOwners.Checked
    $plan = @(@{ B = $def; Rev = [bool]$chkRuleMain.Checked }, @{ B = 'staging'; Rev = [bool]$chkRuleStg.Checked })
    foreach ($p in $plan) {
        if (-not $p.Rev -and -not $force) { [void]$L.Add($G.skip + '  ' + $p.B + ': no rule selected, left as it is.'); continue }
        $rev = $null
        if ($p.Rev) { $rev = @{ required_approving_review_count = 1; dismiss_stale_reviews = $true; require_code_owner_reviews = $owners } }
        $body = @{
            required_status_checks = $null; enforce_admins = $adm; required_pull_request_reviews = $rev; restrictions = $null
            allow_force_pushes = (-not $force); allow_deletions = (-not $force); required_conversation_resolution = [bool]$p.Rev
        }
        try {
            $null = Api-Call 'PUT' ('repos/' + $org + '/' + $repo + '/branches/' + $p.B + '/protection') $body $null
            $what = @(); if ($p.Rev) { $what += 'needs 1 approval' }; if ($force) { $what += 'no force-push, no delete' }; if ($adm) { $what += 'applies to admins' }
            [void]$L.Add($G.ok + '  ' + $p.B + ' is protected: ' + ($what -join ', ') + '.')
        } catch { [void]$L.Add($G.fail + '  ' + $p.B + ': ' + (Club-Explain $_.Exception.Message)) }
    }
    [void]$L.Add("`r`nTip: new people start with no role. Use Invite person... or Change role... on this page.")
    return ($L -join "`r`n")
}
function Check-ClubRules($org, $repo) {
    $L = New-Object System.Collections.ArrayList
    $info = Api-Call 'GET' ('repos/' + $org + '/' + $repo) $null $null
    $def = [string]$info.default_branch
    [void]$L.Add('CURRENT RULES for ' + $org + '/' + $repo + "`r`n")
    foreach ($r in $script:ClubRoles) {
        $t = Club-Try 'GET' ('orgs/' + $org + '/teams/' + $r.Slug + '/repos/' + $org + '/' + $repo) $null
        if ($t) { [void]$L.Add($G.ok + '  Team ' + $r.Slug + ' has access (' + [string]$t.role_name + ')') } else { [void]$L.Add($G.fail + '  Team ' + $r.Slug + ' has no access to this project yet') }
    }
    $co = Club-Try 'GET' ('repos/' + $org + '/' + $repo + '/contents/.github/CODEOWNERS?ref=' + $def) $null
    if ($co) { [void]$L.Add($G.ok + '  CODEOWNERS file exists on ' + $def) } else { [void]$L.Add($G.fail + '  No CODEOWNERS file on ' + $def + ' (Interns could approve changes)') }
    foreach ($b in @($def, 'staging')) {
        [void]$L.Add('')
        $p = Club-Try 'GET' ('repos/' + $org + '/' + $repo + '/branches/' + $b + '/protection') $null
        if (-not $p) { [void]$L.Add($G.fail + '  ' + $b + ': NOT protected (or it does not exist). Anyone with write access can push straight to it.'); continue }
        $rv = $p.required_pull_request_reviews
        if ($rv) {
            [void]$L.Add($G.ok + '  ' + $b + ': needs ' + [string]$rv.required_approving_review_count + ' approval(s) before a change goes in')
            if ($rv.require_code_owner_reviews) { [void]$L.Add($G.ok + '  ' + $b + ': approvals must come from the code owners (Developers / Leads)') } else { [void]$L.Add($G.fail + '  ' + $b + ': anyone with write access can approve') }
        } else { [void]$L.Add($G.fail + '  ' + $b + ': changes can go in without an approval') }
        if ($p.allow_force_pushes.enabled) { [void]$L.Add($G.fail + '  ' + $b + ': force-push is ALLOWED') } else { [void]$L.Add($G.ok + '  ' + $b + ': force-push is blocked') }
        if ($p.allow_deletions.enabled) { [void]$L.Add($G.fail + '  ' + $b + ': the branch can be deleted') } else { [void]$L.Add($G.ok + '  ' + $b + ': the branch cannot be deleted') }
        if ($p.enforce_admins.enabled) { [void]$L.Add($G.ok + '  ' + $b + ': rules apply to admins too') } else { [void]$L.Add($G.skip + '  ' + $b + ': admins can override the rules') }
    }
    return ($L -join "`r`n")
}

# ---------------- club setup: buttons ----------------
$cmbClubOrg.Add_SelectedIndexChanged({ if ($script:clubLoading) { return }; Invoke-Safe { Refresh-ClubRepos; Refresh-ClubMembers } })
$btnClubRefresh.Add_Click({ Invoke-Safe { Refresh-ClubOrgs } })
$btnClubOrgNew.Add_Click({ Open-Web 'https://github.com/account/organizations/new?plan=free'; Write-Log 'GitHub opened in your browser. Create the organization (Free plan), then come back and press Refresh.' })
$btnClubGrant.Add_Click({ Invoke-Safe {
    Need-Auth
    Write-Log 'A black window will open. Follow it once (copy the code into the browser, approve), WAIT for "Logged in", then press any key to close it.'
    Run-GhWindow 'auth refresh --hostname github.com --scopes admin:org'
    Update-Status
    Update-ClubPerm
    if (Club-HasScope) { Write-Log 'Team permission granted.' } else { Write-Log 'The permission is still missing - see the black window message, then try again.' }
} })
$btnClubOpen.Add_Click({
    $o = [string]$cmbClubOrg.SelectedItem; $r = [string]$cmbClubRepo.SelectedItem
    if ($o -and $r) { Open-Web ('https://github.com/' + $o + '/' + $r) } elseif ($o) { Open-Web ('https://github.com/' + $o) } else { Write-Log 'Pick a club first.' }
})
$btnClubRepoNew.Add_Click({ Invoke-Safe {
    Need-Auth
    $org = Club-Org
    $f = Ask-Form 'New club project' @(
        @{ Key = 'name'; Label = 'Project name (letters, numbers and dashes)'; Type = 'text'; Default = '' },
        @{ Key = 'desc'; Label = 'Short description (optional)'; Type = 'text'; Default = '' },
        @{ Key = 'vis'; Label = 'Who can see it'; Type = 'combo'; Items = @('Public - anyone can see it (safety rules are free)', 'Private - club only (safety rules need a paid plan)'); Default = 'Public - anyone can see it (safety rules are free)' }
    ) 'Create project'
    if (-not $f) { return }
    if (-not $f.name.Trim()) { throw 'Type a name for the project.' }
    $name = Safe-Name $f.name
    try {
        $new = Api-Call 'POST' ('orgs/' + $org + '/repos') @{ name = $name; description = [string]$f.desc; private = ($f.visIndex -eq 1); auto_init = $true } $null
        $def = [string]$new.default_branch; if (-not $def) { $def = 'main' }
        $null = Ensure-StagingBranch $org $name $def
    } catch { throw (Club-Explain $_.Exception.Message) }
    Write-Log ('Created ' + $org + '/' + $name + ' with a staging branch.')
    Refresh-ClubRepos
    $ix = $cmbClubRepo.Items.IndexOf($name); if ($ix -ge 0) { $cmbClubRepo.SelectedIndex = $ix }
    if (Confirm-Box ('Project created.' + "`n`n" + 'Apply the safety rules and give the club roles access to it now?') 'GitDock - new project') {
        Need-ClubPerm
        $txt = Apply-ClubRules $org $name
        Show-Text 'Safety rules' $txt
    }
    Set-State 'Project ready.'
} })
$btnClubInvite.Add_Click({ Invoke-Safe {
    Need-Auth; Need-ClubPerm
    $org = Club-Org
    $items = @($script:ClubRoles | ForEach-Object { $_.Label }) + @($script:AdminLabel)
    $f = Ask-Form 'Invite a person' @(
        @{ Key = 'who'; Label = 'Their GitHub username (or their email address)'; Type = 'text'; Default = '' },
        @{ Key = 'role'; Label = 'Role'; Type = 'combo'; Items = $items; Default = $items[0] }
    ) 'Send invite'
    if (-not $f) { return }
    $who = $f.who.Trim().TrimStart('@')
    if (-not $who) { throw 'Type a GitHub username or an email address.' }
    $isMail = ($who -match '^[^@\s]+@[^@\s]+\.[^@\s]+$')
    $ri = [int]$f.roleIndex
    $isAdmin = ($ri -ge $script:ClubRoles.Count)
    if (-not $isMail) {
        $u = Club-Try 'GET' ('users/' + $who) $null
        if (-not $u) { throw ('GitHub has no user called "' + $who + '". Check the spelling, or invite by email instead.') }
    }
    try {
        $ids = Ensure-ClubTeams $org
        $repo = [string]$cmbClubRepo.SelectedItem
        if ($repo) { Grant-ClubTeams $org $repo }
        if ($isAdmin) {
            if ($isMail) { $null = Api-Call 'POST' ('orgs/' + $org + '/invitations') @{ email = $who; role = 'admin'; team_ids = @([int64]$ids['club-leads']) } $null }
            else {
                $null = Api-Call 'PUT' ('orgs/' + $org + '/memberships/' + $who) @{ role = 'admin' } $null
                $null = Api-Call 'PUT' ('orgs/' + $org + '/teams/club-leads/memberships/' + $who) @{ role = 'member' } $null
            }
        } else {
            $slug = $script:ClubRoles[$ri].Slug
            if ($isMail) { $null = Api-Call 'POST' ('orgs/' + $org + '/invitations') @{ email = $who; role = 'direct_member'; team_ids = @([int64]$ids[$slug]) } $null }
            else { $null = Api-Call 'PUT' ('orgs/' + $org + '/teams/' + $slug + '/memberships/' + $who) @{ role = 'member' } $null }
        }
    } catch { throw (Club-Explain $_.Exception.Message) }
    Write-Log ('Invitation sent to ' + $who + '. They must accept it (GitHub emails them; they can also open github.com/notifications).')
    Refresh-ClubMembers
    Set-State 'Invitation sent.'
} })
$btnClubRole.Add_Click({ Invoke-Safe {
    Need-Auth; Need-ClubPerm
    $org = Club-Org
    $tag = Sel-Tag $lvClub
    if (-not $tag) { throw 'Click a person in the list first.' }
    if ($tag.Pending) { throw 'This invitation has not been accepted yet. Remove it and invite again with the right role.' }
    if ([string]$tag.Login -eq [string]$script:Auth.Login) { throw 'You cannot change your own role here, so the club is never left without an admin.' }
    $items = @($script:ClubRoles | ForEach-Object { $_.Label }) + @($script:AdminLabel)
    $cur = $items[0]
    foreach ($r in $script:ClubRoles) { if ($r.Name -eq $tag.Role) { $cur = $r.Label } }
    if ($tag.Role -eq 'Admin') { $cur = $script:AdminLabel }
    $f = Ask-Form ('New role for ' + $tag.Login) @(@{ Key = 'role'; Label = 'Role'; Type = 'combo'; Items = $items; Default = $cur }) 'Change role'
    if (-not $f) { return }
    $ri = [int]$f.roleIndex
    if ($tag.Role -eq 'Admin' -and $ri -lt $script:ClubRoles.Count) {
        if (-not (Confirm-Box ($tag.Login + ' is an admin. Make them a ' + $script:ClubRoles[$ri].Name + ' instead? They lose admin rights.') 'GitDock - change role')) { return }
    }
    try { Set-ClubRole $org $tag.Login $ri } catch { throw (Club-Explain $_.Exception.Message) }
    Write-Log ('Role of ' + $tag.Login + ' changed.')
    Refresh-ClubMembers
    Set-State 'Role changed.'
} })
$btnClubRemove.Add_Click({ Invoke-Safe {
    Need-Auth; Need-ClubPerm
    $org = Club-Org
    $tag = Sel-Tag $lvClub
    if (-not $tag) { throw 'Click a person in the list first.' }
    if ([string]$tag.Login -eq [string]$script:Auth.Login) { throw 'You cannot remove yourself here, so the club is never left without an admin.' }
    if (-not (Confirm-Box ('Remove ' + $tag.Login + ' from ' + $org + '?' + "`n`n" + 'They lose access to all club projects. Work they already shared stays.') 'GitDock - remove person')) { return }
    try {
        if ($tag.Pending) { $null = Api-Call 'DELETE' ('orgs/' + $org + '/invitations/' + $tag.Id) $null $null }
        else { $null = Api-Call 'DELETE' ('orgs/' + $org + '/members/' + $tag.Login) $null $null }
    } catch { throw (Club-Explain $_.Exception.Message) }
    Write-Log ($tag.Login + ' was removed.')
    Refresh-ClubMembers
    Set-State 'Person removed.'
} })
$btnClubApply.Add_Click({ Invoke-Safe {
    Need-Auth; Need-ClubPerm
    $org = Club-Org; $repo = Club-Repo
    $msg = 'Apply the safety rules to ' + $org + '/' + $repo + '?' + "`n`n" + 'This creates the role teams, makes sure a staging branch exists, and protects staging and main. No code is deleted.'
    if (-not (Confirm-Box $msg 'GitDock - safety rules')) { return }
    try { $txt = Apply-ClubRules $org $repo } catch { throw (Club-Explain $_.Exception.Message) }
    Set-State 'Safety rules applied.'
    Show-Text 'Safety rules' $txt
} })
$btnClubCheck.Add_Click({ Invoke-Safe {
    Need-Auth
    $org = Club-Org; $repo = Club-Repo
    try { $txt = Check-ClubRules $org $repo } catch { throw (Club-Explain $_.Exception.Message) }
    Set-State 'Rules checked.'
    Show-Text 'Current rules' $txt
} })

# ---------------- phase 2: simple flow ----------------
# Start a task / Send for review / Get latest: plain-language wrappers for branch, pull request and pull.
function Flow-Ref($dir, $ref) {
    return ((Run-Cmd $script:Git @('rev-parse', '--verify', '--quiet', $ref) $dir).Code -eq 0)
}
# the branch that reviewed work flows into: staging when the club has one, else the default branch
function Flow-Base($dir, $full) {
    if (Flow-Ref $dir 'refs/remotes/origin/staging') { return 'staging' }
    $r = Run-Cmd $script:Git @('symbolic-ref', '--short', 'refs/remotes/origin/HEAD') $dir
    if ($r.Code -eq 0 -and $r.Out.Trim() -match '^origin/(.+)$') { return $Matches[1].Trim() }
    foreach ($b in @('main', 'master')) { if (Flow-Ref $dir ('refs/remotes/origin/' + $b)) { return $b } }
    if ($full -and $script:Gh) {
        $d = (Run-Cmd $script:Gh @('repo', 'view', $full, '--json', 'defaultBranchRef', '--jq', '.defaultBranchRef.name')).Out.Trim()
        if ($d) { return $d }
    }
    return 'main'
}
function Flow-IsShared($branch, $base) {
    return (($branch -eq $base) -or (@('main', 'master', 'staging', 'develop') -contains [string]$branch))
}
function Flow-Slug($t) {
    $s = (([string]$t).ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    if ($s.Length -gt 40) { $s = $s.Substring(0, 40).Trim('-') }
    return $s
}
function Flow-Dirty($dir) {
    $r = Run-Cmd $script:Git @('-c', 'core.quotepath=false', 'status', '--porcelain') $dir
    return @($r.Out -split "`n" | Where-Object { $_.Trim() }).Count
}
function Flow-Identity($dir) {
    if (-not (Run-Cmd $script:Git @('config', '--get', 'user.name') $dir).Out.Trim()) {
        $null = Run-Cmd $script:Git @('config', 'user.name', [string]$script:Auth.Login) $dir
    }
    if (-not (Run-Cmd $script:Git @('config', '--get', 'user.email') $dir).Out.Trim()) {
        $null = Run-Cmd $script:Git @('config', 'user.email', ([string]$script:Auth.Id + '+' + [string]$script:Auth.Login + '@users.noreply.github.com')) $dir
    }
}
function Flow-Fetch($dir) {
    $f = Run-Cmd $script:Git @('fetch', 'origin', '--prune') $dir
    if ($f.Code -ne 0) { Write-Log ('Could not reach GitHub, using what this computer already knows: ' + (($f.Err + ' ' + $f.Out).Trim())); return $false }
    return $true
}
function Clear-Flow($msg) {
    $lblFlowProj.Text = $msg
    foreach ($l in @($lblFlowBranch, $lblFlowBase, $lblFlowChanges, $lblFlowSync)) { $l.Text = '' }
    Fill-List $lvFlow @()
    $btnFlowBack.Enabled = $false
}
function Refresh-Flow([bool]$fetch = $false) {
    $p = $script:cur
    if (-not $p) { Clear-Flow 'Add a project first (top of the window).'; return }
    if (-not $script:Git) { Detect-Tools }
    $dir = Get-RepoDir $p
    if (-not $script:Git -or -not $dir -or -not (Test-Path -LiteralPath (Join-Path $dir '.git'))) {
        Clear-Flow 'This project has no git history yet. Run Commit & Build once first.'; return
    }
    $full = Get-OriginFull $dir
    if (-not $full) { Clear-Flow 'This project is not linked to GitHub yet. Run Commit & Build once first.'; return }
    if ($fetch) { $null = Flow-Fetch $dir }
    $branch = Get-Branch $dir
    $base = Flow-Base $dir $full
    $lblFlowProj.Text = 'Project: ' + $full
    if (Flow-IsShared $branch $base) { $lblFlowBranch.Text = 'You are on: ' + $branch + '  (the shared version)' }
    else { $lblFlowBranch.Text = 'Your task: ' + $branch }
    $lblFlowBase.Text = 'Reviewed work is collected in: ' + $base
    $dirty = Flow-Dirty $dir
    if ($dirty -eq 0) { $lblFlowChanges.Text = 'No unsent changes.' } else { $lblFlowChanges.Text = [string]$dirty + ' file(s) changed and not sent yet.' }
    $lblFlowSync.Text = ''
    if (Flow-Ref $dir ('refs/remotes/origin/' + $base)) {
        $c = Run-Cmd $script:Git @('rev-list', '--left-right', '--count', ('origin/' + $base + '...HEAD')) $dir
        if ($c.Code -eq 0 -and $c.Out.Trim() -match '^(\d+)\s+(\d+)$') {
            $lblFlowSync.Text = 'Compared with ' + $base + ': ' + $Matches[2] + ' of yours not in it yet, ' + $Matches[1] + ' new from others.'
        }
    }
    $btnFlowBack.Text = 'Back to ' + $base
    $btnFlowBack.Enabled = ($branch -ne $base)
    Fill-List $lvFlow @()
    if ($script:Auth) {
        try {
            $r = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--author', '@me', '--state', 'open', '--limit', '30', '--json', 'number,title,headRefName,reviewDecision,isDraft,url')
            $rows = @()
            foreach ($pr in @(Parse-Json $r 'List your requests' | Where-Object { $_ })) {
                $st = 'Waiting for review'; $col = $null
                if ([string]$pr.reviewDecision -eq 'APPROVED') { $st = 'Approved'; $col = $cOk }
                elseif ([string]$pr.reviewDecision -eq 'CHANGES_REQUESTED') { $st = 'Changes requested'; $col = $cWarn }
                elseif ($pr.isDraft) { $st = 'Draft' }
                $rows += [pscustomobject]@{ Cells = @(('#' + [string]$pr.number), [string]$pr.title, $st); Tag = $pr; Color = $col }
            }
            Fill-List $lvFlow $rows
        } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; Write-Log ('Could not read your requests: ' + $_.Exception.Message) }
    }
    Set-State ('Simple flow - ' + $full + ' (' + $branch + ')')
}

$btnFlowRefresh.Add_Click({ Invoke-Safe { Refresh-Flow $true } })
$btnFlowOpen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvFlow
    if ($t -and $t.url) { Open-Web ([string]$t.url) } else { Open-Web ('https://github.com/' + $full + '/pulls') }
} })
$btnFlowStart.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    $name = $txtFlowTask.Text.Trim()
    if (-not $name) { throw 'Type what you are going to work on first, for example "fix login screen".' }
    Flow-Identity $dir
    Set-State 'Getting the latest from GitHub...'
    $null = Flow-Fetch $dir
    $base = Flow-Base $dir $full
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('GitHub has no branch called ' + $base + ' for this project yet, so a task cannot start from it. Run Commit & Build once first.') }
    $slug = Flow-Slug $name
    if (-not $slug) { $slug = 'task-' + (Get-Date -Format 'yyyyMMdd-HHmm') }
    $bn = 'task/' + $slug; $n = 2
    while ((Flow-Ref $dir ('refs/heads/' + $bn)) -or (Flow-Ref $dir ('refs/remotes/origin/' + $bn))) { $bn = 'task/' + $slug + '-' + $n; $n++ }
    if ((Flow-Dirty $dir) -gt 0) {
        if (-not (Confirm-Box ('You have changes that are not sent yet.' + "`n`n" + 'They will come along into the new task. Start the task anyway?') 'GitDock - start a task')) { return }
    }
    Must (Run-Cmd $script:Git @('checkout', '-b', $bn, '--no-track', ('origin/' + $base)) $dir) 'Start the task'
    $txtFlowTask.Text = ''
    $txtFlowTitle.Text = $name
    Write-Log ('Task started: you are now working on "' + $bn + '", a copy of the latest ' + $base + '.')
    Refresh-Flow $false
    Set-State 'Task started. Make your changes, then click "Send for review".'
} })
$btnFlowSend.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    Flow-Identity $dir
    $branch = Get-Branch $dir
    Set-State 'Checking GitHub...'
    $null = Flow-Fetch $dir
    $base = Flow-Base $dir $full
    if (Flow-IsShared $branch $base) { throw ('You are on ' + $branch + ', the shared version. Click "Start a task" first so your work gets its own place (your changes come along), then send it for review.') }
    $title = $txtFlowTitle.Text.Trim()
    if (-not $title) { throw 'Type a short title for your reviewer first.' }
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('GitHub has no branch called ' + $base + ' to send your work to.') }
    Set-State 'Saving your changes...'
    Must (Run-Cmd $script:Git @('add', '-A') $dir) 'git add'
    Check-Staged $dir
    $dq = Run-Cmd $script:Git @('diff', '--cached', '--quiet') $dir
    if ($dq.Code -eq 1) {
        $mf = Join-Path $TmpDir 'commitmsg.txt'
        Write-File $mf $title
        Must (Run-Cmd $script:Git @('commit', '-F', $mf) $dir) 'git commit'
        Write-Log ('Saved: ' + $title)
    } elseif ($dq.Code -ne 0) {
        throw ('Could not check your changes: ' + (($dq.Err + ' ' + $dq.Out).Trim()))
    }
    $cnt = Run-Cmd $script:Git @('rev-list', '--count', ('origin/' + $base + '..HEAD')) $dir
    $ahead = 0
    if ($cnt.Code -eq 0 -and $cnt.Out.Trim() -match '^\d+$') { $ahead = [int]$cnt.Out.Trim() }
    if ($ahead -lt 1) { throw ('Nothing to send yet: your task has no changes compared with ' + $base + '. Make some changes first.') }
    Set-State 'Sending your work to GitHub...'
    Must (Run-Cmd $script:Git @('push', '-u', 'origin', 'HEAD') $dir) 'Send to GitHub'
    $url = ''
    try {
        $ex = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--head', $branch, '--state', 'open', '--json', 'number,url')
        $found = @(Parse-Json $ex 'Look for an existing request' | Where-Object { $_ })
        if ($found.Count -gt 0) { $url = [string]$found[0].url }
    } catch { if ($_.Exception.Message -eq 'Cancelled') { throw } }
    if ($url) {
        Write-Log ('Your open review request was updated with the new work: ' + $url)
    } else {
        Set-State 'Opening the review request...'
        $bf = Join-Path $TmpDir 'body.md'
        Write-File $bf ([string]$txtFlowBody.Text)
        $r = Run-Cmd $script:Gh @('pr', 'create', '-R', $full, '--head', $branch, '--base', $base, '--title', $title, '--body-file', $bf)
        Must $r 'Open the review request'
        if ($r.Out -match '(https://\S+)') { $url = $Matches[1] }
        Write-Log ('Sent for review: ' + $url)
    }
    $txtFlowTitle.Text = ''; $txtFlowBody.Text = ''
    Refresh-Flow $false
    Set-State 'Sent for review. A teammate will look at it.'
} })
$btnFlowLatest.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    Flow-Identity $dir
    Set-State 'Getting the latest from GitHub...'
    Must (Run-Cmd $script:Git @('fetch', 'origin', '--prune') $dir) 'Get latest'
    $branch = Get-Branch $dir
    $base = Flow-Base $dir $full
    if ((Flow-Dirty $dir) -gt 0) {
        if (-not (Confirm-Box ('You have changes that are not sent yet.' + "`n`n" + 'They are set aside while updating and put back afterwards. Continue?') 'GitDock - get latest')) { return }
    }
    if (Flow-IsShared $branch $base) {
        if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $branch))) { throw ('GitHub has no branch called ' + $branch + ', so there is nothing to get.') }
        $r = Run-Cmd $script:Git @('merge', '--ff-only', '--autostash', ('origin/' + $branch)) $dir
        if ($r.Code -ne 0) { throw ('Could not update ' + $branch + ' (it has changes of its own that GitHub does not have). ' + (($r.Err + ' ' + $r.Out).Trim())) }
    } else {
        $r = Run-Cmd $script:Git @('merge', '--no-edit', '--autostash', ('origin/' + $base)) $dir
        if ($r.Code -ne 0) {
            $null = Run-Cmd $script:Git @('merge', '--abort') $dir
            throw ('Your task and the latest ' + $base + ' changed the same lines, so they could not be combined automatically. The merge was cancelled and your work is untouched. Ask a teammate for help, or resolve it in History & Branches. Details: ' + (($r.Err + ' ' + $r.Out).Trim()))
        }
    }
    if (($r.Out + ' ' + $r.Err) -match 'Already up.to.date') { Write-Log 'You already have the latest.' } else { Write-Log 'Updated with the latest from GitHub.'; Log-Out $r }
    Refresh-Flow $false
    Set-State 'You have the latest.'
} })
$btnFlowBack.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    $base = Flow-Base $dir $full
    if ((Flow-Dirty $dir) -gt 0) { throw 'You have changes that are not sent yet. Click "Send for review" first, so they are not lost or mixed into the shared version.' }
    Must (Run-Cmd $script:Git @('checkout', $base) $dir) ('Switch to ' + $base)
    Write-Log ('Back on ' + $base + '. Click "Get latest" to bring it up to date.')
    Refresh-Flow $false
} })
# ---------------- phase 3 (part A): review inbox ----------------
function Refresh-Inbox {
    if ($cmbInbox.SelectedIndex -eq 2) { Refresh-Received; return }
    $full = Need-Repo
    $q = 'review-requested:@me'
    if ($cmbInbox.SelectedIndex -eq 1) { $q = '-author:@me' }
    $r = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--state', 'open', '--limit', '50', ('--search=' + $q), '--json', 'number,title,author,headRefName,createdAt,url')
    $rows = @()
    foreach ($pr in @(Parse-Json $r 'List review requests' | Where-Object { $_ })) {
        $who = ''
        if ($pr.author) { $who = [string]$pr.author.login }
        $rows += [pscustomobject]@{ Cells = @(('#' + [string]$pr.number), [string]$pr.title, $who, [string]$pr.headRefName, (Fmt-Date $pr.createdAt)); Tag = $pr; Color = $null }
    }
    Fill-List $lvInbox $rows
    if ($rows.Count -eq 0) { Set-State 'Nothing waiting here.' } else { Set-State ([string]$rows.Count + ' request(s) in ' + $full + '.') }
}
$cmbInbox.Add_SelectedIndexChanged({ if (-not $script:suspend) { Invoke-Safe { Refresh-Inbox } } })
$btnInRefresh.Add_Click({ Invoke-Safe { Refresh-Inbox } })
$btnInOpen.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Sel-Tag $lvInbox
    if ($t -and $t.url) { Open-Web ([string]$t.url) } else { Open-Web ('https://github.com/' + $full + '/pulls') }
} })
$btnInRead.Add_Click({ Invoke-Safe {
    if ($cmbInbox.SelectedIndex -eq 2) { Read-Received; return }
    $full = Need-Repo
    $t = Sel-Tag $lvInbox
    if (-not $t) { throw 'Click a request in the list first.' }
    Set-State ('Reading request #' + $t.number + '...')
    $r = Run-Cmd $script:Gh @('pr', 'diff', [string]$t.number, '-R', $full, '--color=never')
    Must $r 'Read the changes'
    $txt = [string]$r.Out
    if (-not $txt.Trim()) { $txt = 'This request has no changes to show.' }
    if ($txt.Length -gt 300000) { $txt = $txt.Substring(0, 300000) + "`n`n... (cut: the changes are very long. Open the request on GitHub to see the rest.)" }
    Set-State 'Ready.'
    Show-Text ('#' + $t.number + '  ' + $t.title) $txt
} })

# ---------------- phase 3 (part B): approve / request changes / comment ----------------
function Inbox-Pick {
    if ($cmbInbox.SelectedIndex -eq 2) { throw 'This is work received as a file. Click "Send to GitHub for review" first; approving happens on the review request that opens.' }
    $t = Sel-Tag $lvInbox
    if (-not $t) { throw 'Click a request in the list first.' }
    return $t
}
$btnInApprove.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Inbox-Pick
    if (-not (Confirm-Box ('Approve request #' + $t.number + '?' + "`n`n" + [string]$t.title + "`n`n" + 'Approving says the changes are good to join the shared version.') 'GitDock - approve')) { return }
    Set-State 'Approving...'
    Must (Run-Cmd $script:Gh @('pr', 'review', [string]$t.number, '-R', $full, '--approve')) 'Approve'
    Write-Log ('Approved #' + $t.number + '.')
    Refresh-Inbox
    Set-State ('Approved #' + $t.number + '.')
} })
$btnInChanges.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Inbox-Pick
    $c = Ask-Input 'Request changes' ('What should be changed in #' + $t.number + '?') '' $true
    if ($null -eq $c -or -not $c.Trim()) { return }
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf $c
    Set-State 'Sending your note...'
    Must (Run-Cmd $script:Gh @('pr', 'review', [string]$t.number, '-R', $full, '--request-changes', '--body-file', $bf)) 'Request changes'
    Write-Log ('Asked for changes on #' + $t.number + '.')
    Refresh-Inbox
    Set-State ('Asked for changes on #' + $t.number + '.')
} })
$btnInComment.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $t = Inbox-Pick
    $c = Ask-Input 'Comment' ('Your note on #' + $t.number + ':') '' $true
    if ($null -eq $c -or -not $c.Trim()) { return }
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf $c
    Set-State 'Sending your note...'
    Must (Run-Cmd $script:Gh @('pr', 'comment', [string]$t.number, '-R', $full, '--body-file', $bf)) 'Comment'
    Write-Log ('Commented on #' + $t.number + '.')
    Set-State ('Commented on #' + $t.number + '.')
} })

# ---------------- phase 4 (part A): pipeline board (read-only) ----------------
function Pipe-Get($endpoint) {
    try { return (Api-Call 'GET' $endpoint $null $null) } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; return $null }
}
function Refresh-Pipeline {
    $full = Need-Repo
    foreach ($k in 0..4) { $lblPipeBig[$k].Text = '-'; $lblPipeSub[$k].Text = ''; $lblPipeBig[$k].ForeColor = $cText }
    Set-State 'Reading the pipeline from GitHub...'
    $repo = Pipe-Get ('repos/' + $full)
    if (-not $repo) { throw ('Could not read ' + $full + ' on GitHub. Check that you are signed in and have access.') }
    $def = [string]$repo.default_branch
    $hasStg = [bool](Pipe-Get ('repos/' + $full + '/git/ref/heads/staging'))

    # Working and In review
    $open = @()
    try {
        $r = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--state', 'open', '--limit', '100', '--json', 'number,headRefName,isDraft')
        $open = @(Parse-Json $r 'List requests' | Where-Object { $_ })
    } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; Write-Log ('Could not list requests: ' + $_.Exception.Message) }
    $review = @($open | Where-Object { -not $_.isDraft })
    $drafts = @($open | Where-Object { $_.isDraft })
    $heads = @($open | ForEach-Object { [string]$_.headRefName })
    $tasks = @()
    try {
        $tasks = @(Api-List ('repos/' + $full + '/branches?per_page=100') $null | ForEach-Object { [string]$_.name } | Where-Object { $_ -like 'task/*' -and ($heads -notcontains $_) })
    } catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; Write-Log ('Could not list branches: ' + $_.Exception.Message) }
    $lblPipeBig[0].Text = [string]($tasks.Count + $drafts.Count)
    $lblPipeSub[0].Text = 'task(s) started, not sent for review yet'
    $lblPipeBig[1].Text = [string]$review.Count
    $lblPipeSub[1].Text = 'request(s) waiting for approval'

    # Staging
    if (-not $hasStg) {
        $lblPipeSub[2].Text = 'No staging branch yet. Create it on the Club setup page.'
    } else {
        $cmp = Pipe-Get ('repos/' + $full + '/compare/' + $def + '...staging')
        if ($cmp) { $lblPipeBig[2].Text = [string]$cmp.ahead_by; $lblPipeSub[2].Text = 'approved change(s) on staging, not in ' + $def + ' yet' }
        else { $lblPipeSub[2].Text = 'Could not compare staging with ' + $def + '.' }
    }

    # Testing: newest automatic test run on staging (or the default branch when there is no staging)
    $tb = 'staging'; if (-not $hasStg) { $tb = $def }
    $runs = Pipe-Get ('repos/' + $full + '/actions/runs?branch=' + $tb + '&per_page=1')
    if ($runs -and @($runs.workflow_runs).Count -gt 0) {
        $w = @($runs.workflow_runs)[0]
        $big = 'Running'; $col = $cWarn
        if ([string]$w.status -eq 'completed') {
            if ([string]$w.conclusion -eq 'success') { $big = 'Passing'; $col = $cOk }
            elseif ([string]$w.conclusion -eq 'failure') { $big = 'Failing'; $col = $cErr }
            else { $big = [string]$w.conclusion; $col = $cWarn }
        }
        $lblPipeBig[3].Text = $big; $lblPipeBig[3].ForeColor = $col
        $lblPipeSub[3].Text = [string]$w.name + ' on ' + $tb + ', ' + (Fmt-Date $w.created_at)
    } else {
        $lblPipeBig[3].Text = 'No tests'
        $lblPipeSub[3].Text = 'No automatic test run found on ' + $tb + '.'
    }

    # Production: newest release, else newest change on the default branch
    $rel = Pipe-Get ('repos/' + $full + '/releases/latest')
    $cm = Pipe-Get ('repos/' + $full + '/commits/' + $def)
    $msg = ''
    if ($cm) { $msg = (([string]$cm.commit.message) -split "`n")[0] }
    if ($rel -and $rel.tag_name) {
        $lblPipeBig[4].Text = [string]$rel.tag_name
        $lblPipeSub[4].Text = 'latest release, ' + (Fmt-Date $rel.published_at) + '. On ' + $def + ': ' + $msg
    } elseif ($cm) {
        $lblPipeBig[4].Text = ([string]$cm.sha).Substring(0, 7)
        $lblPipeSub[4].Text = 'On ' + $def + ': ' + $msg
    } else {
        $lblPipeSub[4].Text = 'Could not read ' + $def + '.'
    }
    Set-State ('Pipeline of ' + $full + ' (staging: ' + $hasStg + ').')
}
$btnPipeRefresh.Add_Click({ Invoke-Safe { Refresh-Pipeline } })
$btnPipeOpen.Add_Click({ Invoke-Safe { $full = Need-Repo; Open-Web ('https://github.com/' + $full) } })

# ---------------- phase 4 (part B1): promote to production ----------------
function Pipe-IsLead($full) {
    $org = ([string]$full -split '/')[0]
    $m = Pipe-Get ('orgs/' + $org + '/teams/club-leads/memberships/' + [string]$script:Auth.Login)
    return [bool]($m -and ([string]$m.state -eq 'active'))
}
$btnPipePromote.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $repo = Pipe-Get ('repos/' + $full)
    if (-not $repo) { throw ('Could not read ' + $full + ' on GitHub. Check that you are signed in and have access.') }
    if ([string]$repo.owner.type -ne 'Organization') { throw 'Promote works for club projects (inside an organization). Set the club up on the Club setup page first.' }
    if (-not (Pipe-IsLead $full)) { throw 'Only Leads can promote to production. Ask a Lead (or an admin of the club) to do this step.' }
    $def = [string]$repo.default_branch
    if (-not (Pipe-Get ('repos/' + $full + '/git/ref/heads/staging'))) { throw 'There is no staging branch yet. Create it on the Club setup page.' }
    $cmp = Pipe-Get ('repos/' + $full + '/compare/' + $def + '...staging')
    if ($cmp -and [int]$cmp.ahead_by -lt 1) { throw ('Nothing to promote: staging has no new changes compared with ' + $def + '.') }
    $ex = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--head', 'staging', '--base', $def, '--state', 'open', '--json', 'number,url')
    $found = @(Parse-Json $ex 'Look for an existing release request' | Where-Object { $_ })
    if ($found.Count -gt 0) {
        Write-Log ('A release request is already open: ' + [string]$found[0].url)
        Set-State 'A release request is already open. See the log for the link.'
        return
    }
    if (-not (Confirm-Box ('Promote staging to production (' + $def + ')?' + "`n`n" + 'This opens a release request. It still needs the approvals your club rules ask for before it goes live.') 'GitDock - promote')) { return }
    Set-State 'Opening the release request...'
    $bf = Join-Path $TmpDir 'body.md'
    Write-File $bf ('Promote staging to production. Opened with GitDock by ' + [string]$script:Auth.Login + '.')
    $r = Run-Cmd $script:Gh @('pr', 'create', '-R', $full, '--head', 'staging', '--base', $def, '--title', ('Release ' + (Get-Date -Format 'yyyy-MM-dd')), '--body-file', $bf)
    Must $r 'Open the release request'
    $url = ''
    if ($r.Out -match '(https://\S+)') { $url = $Matches[1] }
    Write-Log ('Release request opened: ' + $url)
    Refresh-Pipeline
    Set-State 'Release request opened. It goes live once it is approved and merged.'
} })

# ---------------- phase 4 (part B2): undo release ----------------
$btnPipeUndo.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $repo = Pipe-Get ('repos/' + $full)
    if (-not $repo) { throw ('Could not read ' + $full + ' on GitHub. Check that you are signed in and have access.') }
    if ([string]$repo.owner.type -ne 'Organization') { throw 'Undo release works for club projects (inside an organization). Set the club up on the Club setup page first.' }
    if (-not (Pipe-IsLead $full)) { throw 'Only Leads can undo a release. Ask a Lead (or an admin of the club) to do this step.' }
    $def = [string]$repo.default_branch
    Set-State 'Looking for the newest release...'
    $r = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--head', 'staging', '--base', $def, '--state', 'merged', '--limit', '10', '--json', 'number,title,url,id,mergedAt')
    $merged = @(Parse-Json $r 'Look for the newest release' | Where-Object { $_ } | Sort-Object { [string]$_.mergedAt } -Descending)
    if ($merged.Count -lt 1) { throw ('Nothing to undo: no release request from staging into ' + $def + ' has been merged yet.') }
    $p = $merged[0]
    $title = 'Undo ' + [string]$p.title
    $ex = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--base', $def, '--state', 'open', '--limit', '100', '--json', 'number,title,url')
    $dup = @(Parse-Json $ex 'Look for an existing undo request' | Where-Object { $_ -and ([string]$_.title -eq $title) })
    if ($dup.Count -gt 0) {
        Write-Log ('An undo request is already open: ' + [string]$dup[0].url)
        Set-State 'An undo request is already open. See the log for the link.'
        return
    }
    if (-not (Confirm-Box ('Undo the newest release (#' + [string]$p.number + ', ' + [string]$p.title + ')?' + "`n`n" + 'This opens a request that reverses that release on ' + $def + '. Nothing is deleted. It still needs the approvals your club rules ask for before it goes live.') 'GitDock - undo release')) { return }
    Set-State 'Opening the undo request...'
    $body = 'Reverses release #' + [string]$p.number + '. Opened with GitDock by ' + [string]$script:Auth.Login + '.'
    $q = 'mutation($id:ID!,$t:String!,$b:String!){revertPullRequest(input:{pullRequestId:$id,title:$t,body:$b}){revertPullRequest{number url}}}'
    $g = Run-Cmd $script:Gh @('api', 'graphql', '-f', ('query=' + $q), '-f', ('id=' + [string]$p.id), '-f', ('t=' + $title), '-f', ('b=' + $body))
    Must $g 'Open the undo request'
    $url = ''
    try { $url = [string](($g.Out | ConvertFrom-Json).data.revertPullRequest.revertPullRequest.url) } catch { }
    Write-Log ('Undo request opened: ' + $url)
    Write-Log ('Note: staging still holds the undone changes. Fix them (or remove them from staging) before the next promote, or they will go live again.')
    Refresh-Pipeline
    Set-State 'Undo request opened. The release is reversed once it is approved and merged.'
} })
# ---------------- phase 5 (part B): activity page ----------------
function Refresh-Activity {
    if (-not (Test-Path -LiteralPath $ActivityFile)) { $txtAct.Text = 'Nothing recorded yet.'; return }
    $lines = @(Get-Content -LiteralPath $ActivityFile -Tail 500 -Encoding UTF8)
    [array]::Reverse($lines)
    $txtAct.Text = ($lines -join "`r`n")
    $txtAct.SelectionStart = 0
    $txtAct.ScrollToCaret()
    Set-State ('Activity: the newest ' + $lines.Count + ' line(s).')
}
$btnActRefresh.Add_Click({ Invoke-Safe { Refresh-Activity } })
$btnActFolder.Add_Click({ Invoke-Safe { Open-Web $AppDir } })
$btnActCopy.Add_Click({ Invoke-Safe { if ($txtAct.Text) { [System.Windows.Forms.Clipboard]::SetText($txtAct.Text); Set-State 'Copied to the clipboard.' } } })
# ---------------- phase 5 (part C): backups (mirror copies) ----------------
$BackupRoot = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'GitDock Backups'
function Backup-Dir($full) { return (Join-Path $BackupRoot ((([string]$full) -replace '[\\/]', '__') + '.git')) }
function Backup-Repo($full, $tok) {
    New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null
    $dest = Backup-Dir $full
    if (Test-Path -LiteralPath (Join-Path $dest 'HEAD')) {
        $c = Git-As $tok @('remote', 'update') $dest
        $what = 'updated'
    } else {
        $c = Git-As $tok @('clone', '--mirror', ('https://github.com/' + $full + '.git'), $dest) $BackupRoot
        $what = 'created'
    }
    Must $c ('Backup of ' + $full)
    [IO.File]::WriteAllText((Join-Path $dest 'gitdock-last-backup.txt'), (Get-Date).ToString('o'))
    Write-Log ('Backup of ' + $full + ' ' + $what + ': ' + $dest)
}
function Refresh-Backups {
    $rows = @()
    if (Test-Path -LiteralPath $BackupRoot) {
        foreach ($d in @(Get-ChildItem -LiteralPath $BackupRoot -Directory -Filter '*.git' -ErrorAction SilentlyContinue | Sort-Object Name)) {
            $nm = ($d.Name -replace '\.git$', '') -replace '__', '/'
            $when = $d.LastWriteTime
            $mark = Join-Path $d.FullName 'gitdock-last-backup.txt'
            if (Test-Path -LiteralPath $mark) { try { $when = [datetime]((Get-Content -LiteralPath $mark -Raw).Trim()) } catch { } }
            $sz = (Get-ChildItem -LiteralPath $d.FullName -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
            $mb = [Math]::Round(([double]$sz) / 1MB, 1)
            $rows += [pscustomobject]@{ Cells = @($nm, (Fmt-Date $when), [string]$mb, $d.Name); Tag = $d.FullName; Color = $null }
        }
    }
    Fill-List $lvBk $rows
    if ($rows.Count -eq 0) { Set-State 'No backups yet. Select a project and click "Back up this project now".' }
    else { Set-State ([string]$rows.Count + ' backup(s) in ' + $BackupRoot + '.') }
}
$btnBkNow.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $tok = Get-AccToken ([string]$script:Auth.Login)
    Set-State ('Backing up ' + $full + '...')
    Backup-Repo $full $tok
    Refresh-Backups
    Set-State ('Backup of ' + $full + ' is done.')
} })
$btnBkRefresh.Add_Click({ Invoke-Safe { Refresh-Backups } })
$btnBkFolder.Add_Click({ Invoke-Safe { New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null; Start-Process explorer.exe $BackupRoot } })
# ---------------- phase 5 (part D): automatic backups ----------------
$BackupSettingsFile = Join-Path $AppDir 'backup-settings.json'
$script:bkHours = @(1, 6, 12, 24)
$script:bkLoading = $false
function Read-BackupLastRun {
    try {
        if (Test-Path -LiteralPath $BackupSettingsFile) {
            $s = Get-Content -LiteralPath $BackupSettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($s.lastRun) { return [datetime]([string]$s.lastRun) }
        }
    } catch { }
    return $null
}
function Save-BackupSettings($lastRun) {
    try {
        if (-not $lastRun) { $lastRun = Read-BackupLastRun }
        $lr = ''
        if ($lastRun) { $lr = ([datetime]$lastRun).ToString('o') }
        $o = [ordered]@{ enabled = [bool]$chkBkAuto.Checked; hours = [int]$script:bkHours[$cmbBkEvery.SelectedIndex]; lastRun = $lr }
        [IO.File]::WriteAllText($BackupSettingsFile, ($o | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
    } catch { }
}
function Load-BackupSettings {
    $script:bkLoading = $true
    try {
        $on = $false; $idx = 3
        if (Test-Path -LiteralPath $BackupSettingsFile) {
            $s = Get-Content -LiteralPath $BackupSettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
            $on = [bool]$s.enabled
            $h = [int]$s.hours
            if ($script:bkHours -contains $h) { $idx = [array]::IndexOf($script:bkHours, $h) }
        }
        $chkBkAuto.Checked = $on
        $cmbBkEvery.SelectedIndex = $idx
    } catch { }
    $script:bkLoading = $false
}
function Update-BackupNext {
    if (-not $chkBkAuto.Checked) { $lblBkNext.Text = 'Automatic backups are off.'; return }
    $last = Read-BackupLastRun
    if ($last) { $lblBkNext.Text = 'Last run of all projects: ' + (Fmt-Date $last) + '.' }
    else { $lblBkNext.Text = 'Will start within a minute (only while GitDock is open and you are signed in).' }
}
function Backup-All($why) {
    if (-not $script:Auth) { throw 'Please click "Sign in to GitHub" first.' }
    $tok = Get-AccToken ([string]$script:Auth.Login)
    $seen = @{}; $ok = 0; $bad = 0
    foreach ($p in @($script:projects)) {
        $full = $null
        try { $full = Get-OriginFull (Get-RepoDir $p) } catch { }
        if (-not $full -or $seen.ContainsKey(([string]$full).ToLower())) { continue }
        $seen[([string]$full).ToLower()] = $true
        Set-State ('Backing up ' + $full + '...')
        try { Backup-Repo $full $tok; $ok++ }
        catch { if ($_.Exception.Message -eq 'Cancelled') { throw }; $bad++; Write-Log ('Backup of ' + $full + ' FAILED: ' + $_.Exception.Message) }
    }
    Save-BackupSettings (Get-Date)
    Update-BackupNext
    Write-Log ('Backups (' + $why + '): ' + $ok + ' done, ' + $bad + ' failed.')
    Set-State ('Backups: ' + $ok + ' done, ' + $bad + ' failed.')
}
$btnBkAll.Add_Click({ Invoke-Safe { Need-Auth; Backup-All 'manual'; Refresh-Backups } })
$chkBkAuto.Add_CheckedChanged({
    if ($script:bkLoading) { return }
    Save-BackupSettings $null; Update-BackupNext
    if ($chkBkAuto.Checked) { Write-Log 'Automatic backups switched on.' } else { Write-Log 'Automatic backups switched off.' }
})
$cmbBkEvery.Add_SelectedIndexChanged({ if (-not $script:bkLoading) { Save-BackupSettings $null; Update-BackupNext } })
$script:bkTimer = New-Object System.Windows.Forms.Timer
$script:bkTimer.Interval = 60000
$script:bkTimer.Add_Tick({
    try {
        if (-not $chkBkAuto.Checked -or $script:busy -or -not $script:Auth) { return }
        $hrs = [int]$script:bkHours[$cmbBkEvery.SelectedIndex]
        $last = Read-BackupLastRun
        if ($last -and ((Get-Date) - $last).TotalHours -lt $hrs) { return }
        Save-BackupSettings (Get-Date)
        Invoke-Safe { Write-Log 'Automatic backup starting...'; Backup-All 'automatic' }
    } catch { }
})
Load-BackupSettings
Update-BackupNext
$script:bkTimer.Start()
# ---------------- phase 6 (part A): work files (git bundle) ----------------
$btnFlowBundle.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    if ($script:Auth) { Flow-Identity $dir }
    $branch = Get-Branch $dir
    $base = Flow-Base $dir $null
    if (Flow-IsShared $branch $base) { throw ('You are on ' + $branch + ', the shared version. Click "Start a task" first so your work gets its own place (your changes come along), then save it as a file.') }
    $title = $txtFlowTitle.Text.Trim()
    if (-not $title) { throw 'Type a short title first (the box under "Send for review"). It describes the work in the file.' }
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('This computer does not know the shared version (' + $base + ') yet. Connect to the internet once, click "Get latest", then try again.') }
    Set-State 'Saving your changes...'
    Must (Run-Cmd $script:Git @('add', '-A') $dir) 'git add'
    Check-Staged $dir
    $dq = Run-Cmd $script:Git @('diff', '--cached', '--quiet') $dir
    if ($dq.Code -eq 1) {
        $mf = Join-Path $TmpDir 'commitmsg.txt'
        Write-File $mf $title
        Must (Run-Cmd $script:Git @('commit', '-F', $mf) $dir) 'git commit'
        Write-Log ('Saved: ' + $title)
    } elseif ($dq.Code -ne 0) {
        throw ('Could not check your changes: ' + (($dq.Err + ' ' + $dq.Out).Trim()))
    }
    $cnt = Run-Cmd $script:Git @('rev-list', '--count', ('origin/' + $base + '..HEAD')) $dir
    $ahead = 0
    if ($cnt.Code -eq 0 -and $cnt.Out.Trim() -match '^\d+$') { $ahead = [int]$cnt.Out.Trim() }
    if ($ahead -lt 1) { throw ('Nothing to save yet: your task has no changes compared with ' + $base + '. Make some changes first.') }
    $nm = Split-Path $dir -Leaf
    $of = Get-OriginFull $dir
    if ($of) { $nm = ($of -split '/')[-1] }
    $slug = Flow-Slug ($branch -replace '^task/', '')
    if (-not $slug) { $slug = 'work' }
    $sd = New-Object System.Windows.Forms.SaveFileDialog
    $sd.Title = 'Save your work as a file'
    $sd.Filter = 'GitDock work file (*.bundle)|*.bundle'
    $sd.DefaultExt = 'bundle'
    $sd.FileName = $nm + '__' + $slug + '__' + (Get-Date -Format 'yyyyMMdd-HHmm') + '.bundle'
    $sd.InitialDirectory = [Environment]::GetFolderPath('Desktop')
    if ($sd.ShowDialog() -ne 'OK') { return }
    $out = $sd.FileName
    Set-State 'Writing the work file...'
    Must (Run-Cmd $script:Git @('bundle', 'create', $out, $branch, ('^origin/' + $base)) $dir) 'Save the work file'
    Must (Run-Cmd $script:Git @('bundle', 'verify', $out) $dir) 'Check the work file'
    Write-Log ('Work file saved: ' + $out + ' (' + $ahead + ' change(s) on ' + $branch + ' since ' + $base + ').')
    Write-Log 'Give this file to a teammate. They open it with "Open a work file...". It still needs a review before it joins the shared version.'
    $txtFlowTitle.Text = ''
    Set-State 'Work file saved.'
} })
$btnFlowImport.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $od = New-Object System.Windows.Forms.OpenFileDialog
    $od.Title = 'Open a work file'
    $od.Filter = 'GitDock work file (*.bundle)|*.bundle|All files (*.*)|*.*'
    if ($od.ShowDialog() -ne 'OK') { return }
    $file = $od.FileName
    Set-State 'Checking the work file...'
    $v = Run-Cmd $script:Git @('bundle', 'verify', $file) $dir
    if ($v.Code -ne 0) { throw ('This work file cannot be used here: ' + (($v.Err + ' ' + $v.Out).Trim()) + ' If it says earlier work is missing, connect to the internet once, click "Get latest" and try again.') }
    $h = Run-Cmd $script:Git @('bundle', 'list-heads', $file) $dir
    Must $h 'Read the work file'
    $heads = @()
    foreach ($ln in ([string]$h.Out -split "`n")) { if ($ln.Trim() -match '^[0-9a-f]{40,64}\s+refs/heads/(\S+)$') { $heads += $Matches[1] } }
    if ($heads.Count -lt 1) { throw 'This file holds no branch of work.' }
    $base = Flow-Base $dir $null
    $haveBase = Flow-Ref $dir ('refs/remotes/origin/' + $base)
    $report = ''
    foreach ($name in $heads) {
        if ($name -notmatch '^[A-Za-z0-9._/-]+$' -or $name.Contains('..')) { throw ('The work file has a branch name GitDock will not accept: ' + $name) }
        $ref = 'refs/gitdock/inbox/' + $name
        Set-State ('Receiving ' + $name + '...')
        Must (Run-Cmd $script:Git @('fetch', $file, ('+refs/heads/' + $name + ':' + $ref)) $dir) 'Receive the work'
        Write-Log ('Received ' + $name + ' from ' + $file + '. Kept apart from your project as ' + $ref + '.')
        $report += 'Work received: ' + $name + "`r`n"
        if ($haveBase) {
            $lg = Run-Cmd $script:Git @('log', '--format=%h  %an  %s', ('origin/' + $base + '..' + $ref)) $dir
            $st = Run-Cmd $script:Git @('diff', '--stat', ('origin/' + $base + '...' + $ref)) $dir
            $report += "`r`nChanges on top of " + $base + ":`r`n" + ([string]$lg.Out).Trim() + "`r`n`r`nFiles:`r`n" + ([string]$st.Out).Trim() + "`r`n"
        }
    }
    $report += "`r`nThe work is kept apart from your own files: no branch of yours was changed. It still needs a review before it joins the shared version."
    Set-State 'Work file received.'
    Show-Text 'Work file received' $report
} })
# ---------------- phase 6 (part B): received work in the review inbox ----------------
function Pick-Received {
    if ($cmbInbox.SelectedIndex -ne 2) { throw 'Choose "Work files received (no internet)" in the Show box first.' }
    $t = Sel-Tag $lvInbox
    if (-not $t) { throw 'Click a piece of received work in the list first.' }
    return $t
}
function Refresh-Received {
    $dir = Need-Dir
    $r = Run-Cmd $script:Git @('for-each-ref', '--format=%(refname)|%(objectname:short)|%(authorname)|%(committerdate:iso-strict)|%(subject)', 'refs/gitdock/inbox') $dir
    Must $r 'List received work'
    $rows = @()
    foreach ($ln in ([string]$r.Out -split "`n")) {
        $p = $ln.Trim() -split '\|', 5
        if ($p.Count -lt 5 -or -not $p[0]) { continue }
        $name = $p[0] -replace '^refs/gitdock/inbox/', ''
        $tag = [pscustomobject]@{ received = $true; ref = $p[0]; name = $name; sha = $p[1]; author = $p[2]; title = $p[4]; number = $p[1]; url = '' }
        $rows += [pscustomobject]@{ Cells = @($p[1], $p[4], $p[2], $name, (Fmt-Date $p[3])); Tag = $tag; Color = $null }
    }
    Fill-List $lvInbox $rows
    if ($rows.Count -eq 0) { Set-State 'No work files received. Use "Open a work file..." on the Simple flow page.' }
    else { Set-State ([string]$rows.Count + ' piece(s) of received work.') }
}
function Read-Received {
    $dir = Need-Dir
    $t = Pick-Received
    $base = Flow-Base $dir $null
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('This computer does not know the shared version (' + $base + ') yet. Connect once and click "Get latest".') }
    Set-State 'Reading the changes...'
    $r = Run-Cmd $script:Git @('diff', '--no-color', ('origin/' + $base + '...' + [string]$t.ref)) $dir
    Must $r 'Read the changes'
    $txt = [string]$r.Out
    if (-not $txt.Trim()) { $txt = 'This work has no changes to show.' }
    if ($txt.Length -gt 300000) { $txt = $txt.Substring(0, 300000) + "`n`n... (cut: the changes are very long.)" }
    Set-State 'Ready.'
    Show-Text ([string]$t.name + '  (' + [string]$t.author + ')') $txt
}
$btnInPublish.Add_Click({ Invoke-Safe {
    $full = Need-Repo
    $dir = Need-Dir
    $t = Pick-Received
    $br = [string]$t.name
    Set-State 'Checking GitHub...'
    $null = Flow-Fetch $dir
    $base = Flow-Base $dir $full
    if (Flow-IsShared $br $base) { throw ('This work file uses the name of a shared branch (' + $br + '). GitDock will not publish it.') }
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('GitHub has no branch called ' + $base + ' to send the work to.') }
    if (Flow-Ref $dir ('refs/remotes/origin/' + $br)) {
        $anc = Run-Cmd $script:Git @('merge-base', '--is-ancestor', ('origin/' + $br), [string]$t.ref) $dir
        if ($anc.Code -ne 0) { throw ('GitHub already has a different branch called ' + $br + '. Ask the author to save the work again under a new task name.') }
    }
    if (-not (Confirm-Box ('Send "' + [string]$t.title + '" by ' + [string]$t.author + ' to GitHub for review?' + "`n`n" + 'A review request is opened for ' + $base + '. It needs the approvals your club rules ask for.') 'GitDock - send received work')) { return }
    Set-State 'Sending the work to GitHub...'
    Must (Run-Cmd $script:Git @('push', 'origin', ([string]$t.ref + ':refs/heads/' + $br)) $dir) 'Send to GitHub'
    $url = ''
    $ex = Run-Cmd $script:Gh @('pr', 'list', '-R', $full, '--head', $br, '--state', 'open', '--json', 'number,url')
    $found = @(Parse-Json $ex 'Look for an existing request' | Where-Object { $_ })
    if ($found.Count -gt 0) {
        $url = [string]$found[0].url
        Write-Log ('The open review request was updated with the received work: ' + $url)
    } else {
        Set-State 'Opening the review request...'
        $bf = Join-Path $TmpDir 'body.md'
        Write-File $bf ('Received as a work file (no internet) from ' + [string]$t.author + ' and sent to GitHub by ' + [string]$script:Auth.Login + ' with GitDock. It needs the approvals the club rules ask for.')
        $r = Run-Cmd $script:Gh @('pr', 'create', '-R', $full, '--head', $br, '--base', $base, '--title', [string]$t.title, '--body-file', $bf)
        Must $r 'Open the review request'
        if ($r.Out -match '(https://\S+)') { $url = $Matches[1] }
        Write-Log ('Received work sent for review: ' + $url)
    }
    Must (Run-Cmd $script:Git @('update-ref', '-d', [string]$t.ref) $dir) 'Remove the received copy'
    Refresh-Received
    Set-State 'Sent for review. Someone else approves it on the usual rules.'
} })
$btnInDiscard.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $t = Pick-Received
    if (-not (Confirm-Box ('Discard the received work "' + [string]$t.title + '" by ' + [string]$t.author + '?' + "`n`n" + 'It is removed from this computer only. You can open the work file again later.') 'GitDock - discard')) { return }
    Must (Run-Cmd $script:Git @('update-ref', '-d', [string]$t.ref) $dir) 'Discard'
    Write-Log ('Discarded received work ' + [string]$t.name + '.')
    Refresh-Received
} })
# ---------------- phase 6 (part C1): pairing code core (no network yet) ----------------
# Receiver shows a 6-digit code (valid 5 minutes, 3 tries). Sender types it. Neither the code nor the
# key ever travels over the network: both sides derive a key from the code (PBKDF2) and prove they know
# it with HMAC-SHA256 over two fresh random values. After a successful proof both sides derive the same
# long-term peer secret on their own and store it protected for the current Windows user (DPAPI).
Add-Type -AssemblyName System.Security
$LanPeersFile = Join-Path $AppDir 'lan-peers.json'
$script:LanPair = $null
function Lan-RandomBytes([int]$n) {
    $b = New-Object byte[] $n
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    return ,$b
}
function Lan-Hex([byte[]]$b) { return (($b | ForEach-Object { $_.ToString('x2') }) -join '') }
function Lan-FromHex([string]$s) {
    $n = [int]($s.Length / 2)
    $b = New-Object byte[] $n
    for ($i = 0; $i -lt $n; $i++) { $b[$i] = [Convert]::ToByte($s.Substring(2 * $i, 2), 16) }
    return ,$b
}
function Lan-Nonce { return (Lan-Hex (Lan-RandomBytes 16)) }
function Lan-NewCode {
    $code = ''
    while ($code.Length -lt 6) {
        $b = Lan-RandomBytes 1
        if ($b[0] -lt 250) { $code += [string]($b[0] % 10) }
    }
    return $code
}
function Lan-DeriveKey([string]$code, [string]$saltHex) {
    $kdf = New-Object System.Security.Cryptography.Rfc2898DeriveBytes($code, (Lan-FromHex $saltHex), 100000)
    return ,$kdf.GetBytes(32)
}
function Lan-Proof([byte[]]$key, [string]$role, [string]$nonceR, [string]$nonceS) {
    $h = [System.Security.Cryptography.HMACSHA256]::new($key)
    return (Lan-Hex ($h.ComputeHash([Text.Encoding]::UTF8.GetBytes($role + '|' + $nonceR + '|' + $nonceS))))
}
function Lan-Same([string]$a, [string]$b) {
    if ($a.Length -ne $b.Length) { return $false }
    $d = 0
    for ($i = 0; $i -lt $a.Length; $i++) { $d = $d -bor ([int][char]$a[$i] -bxor [int][char]$b[$i]) }
    return ($d -eq 0)
}
function Lan-PeerSecret([byte[]]$key, [string]$nonceR, [string]$nonceS) {
    $h = [System.Security.Cryptography.HMACSHA256]::new($key)
    return (Lan-Hex ($h.ComputeHash([Text.Encoding]::UTF8.GetBytes('gitdock-peer|' + $nonceR + '|' + $nonceS))))
}
function Lan-StartPairing {
    $script:LanPair = @{ Code = (Lan-NewCode); Salt = (Lan-Hex (Lan-RandomBytes 16)); Expires = (Get-Date).AddMinutes(5); Tries = 0 }
    return [string]$script:LanPair.Code
}
function Lan-EndPairing { $script:LanPair = $null }
function Lan-PairingOpen {
    return ($null -ne $script:LanPair -and (Get-Date) -lt $script:LanPair.Expires -and [int]$script:LanPair.Tries -lt 3)
}
function Lan-ReceiverCheck([string]$senderProof, [string]$nonceR, [string]$nonceS) {
    if (-not (Lan-PairingOpen)) { return $false }
    $script:LanPair.Tries = [int]$script:LanPair.Tries + 1
    $key = Lan-DeriveKey ([string]$script:LanPair.Code) ([string]$script:LanPair.Salt)
    return (Lan-Same $senderProof (Lan-Proof $key 'sender' $nonceR $nonceS))
}
function Lan-Protect([string]$text) {
    $e = [System.Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($text), $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
    return [Convert]::ToBase64String($e)
}
function Lan-Unprotect([string]$b64) {
    $d = [System.Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($b64), $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
    return [Text.Encoding]::UTF8.GetString($d)
}
function Lan-LoadPeers {
    if (-not (Test-Path -LiteralPath $LanPeersFile)) { return @() }
    try { $j = Get-Content -LiteralPath $LanPeersFile -Raw -Encoding UTF8 | ConvertFrom-Json; return @($j | ForEach-Object { $_ }) } catch { return @() }
}
function Lan-SavePeer([string]$name, [string]$secretHex, [string]$addr = '') {
    $old = Lan-LoadPeers | Where-Object { $_ -and $_.name -eq $name } | Select-Object -First 1
    if (-not $addr -and $old -and $old.addr) { $addr = [string]$old.addr }
    $peers = @(Lan-LoadPeers | Where-Object { $_ -and $_.name -ne $name })
    $peers += [pscustomobject]@{ id = (Lan-Hex (Lan-RandomBytes 8)); name = $name; secret = (Lan-Protect $secretHex); paired = (Get-Date).ToString('s'); addr = $addr }
    Write-File $LanPeersFile (ConvertTo-Json -InputObject @($peers) -Depth 4)
}
function Lan-ForgetPeer([string]$name) {
    $peers = @(Lan-LoadPeers | Where-Object { $_ -and $_.name -ne $name })
    Write-File $LanPeersFile (ConvertTo-Json -InputObject @($peers) -Depth 4)
}
# ---------------- phase 6 (part C2): pairing exchange over TCP (no screen yet) ----------------
# One line of JSON per message. Order: sender "hello" -> receiver "challenge" (salt + fresh value) ->
# sender "proof" (counts as one try on the receiver) -> receiver "ok" with its own proof, or "error".
# The receiver proves itself only AFTER the sender proved the code, so a stranger gets no transcript to guess from.
$LanPort = 47821
function Lan-MyName { return (([string]$env:COMPUTERNAME) -replace '[^A-Za-z0-9._ -]', '-') }
function Lan-OkName([string]$n) { return ($n -match '^[A-Za-z0-9._ -]{1,64}$') }
function Lan-Streams($client) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    $ns = $client.GetStream()
    $r = New-Object System.IO.StreamReader($ns, $enc)
    $w = New-Object System.IO.StreamWriter($ns, $enc)
    $w.AutoFlush = $true; $w.NewLine = "`n"
    return @{ Rd = $r; Wr = $w }
}
function Lan-Line($w, $obj) { $w.WriteLine(($obj | ConvertTo-Json -Compress)) }
function Lan-Read($r) {
    $ln = $r.ReadLine()
    if ($null -eq $ln -or $ln.Length -gt 4096) { throw 'The other PC closed the connection.' }
    return ($ln | ConvertFrom-Json)
}
function Lan-ListenStart([int]$port) {
    $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Any, $port)
    $l.Start()
    return $l
}
function Lan-ListenStop($l) { try { $l.Stop() } catch { } }
function Lan-PairHandle($client, [string]$myName) {
    try {
        $client.ReceiveTimeout = 10000; $client.SendTimeout = 10000
        $ra = ''; try { $ra = ([System.Net.IPEndPoint]$client.Client.RemoteEndPoint).Address.ToString() } catch { }
        $s = Lan-Streams $client
        $m = Lan-Read $s.Rd
        $nS = [string]$m.nS; $peer = [string]$m.name
        if ([string]$m.t -ne 'hello' -or $nS -notmatch '^[0-9a-f]{32}$' -or -not (Lan-OkName $peer)) { return $null }
        if (-not (Lan-PairingOpen)) { Lan-Line $s.Wr @{ t = 'error'; m = 'No pairing code is showing on that PC.' }; return $null }
        $code = [string]$script:LanPair.Code; $salt = [string]$script:LanPair.Salt
        $nR = Lan-Nonce
        Lan-Line $s.Wr @{ t = 'challenge'; name = $myName; salt = $salt; nR = $nR }
        $p = Lan-Read $s.Rd
        if ([string]$p.t -ne 'proof') { return $null }
        if (Lan-ReceiverCheck ([string]$p.proof) $nR $nS) {
            $key = Lan-DeriveKey $code $salt
            Lan-Line $s.Wr @{ t = 'ok'; proof = (Lan-Proof $key 'receiver' $nR $nS) }
            Lan-SavePeer $peer (Lan-PeerSecret $key $nR $nS) $ra
            Lan-EndPairing
            return $peer
        }
        Lan-Line $s.Wr @{ t = 'error'; m = 'Wrong code.' }
        return $null
    }
    catch { return $null }
    finally { try { $client.Close() } catch { } }
}
function Lan-ListenPoll($l, [string]$myName) {
    if (-not $l.Pending()) { return $null }
    $c = $l.AcceptTcpClient()
    return (Lan-PairHandle $c $myName)
}
function Lan-PairConnect([string]$addr, [int]$port, [string]$code, [string]$myName) {
    if ($code -notmatch '^\d{6}$') { throw 'The pairing code has 6 digits.' }
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($addr, $port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne(5000)) { throw ('Could not reach ' + $addr + '. Check the address and that both PCs are on the same network.') }
        $client.EndConnect($iar)
        $client.ReceiveTimeout = 10000; $client.SendTimeout = 10000
        $s = Lan-Streams $client
        $nS = Lan-Nonce
        Lan-Line $s.Wr @{ t = 'hello'; name = $myName; nS = $nS }
        $c = Lan-Read $s.Rd
        if ([string]$c.t -eq 'error') { throw [string]$c.m }
        $peer = [string]$c.name; $salt = [string]$c.salt; $nR = [string]$c.nR
        if ([string]$c.t -ne 'challenge' -or $salt -notmatch '^[0-9a-f]{32}$' -or $nR -notmatch '^[0-9a-f]{32}$' -or -not (Lan-OkName $peer)) { throw 'The other PC did not answer like GitDock.' }
        $key = Lan-DeriveKey $code $salt
        Lan-Line $s.Wr @{ t = 'proof'; proof = (Lan-Proof $key 'sender' $nR $nS) }
        $a = Lan-Read $s.Rd
        if ([string]$a.t -ne 'ok') { if ($a.m) { throw ([string]$a.m + ' Check the code on the other PC.') } else { throw 'Pairing was refused.' } }
        if (-not (Lan-Same ([string]$a.proof) (Lan-Proof $key 'receiver' $nR $nS))) { throw 'The other PC could not prove it knows the code. Nothing was saved.' }
        Lan-SavePeer $peer (Lan-PeerSecret $key $nR $nS) $addr
        return $peer
    }
    catch {
        $ex = $_.Exception
        if ($ex.InnerException) { $ex = $ex.InnerException }
        if ($ex -is [System.IO.IOException]) { throw 'The other PC stopped answering before pairing finished.' }
        if ($ex -is [System.Net.Sockets.SocketException]) { throw ('Could not reach ' + $addr + '. Check the address and that both PCs are on the same network.') }
        throw
    }
    finally { try { $client.Close() } catch { } }
}
# ---------------- phase 6 (part E1): work-file transfer engine over TCP (no buttons yet) ----------------
# Own port. Sender -> "send" (who, which project and branch, title, size, SHA-256) -> receiver "auth" (fresh value)
# -> sender "auth" with an HMAC made from the peer secret -> receiver "go" -> raw file bytes -> receiver checks
# the SHA-256, hands the file to a callback (the screen imports it into the project) -> "done" with its own HMAC.
# The file is only ever received from a PC that is paired, and only handed over; nothing joins a branch here.
$LanXferPort = 47822
$LanMaxBytes = 209715200
function Lan-RawLine($ns) {
    $buf = New-Object System.Collections.Generic.List[byte]
    while ($true) {
        $b = $ns.ReadByte()
        if ($b -lt 0) { throw 'The other PC closed the connection.' }
        if ($b -eq 10) { break }
        $buf.Add([byte]$b)
        if ($buf.Count -gt 4096) { throw 'The other PC sent something too long.' }
    }
    return ([Text.Encoding]::UTF8.GetString($buf.ToArray()) | ConvertFrom-Json)
}
function Lan-RawSend($ns, $obj) {
    $bytes = [Text.Encoding]::UTF8.GetBytes((($obj | ConvertTo-Json -Compress)) + "`n")
    $ns.Write($bytes, 0, $bytes.Length)
    $ns.Flush()
}
function Lan-Mac([string]$secretHex, [string]$text) {
    $h = [System.Security.Cryptography.HMACSHA256]::new((Lan-FromHex $secretHex))
    return (Lan-Hex ($h.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))))
}
function Lan-FileSha([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($path)
    try { return (Lan-Hex ($sha.ComputeHash($fs))) } finally { $fs.Dispose(); $sha.Dispose() }
}
function Lan-FindPeer([string]$name) { return (Lan-LoadPeers | Where-Object { $_ -and $_.name -eq $name } | Select-Object -First 1) }
function Lan-SetPeerAddr([string]$name, [string]$addr) {
    $p = Lan-FindPeer $name
    if ($p) { Lan-SavePeer $name (Lan-Unprotect ([string]$p.secret)) $addr }
}
function Lan-XferMeta([string]$nR, [string]$nS, [string]$from, [string]$repo, [string]$branch, [string]$title, [string]$size, [string]$sha) {
    return ($nR + '|' + $nS + '|' + $from + '|' + $repo + '|' + $branch + '|' + $title + '|' + $size + '|' + $sha)
}
function Lan-XferHandle($client, [string]$tmpDir, [scriptblock]$onFile) {
    $out = $null
    try {
        $client.ReceiveTimeout = 15000; $client.SendTimeout = 15000
        $net = $client.GetStream()
        $m = Lan-RawLine $net
        $from = [string]$m.from; $nS = [string]$m.nS; $repo = [string]$m.repo; $branch = [string]$m.branch
        $title = [string]$m.title; $sha = [string]$m.sha
        $size = 0L
        if ([string]$m.t -ne 'send' -or -not [long]::TryParse([string]$m.size, [ref]$size) -or $size -lt 1) { return $null }
        if (-not (Lan-OkName $from) -or $nS -notmatch '^[0-9a-f]{32}$' -or $sha -notmatch '^[0-9a-f]{64}$') { return $null }
        if ($repo -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$' -or $branch -notmatch '^[A-Za-z0-9._/-]+$' -or $branch.Contains('..') -or $title.Length -gt 200) { return $null }
        if ($size -gt $LanMaxBytes) { Lan-RawSend $net @{ t = 'error'; m = 'That work file is larger than 200 MB.' }; return $null }
        $peer = Lan-FindPeer $from
        if (-not $peer) { Lan-RawSend $net @{ t = 'error'; m = 'That PC is not paired with this one. Pair the two PCs first.' }; return $null }
        $secret = Lan-Unprotect ([string]$peer.secret)
        $nR = Lan-Nonce
        Lan-RawSend $net @{ t = 'auth'; nR = $nR }
        $a = Lan-RawLine $net
        $meta = Lan-XferMeta $nR $nS $from $repo $branch $title ([string]$size) $sha
        if ([string]$a.t -ne 'auth' -or -not (Lan-Same ([string]$a.mac) (Lan-Mac $secret ('send|' + $meta)))) {
            Lan-RawSend $net @{ t = 'error'; m = 'This PC could not verify you. Pair the two PCs again.' }
            return $null
        }
        Lan-RawSend $net @{ t = 'go' }
        $out = Join-Path $tmpDir ('recv-' + [guid]::NewGuid().ToString('N') + '.bundle')
        $fs = [IO.File]::Create($out)
        try {
            $buf = New-Object byte[] 65536
            $left = $size
            while ($left -gt 0) {
                $n = $net.Read($buf, 0, [int][Math]::Min([long]$buf.Length, $left))
                if ($n -le 0) { throw 'The other PC closed the connection.' }
                $fs.Write($buf, 0, $n)
                $left -= $n
            }
        } finally { $fs.Dispose() }
        if ((Lan-FileSha $out) -ne $sha) { Lan-RawSend $net @{ t = 'error'; m = 'The file arrived damaged. Try again.' }; return $null }
        $res = $null
        try { $res = @(& $onFile @{ From = $from; Repo = $repo; Branch = $branch; Title = $title; Path = $out }) | Select-Object -Last 1 }
        catch { $res = [string]$_.Exception.Message }
        if ($res -is [string] -and $res) { Lan-RawSend $net @{ t = 'error'; m = $res }; return $null }
        Lan-RawSend $net @{ t = 'done'; mac = (Lan-Mac $secret ('recv|' + $nR + '|' + $nS + '|' + $sha)) }
        return @{ From = $from; Repo = $repo; Branch = $branch; Title = $title }
    }
    catch { return $null }
    finally {
        try { $client.Close() } catch { }
        if ($out -and (Test-Path -LiteralPath $out)) { Remove-Item -LiteralPath $out -Force -ErrorAction SilentlyContinue }
    }
}
function Lan-XferPoll($l, [string]$tmpDir, [scriptblock]$onFile) {
    if (-not $l.Pending()) { return $null }
    $c = $l.AcceptTcpClient()
    return (Lan-XferHandle $c $tmpDir $onFile)
}
function Lan-SendFile([string]$peerName, [string]$addr, [int]$port, [string]$file, [string]$repo, [string]$branch, [string]$title, [string]$myName) {
    $peer = Lan-FindPeer $peerName
    if (-not $peer) { throw ('You are not paired with ' + $peerName + '.') }
    $secret = Lan-Unprotect ([string]$peer.secret)
    if (-not (Test-Path -LiteralPath $file)) { throw 'The work file is missing.' }
    $size = (Get-Item -LiteralPath $file).Length
    if ($size -lt 1) { throw 'The work file is empty.' }
    if ($size -gt $LanMaxBytes) { throw 'The work file is larger than 200 MB.' }
    $sha = Lan-FileSha $file
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($addr, $port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne(5000)) { throw ('Could not reach ' + $addr + '. Check that ' + $peerName + ' is on, on the same network, and has "Accept work" switched on.') }
        $client.EndConnect($iar)
        $client.ReceiveTimeout = 15000; $client.SendTimeout = 15000
        $net = $client.GetStream()
        $nS = Lan-Nonce
        Lan-RawSend $net @{ t = 'send'; from = $myName; nS = $nS; repo = $repo; branch = $branch; title = $title; size = $size; sha = $sha }
        $c = Lan-RawLine $net
        if ([string]$c.t -eq 'error') { throw [string]$c.m }
        $nR = [string]$c.nR
        if ([string]$c.t -ne 'auth' -or $nR -notmatch '^[0-9a-f]{32}$') { throw 'The other PC did not answer like GitDock.' }
        $meta = Lan-XferMeta $nR $nS $myName $repo $branch $title ([string]$size) $sha
        Lan-RawSend $net @{ t = 'auth'; mac = (Lan-Mac $secret ('send|' + $meta)) }
        $go = Lan-RawLine $net
        if ([string]$go.t -ne 'go') { if ($go.m) { throw [string]$go.m } else { throw 'The other PC refused the work file.' } }
        $fs = [IO.File]::OpenRead($file)
        try {
            $buf = New-Object byte[] 65536
            while (($n = $fs.Read($buf, 0, $buf.Length)) -gt 0) { $net.Write($buf, 0, $n) }
            $net.Flush()
        } finally { $fs.Dispose() }
        $client.ReceiveTimeout = 120000
        $d = Lan-RawLine $net
        if ([string]$d.t -ne 'done') { if ($d.m) { throw [string]$d.m } else { throw 'The other PC did not confirm the work file.' } }
        if (-not (Lan-Same ([string]$d.mac) (Lan-Mac $secret ('recv|' + $nR + '|' + $nS + '|' + $sha)))) { throw 'The confirmation did not come from your paired PC.' }
        return $true
    }
    catch {
        $ex = $_.Exception
        if ($ex.InnerException) { $ex = $ex.InnerException }
        if ($ex -is [System.IO.IOException]) { throw 'The other PC stopped answering before the work file was received.' }
        if ($ex -is [System.Net.Sockets.SocketException]) { throw ('Could not reach ' + $addr + '. Check that ' + $peerName + ' is on, on the same network, and has "Accept work" switched on.') }
        throw
    }
    finally { try { $client.Close() } catch { } }
}
# ---------------- phase 6 (part F1): find a paired PC by its name (UDP, no screen yet) ----------------
# The sender broadcasts {find, from, n}. Only a PC that is paired with `from` answers (silence for everybody
# else), straight back to the sender, with an HMAC made from the stored peer secret over the fresh value n and
# its own name. The sender accepts only a reply whose HMAC checks out, so the address it learns (the source of
# the reply) belongs to a PC that really holds the pairing secret. Nothing secret is ever broadcast.
$LanDiscPort = 47823
function Lan-DiscStart([int]$port) {
    $u = New-Object System.Net.Sockets.UdpClient($port)
    $u.EnableBroadcast = $true
    return $u
}
function Lan-DiscStop($u) { try { $u.Close() } catch { } }
function Lan-DiscReply([string]$secretHex, [string]$n, [string]$name) {
    return (Lan-Mac $secretHex ('here|' + $n + '|' + $name))
}
# Receiver: answer every waiting question from a paired PC. Returns how many were answered.
function Lan-DiscPoll($u, [string]$myName) {
    $answered = 0
    $guard = 0
    while ($u.Available -gt 0 -and $guard -lt 20) {
        $guard++
        $ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
        try {
            $data = $u.Receive([ref]$ep)
            if ($data.Length -gt 512) { continue }
            $m = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
            $from = [string]$m.from
            $n = [string]$m.n
            if ([string]$m.t -ne 'find' -or -not (Lan-OkName $from) -or $n -notmatch '^[0-9a-f]{32}$') { continue }
            if ($from -eq $myName) { continue }
            $peer = Lan-FindPeer $from
            if (-not $peer) { continue }
            $secret = Lan-Unprotect ([string]$peer.secret)
            $reply = @{ t = 'here'; name = $myName; n = $n; mac = (Lan-DiscReply $secret $n $myName) }
            $bytes = [Text.Encoding]::UTF8.GetBytes(($reply | ConvertTo-Json -Compress))
            [void]$u.Send($bytes, $bytes.Length, $ep)
            $answered++
        } catch { }
    }
    return $answered
}
# Sender: returns the address of the paired PC called $peerName, or $null when it did not answer in time.
# $targets is only for tests (for example 127.0.0.1); normally the broadcast addresses are used.
function Lan-DiscFind([string]$peerName, [int]$port, [string]$myName, [int]$waitMs = 1500, [string[]]$targets = @()) {
    $peer = Lan-FindPeer $peerName
    if (-not $peer) { return $null }
    $secret = Lan-Unprotect ([string]$peer.secret)
    if ($targets.Count -lt 1) {
        $targets = @('255.255.255.255')
        if (Get-Command Lan-MyAddresses -ErrorAction SilentlyContinue) {
            foreach ($a in @(Lan-MyAddresses)) {
                if ([string]$a -match '^(\d+\.\d+\.\d+)\.\d+$') { $targets += ($Matches[1] + '.255') }
            }
        }
    }
    $u = New-Object System.Net.Sockets.UdpClient(0)
    try {
        $u.EnableBroadcast = $true
        $n = Lan-Nonce
        $bytes = [Text.Encoding]::UTF8.GetBytes((@{ t = 'find'; from = $myName; n = $n } | ConvertTo-Json -Compress))
        foreach ($t in $targets) { try { [void]$u.Send($bytes, $bytes.Length, $t, $port) } catch { } }
        $end = (Get-Date).AddMilliseconds($waitMs)
        while ((Get-Date) -lt $end) {
            if ($u.Available -gt 0) {
                $ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
                try {
                    $data = $u.Receive([ref]$ep)
                    $m = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
                    if ([string]$m.t -eq 'here' -and [string]$m.name -eq $peerName -and [string]$m.n -eq $n -and (Lan-Same ([string]$m.mac) (Lan-DiscReply $secret $n $peerName))) {
                        return $ep.Address.ToString()
                    }
                } catch { }
            } else { Start-Sleep -Milliseconds 40 }
        }
        return $null
    } finally { $u.Close() }
}
# ---------------- phase 6 (part C3): LAN transfer page (pairing) ----------------
$script:lanListener = $null
$script:lanTimer = New-Object System.Windows.Forms.Timer
$script:lanTimer.Interval = 1000
function Lan-MyAddresses {
    $a = @()
    try {
        foreach ($ip in [System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName())) {
            if ($ip.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork -and -not $ip.ToString().StartsWith('169.254.')) { $a += $ip.ToString() }
        }
    } catch { }
    return $a
}
function Lan-StopReceiving {
    $script:lanTimer.Stop()
    if ($script:lanListener) { Lan-ListenStop $script:lanListener; $script:lanListener = $null }
    Lan-EndPairing
    $lblLanCode.Text = ''
}
function Refresh-LanPeers {
    $rows = @()
    foreach ($p in @(Lan-LoadPeers)) {
        $when = [string]$p.paired
        try { $when = ([datetime]$p.paired).ToString('yyyy-MM-dd HH:mm') } catch { }
        $rows += [pscustomobject]@{ Cells = @([string]$p.name, $when); Tag = [string]$p.name; Color = $null }
    }
    Fill-List $lvLan $rows
    if ($rows.Count -eq 0) { Set-State 'No paired PCs yet.' } else { Set-State ([string]$rows.Count + ' paired PC(s).') }
}
$script:lanTimer.Add_Tick({
    try {
        if (-not $script:lanListener) { return }
        if (-not (Lan-PairingOpen)) {
            Lan-StopReceiving
            $lblLanState.Text = 'The code is no longer valid (time ran out or 3 wrong tries). Click "Show a pairing code" for a new one.'
            return
        }
        $peer = Lan-ListenPoll $script:lanListener (Lan-MyName)
        if ($peer) {
            Lan-StopReceiving
            Write-Log ('Paired with ' + $peer + '.')
            $lblLanState.Text = 'Paired with ' + $peer + '.'
            Refresh-LanPeers
            return
        }
        $left = [int][math]::Ceiling(($script:LanPair.Expires - (Get-Date)).TotalSeconds)
        $msg = 'Waiting... the code works for ' + $left + ' more second(s). Address of this PC: ' + ((Lan-MyAddresses) -join ', ')
        if ([int]$script:LanPair.Tries -gt 0) { $msg += '  Wrong tries: ' + [string]$script:LanPair.Tries + ' of 3.' }
        $lblLanState.Text = $msg
    } catch { }
})
$btnLanShow.Add_Click({ Invoke-Safe {
    Lan-StopReceiving
    try { $script:lanListener = Lan-ListenStart $LanPort }
    catch { throw ('This PC could not start listening on port ' + $LanPort + ': ' + $_.Exception.Message + ' Another program may be using it.') }
    $code = Lan-StartPairing
    $lblLanCode.Text = $code.Substring(0, 3) + ' ' + $code.Substring(3)
    $lblLanState.Text = 'Waiting...'
    $script:lanTimer.Start()
    Write-Log 'Pairing code shown. Type it on the other PC within 5 minutes. If Windows asks about the firewall, allow it for private networks.'
} })
$btnLanStop.Add_Click({ Invoke-Safe {
    Lan-StopReceiving
    $lblLanState.Text = 'Stopped. The code no longer works.'
} })
$btnLanPair.Add_Click({ Invoke-Safe {
    $addr = $txtLanAddr.Text.Trim()
    $code = ($txtLanCode.Text -replace '\s', '')
    if (-not $addr) { throw 'Type the address of the other PC first. It is shown on that PC under "Receive from another PC".' }
    if ($code -notmatch '^\d{6}$') { throw 'Type the 6-digit code that the other PC shows.' }
    Set-State ('Pairing with ' + $addr + '...')
    $peer = Lan-PairConnect $addr $LanPort $code (Lan-MyName)
    Write-Log ('Paired with ' + $peer + ' (' + $addr + ').')
    $txtLanCode.Text = ''
    Refresh-LanPeers
    Set-State ('Paired with ' + $peer + '.')
} })
$btnLanForget.Add_Click({ Invoke-Safe {
    $n = Sel-Tag $lvLan
    if (-not $n) { throw 'Click a paired PC in the list first.' }
    if (-not (Confirm-Box ('Forget ' + [string]$n + '?' + "`n`n" + 'You would have to pair again before exchanging work with it.') 'GitDock - forget')) { return }
    Lan-ForgetPeer ([string]$n)
    Write-Log ('Forgot the paired PC ' + [string]$n + '.')
    Refresh-LanPeers
} })
$btnLanRefresh.Add_Click({ Invoke-Safe { Refresh-LanPeers } })
# ---------------- phase 6 (part E2a): accept work from paired PCs ----------------
$script:lanXferListener = $null
$script:lanDiscSock = $null
$script:lanXferBusy = $false
$script:lanXferGuard = $false
$script:lanXferTimer = New-Object System.Windows.Forms.Timer
$script:lanXferTimer.Interval = 700
function Lan-AcceptStop {
    $script:lanXferTimer.Stop()
    if ($script:lanXferListener) { Lan-ListenStop $script:lanXferListener; $script:lanXferListener = $null }
    if ($script:lanDiscSock) { Lan-DiscStop $script:lanDiscSock; $script:lanDiscSock = $null }
}
function Lan-FindProject([string]$repo) {
    foreach ($p in @($script:projects)) {
        $d = Get-RepoDir $p
        if (-not $d -or -not (Test-Path -LiteralPath (Join-Path $d '.git'))) { continue }
        $o = Get-OriginFull $d
        if ($o -and ($o -ieq $repo)) { return $d }
    }
    return $null
}
# Called by Lan-XferHandle for every verified file. Returns '' when fine, or a message for the sender.
function Lan-OnWork($w) {
    if (-not $script:Git) { Detect-Tools }
    if (-not $script:Git) { return 'Git is not installed on the receiving PC.' }
    $repo = [string]$w.Repo
    $branch = [string]$w.Branch
    $dir = Lan-FindProject $repo
    if (-not $dir) { return ('The receiving PC has no project connected to ' + $repo + '. Add that project in GitDock on that PC first.') }
    $v = Run-Cmd $script:Git @('bundle', 'verify', [string]$w.Path) $dir
    if ($v.Code -ne 0) { return ('The receiving PC cannot use this work file yet: ' + (($v.Err + ' ' + $v.Out).Trim()) + ' It needs to connect to the internet once and click "Get latest".') }
    $h = Run-Cmd $script:Git @('bundle', 'list-heads', [string]$w.Path) $dir
    if ($h.Code -ne 0) { return 'The receiving PC could not read the work file.' }
    $found = $false
    foreach ($ln in ([string]$h.Out -split "`n")) { if ($ln.Trim() -match '^[0-9a-f]{40,64}\s+refs/heads/(\S+)$' -and $Matches[1] -eq $branch) { $found = $true } }
    if (-not $found) { return ('The work file does not hold the branch ' + $branch + '.') }
    $ref = 'refs/gitdock/inbox/' + $branch
    $fr = Run-Cmd $script:Git @('fetch', [string]$w.Path, ('+refs/heads/' + $branch + ':' + $ref)) $dir
    if ($fr.Code -ne 0) { return ('The receiving PC could not take in the work: ' + (($fr.Err + ' ' + $fr.Out).Trim())) }
    Write-Log ('Received "' + [string]$w.Title + '" (' + $branch + ') from ' + [string]$w.From + ' for ' + $repo + '. Kept apart as ' + $ref + '. Find it in the Review inbox under "Work files received (no internet)".')
    return ''
}
$script:lanXferTimer.Add_Tick({
    try {
        if (-not $script:lanXferListener) { return }
        if ($script:lanDiscSock) { [void](Lan-DiscPoll $script:lanDiscSock (Lan-MyName)) }
        if ($script:lanXferBusy -or $script:busy) { return }
        if (-not $script:lanXferListener.Pending()) { return }
        $script:lanXferBusy = $true; $script:busy = $true
        try {
            $r = Lan-XferPoll $script:lanXferListener $TmpDir { param($w) Lan-OnWork $w }
            if ($r) {
                Set-State ('Received work from ' + [string]$r.From + '.')
                $lblLanAccept.Text = 'Last received: "' + [string]$r.Title + '" from ' + [string]$r.From + ' at ' + (Get-Date -Format 'HH:mm') + '. Open the Review inbox to look at it.'
            } else {
                Write-Log 'Someone connected to the work port, but no work file was received (it may not have been a paired PC, or the file was refused).'
            }
        } finally { $script:busy = $false; $script:lanXferBusy = $false }
    } catch { }
})
$chkLanAccept.Add_CheckedChanged({ Invoke-Safe {
    if ($script:lanXferGuard) { return }
    if ($chkLanAccept.Checked) {
        try {
            if (@(Lan-LoadPeers | Where-Object { $_ }).Count -lt 1) { throw 'Pair with another PC first (the cards above), then switch this on.' }
            Lan-AcceptStop
            try { $script:lanXferListener = Lan-ListenStart $LanXferPort }
            catch { throw ('This PC could not start listening on port ' + $LanXferPort + ': ' + $_.Exception.Message + ' Another program may be using it.') }
            try { $script:lanDiscSock = Lan-DiscStart $LanDiscPort }
            catch { $script:lanDiscSock = $null; Write-Log ('Note: this PC could not open the discovery port ' + $LanDiscPort + ' (' + $_.Exception.Message + '). Other PCs will have to type its address.') }
            $script:lanXferTimer.Start()
            $lblLanAccept.Text = 'Waiting for paired PCs. Address of this PC: ' + ((Lan-MyAddresses) -join ', ')
            Write-Log 'Accepting work from paired PCs. If Windows asks about the firewall, allow it for private networks.'
        } catch {
            Lan-AcceptStop
            $script:lanXferGuard = $true; $chkLanAccept.Checked = $false; $script:lanXferGuard = $false
            $lblLanAccept.Text = ''
            throw
        }
    } else {
        Lan-AcceptStop
        $lblLanAccept.Text = 'Not accepting work.'
        Write-Log 'Stopped accepting work from paired PCs.'
    }
} })
# ---------------- phase 6 (part E2b): send work to a paired PC ----------------
# Same saving steps as "Save as a file", but the bundle goes to a temporary file and is sent over the network.
function Flow-BundleForLan($dir, [string]$out) {
    if ($script:Auth) { Flow-Identity $dir }
    $branch = Get-Branch $dir
    $base = Flow-Base $dir $null
    if (Flow-IsShared $branch $base) { throw ('You are on ' + $branch + ', the shared version. Click "Start a task" first so your work gets its own place (your changes come along), then send it.') }
    $title = $txtFlowTitle.Text.Trim()
    if (-not $title) { throw 'Type a short title first (the box under "Send for review"). It describes the work you send.' }
    if ($title.Length -gt 200) { throw 'The title is too long (200 characters at most).' }
    if (-not (Flow-Ref $dir ('refs/remotes/origin/' + $base))) { throw ('This computer does not know the shared version (' + $base + ') yet. Connect to the internet once, click "Get latest", then try again.') }
    Set-State 'Saving your changes...'
    Must (Run-Cmd $script:Git @('add', '-A') $dir) 'git add'
    Check-Staged $dir
    $dq = Run-Cmd $script:Git @('diff', '--cached', '--quiet') $dir
    if ($dq.Code -eq 1) {
        $mf = Join-Path $TmpDir 'commitmsg.txt'
        Write-File $mf $title
        Must (Run-Cmd $script:Git @('commit', '-F', $mf) $dir) 'git commit'
        Write-Log ('Saved: ' + $title)
    } elseif ($dq.Code -ne 0) {
        throw ('Could not check your changes: ' + (($dq.Err + ' ' + $dq.Out).Trim()))
    }
    $cnt = Run-Cmd $script:Git @('rev-list', '--count', ('origin/' + $base + '..HEAD')) $dir
    $ahead = 0
    if ($cnt.Code -eq 0 -and $cnt.Out.Trim() -match '^\d+$') { $ahead = [int]$cnt.Out.Trim() }
    if ($ahead -lt 1) { throw ('Nothing to send yet: your task has no changes compared with ' + $base + '. Make some changes first.') }
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Force }
    Set-State 'Writing the work file...'
    Must (Run-Cmd $script:Git @('bundle', 'create', $out, $branch, ('^origin/' + $base)) $dir) 'Save the work file'
    Must (Run-Cmd $script:Git @('bundle', 'verify', $out) $dir) 'Check the work file'
    return @{ Branch = $branch; Title = $title; Ahead = $ahead; Base = $base }
}
$btnFlowLan.Add_Click({ Invoke-Safe {
    $dir = Need-Dir
    $peers = @(Lan-LoadPeers | Where-Object { $_ })
    if ($peers.Count -lt 1) { throw 'No paired PC yet. Open "LAN transfer" and pair with the other PC first.' }
    $of = Get-OriginFull $dir
    if (-not $of) { throw 'This project is not connected to a GitHub repository, so the other PC cannot match it to its own copy of the project.' }
    $names = @($peers | ForEach-Object { [string]$_.name })
    $pick = $names[0]
    if ($names.Count -gt 1) {
        $pr = Ask-Form 'Send to a paired PC' @(@{ Key = 'pc'; Label = 'Which paired PC do you want to send to?'; Type = 'combo'; Items = $names; Default = $names[0] }) 'Send'
        if ($null -eq $pr) { return }
        $pick = ([string]$pr['pc']).Trim()
        if ($names -notcontains $pick) { throw ('"' + $pick + '" is not one of your paired PCs: ' + ($names -join ', ')) }
    }
    $peer = $peers | Where-Object { [string]$_.name -eq $pick } | Select-Object -First 1
    $pick = [string]$peer.name
    Set-State ('Looking for ' + $pick + ' on the network...')
    $addr = Lan-DiscFind $pick $LanDiscPort (Lan-MyName) 1500
    if ($addr) {
        Write-Log ('Found ' + $pick + ' at ' + $addr + '.')
    } else {
        $addr = Ask-Input 'Send to a paired PC' ('GitDock could not find ' + $pick + ' by itself. Type its address. It is shown on that PC under "Accept work from paired PCs" (switch it on there first).') ([string]$peer.addr) $false
        if ($null -eq $addr) { return }
        $addr = $addr.Trim()
    }
    if ($addr -notmatch '^[A-Za-z0-9._-]+$') { throw 'Type the address of that PC, for example 192.168.1.20.' }
    $tmp = Join-Path $TmpDir ('send-' + [guid]::NewGuid().ToString('N') + '.bundle')
    try {
        $b = Flow-BundleForLan $dir $tmp
        Set-State ('Sending to ' + $pick + '... (the window may pause until it is done)')
        Write-Log ('Sending "' + $b.Title + '" (' + $b.Branch + ') to ' + $pick + ' at ' + $addr + '...')
        [void](Lan-SendFile $pick $addr $LanXferPort $tmp $of $b.Branch $b.Title (Lan-MyName))
    } finally {
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    }
    Lan-SetPeerAddr $pick $addr
    Write-Log ('Sent "' + $b.Title + '" (' + $b.Branch + ', ' + $b.Ahead + ' change(s) on top of ' + $b.Base + ') to ' + $pick + '. It waits in their Review inbox under "Work files received (no internet)" and still needs a review.')
    $txtFlowTitle.Text = ''
    Set-State 'Work sent.'
} })
# ---------------- phase 7 (part C): Help button ----------------
$AppVersion = '0.7 (development)'
$AppVersionNumber = '0.7.0'
$UpdateRepo = ''   # owner/repo of the GitDock releases on GitHub; empty = the update check is not set up yet
function Test-NewerVersion([string]$Tag, [string]$Current) {
    $v = $Tag.Trim().TrimStart('v', 'V')
    if ($v -match '^\d+$') { $v = $v + '.0' }
    try { return (([version]$v) -gt ([version]$Current)) }
    catch { throw ('Could not read the version number "' + $Tag + '" of the newest release.') }
}
function Check-Updates {
    if (-not $UpdateRepo) {
        [void][System.Windows.Forms.MessageBox]::Show('The update check is not set up yet: GitDock does not know where its releases are published. (Set $UpdateRepo near the top of the Help section in GitDock.ps1 to owner/repo of the GitDock repository.)', 'GitDock - updates')
        return
    }
    Set-State 'Checking for updates...'
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $rel = Invoke-RestMethod -Uri ('https://api.github.com/repos/' + $UpdateRepo + '/releases/latest') -Headers @{ 'User-Agent' = 'GitDock' } -TimeoutSec 10
        $tag = ([string]$rel.tag_name).TrimStart('v', 'V')
        $newer = Test-NewerVersion $tag $AppVersionNumber
        if ($newer) {
            Write-Log ('A newer version is available: ' + $tag + ' (this is ' + $AppVersionNumber + ').')
            $ans = [System.Windows.Forms.MessageBox]::Show('A newer version is available: ' + $tag + ' (you have ' + $AppVersionNumber + ').' + "`r`n`r`n" + 'Open the download page?', 'GitDock - updates', 'YesNo')
            $url = [string]$rel.html_url
            if ($ans -eq 'Yes' -and $url -match '^https://github\.com/') { Start-Process $url }
        } else {
            Write-Log ('GitDock is up to date (' + $AppVersionNumber + ').')
            [void][System.Windows.Forms.MessageBox]::Show('You have the newest version (' + $AppVersionNumber + ').', 'GitDock - updates')
        }
    } catch {
        Write-Log ('Update check failed: ' + $_.Exception.Message)
        [void][System.Windows.Forms.MessageBox]::Show('Could not check for updates: ' + $_.Exception.Message, 'GitDock - updates')
    }
    Set-State 'Update check finished.'
}
$btnHelp.Add_Click({ Invoke-Safe {
    $msg = "GitDock " + $AppVersion + "`r`nGitHub, made easy - for small teams and beginners.`r`n`r`nFirst steps:`r`n1. 'Accounts': sign in to GitHub.`r`n2. Add your project (a folder or a ZIP).`r`n3. 'Simple flow': 'Start a task', make your changes, then 'Send for review'.`r`n`r`nEverything GitDock does is written on the 'Activity' page.`r`nGitDock keeps its own data in:`r`n" + $AppDir + "`r`n`r`nMore help: README.md in the GitDock folder."
    $helpAns = [System.Windows.Forms.MessageBox]::Show($msg + "`r`n`r`n" + 'Check for a newer version now?', 'GitDock - help', 'YesNo')
    if ($helpAns -eq 'Yes') { Check-Updates }
} })
# ---------------- phase 7 (part B): first-run welcome ----------------
$WelcomeFile = Join-Path $AppDir 'welcome-shown.txt'
$form.Add_Shown({
    try {
        if (-not (Test-Path -LiteralPath $WelcomeFile)) {
            $msg = "Welcome to GitDock!`r`n`r`n1. Open 'Accounts' and sign in to GitHub.`r`n2. Add your project (a folder or a ZIP).`r`n3. Open 'Simple flow': 'Start a task', make your changes, then 'Send for review'.`r`n`r`nEvery button has a tooltip. Nothing is sent to the shared version without a review."
            [void][System.Windows.Forms.MessageBox]::Show($msg, 'GitDock - welcome')
            [IO.File]::WriteAllText($WelcomeFile, (Get-Date).ToString('o'), (New-Object System.Text.UTF8Encoding($false)))
        }
    } catch { }
})
# ---------------- start ----------------
Load-Projects
Refresh-ProjCombo
Update-GoText
Show-Page 0
try { [void]$form.ShowDialog() }
catch { [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, 'GitDock - error') | Out-Null }
