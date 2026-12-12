# Feature parity: PowerShell app -> rewrite

Single source of truth for "what is left". Statuses use the ladder in `AGENTS.md`
(`[ ]` nothing, `[c]` Core+tests only, `[u]` UI wired but not seen/not run on real GitHub, `[x]` done).
Priority: **P0** parity (must), **P1** upgrade built together with the port, **P2** after parity.
`ps:NNNN` = line in `GitDock.ps1` (page layout start or key function; the click handlers sit
between lines 2511 and 3547, search for the button text).

Status counted on 2026-12-04: 6 of 18 pages exist in the rewrite, 24 of about 150 buttons.
Nothing is `[x]` yet, because nothing has been seen on screen by the user or run for real on GitHub.

## APP - whole window (Phase 0)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| APP-01 | Project picker: add folder, add ZIP, remove | [u] | P0 | ps:940-1031, 1805 | Gap: not seen on screen. Picker + Add folder/Add ZIP/Remove in the header (remove confirms) |
| APP-02 | Per-project saved settings (source, repo, private, message, run command, app name, logo, build type, workflow, Java/Gradle/task, 5 checkboxes, account) | [u] | P0 | ps:940-1019 | `ProjectStore` in Core (tests), Build page loads/saves its form per project via `OnSaving`. Gap: `account` field stored but no UI yet (BUILD-09) |
| APP-03 | Reopen last project | [u] | P0 | ps:971 | `ProjectStore.Current` is reopened at start (falls back to `LastFolderStore`) |
| APP-04 | Account chip (green/amber, click opens Accounts) | [ ] | P0 | ps:2021 | |
| APP-05 | Tools line (Git, GitHub CLI, signed in as ...), rechecked on window focus | [ ] | P0 | ps:793-866 | also detect adb, keytool |
| APP-06 | Five-step progress strip, busy bar, status line | [ ] | P0 | ps:679-688 | busy bar needed by every long job |
| APP-07 | Timestamped log, Copy log, every line to `activity.log` (trim 1 MB -> 3000 lines) | [u] | P0 | ps:664 | `ActivityLog` (Core) with token and URL-password redaction; wired into the shell log. Gap: not seen on screen |
| APP-08 | One job at a time + Cancel | [ ] | P0 | ps:1637 | needs `CancellationToken` through `IToolRunner` |
| APP-09 | Tooltip on every control, plain-language labels | [ ] | P0 | all | enforced by a UI test (every button has a tooltip) |
| APP-10 | Each page fills itself on first open | [ ] | P0 | ps:1767 | page registry `OnShown` |
| APP-11 | Help button, first-run welcome, update check | [ ] | P0 | ps:5313 | Phase 8 |
| APP-12 | Install tools (winget Git + gh), Sign in / Grant permissions / Sign in again, Check again | [ ] | P0 | ps:867-904 | Linux: show links instead of winget |
| APP-13 | Resizable window, light + dark theme | [u] | P1 | - | window resizes; `Design/Tokens.axaml` + `Styles.axaml` exist (dark + light) and are loaded in App.axaml; pages still use old look until 0.2; no theme switch yet |
| APP-14 | Dialog service: confirm, input, multi-field form, text viewer, pickers | [ ] | P1 | ps:1843-1911 | every `Ask-Form` becomes one call |
| APP-15 | Toasts and friendly empty states ("Sign in first", "Add a project first") | [ ] | P1 | - | replaces exceptions for missing prerequisites |

## FLOW - Simple flow (Phase 1)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| FLOW-01 | Start a task: name -> `task/<slug>` (suffix if taken), fetch, cut from staging or default | [u] | P0 | ps:3930-4140 | name is optional, no confirm for unsent changes, no `EnsureIdentity`, no title prefill |
| FLOW-02 | Send for review: title required, description, refuse shared branches, secret + 95 MB checks, save, "nothing to send", push, update or open request | [c] | P0 | ps:486, 1314 | Core `TaskFlow.SendForReview` exists and is tested; the app uses a simplified copy (body always "Sent from GitDock.") |
| FLOW-03 | Get latest (autostash merge on task, ff-only on shared, clean cancel on conflict) | [u] | P0 | ps:3965 | missing: confirm when changes are unsent |
| FLOW-04 | Back to the shared version (disabled when there, refuses with unsent changes) | [ ] | P0 | ps:486 | |
| FLOW-05 | "Where you are" card (project, task/shared, base, unsent files, ahead/behind) | [c] | P0 | ps:3976 | Core `FlowStatus`; nothing calls it |
| FLOW-06 | Your requests waiting for review: #, title, coloured status, Open on GitHub, Refresh | [u] | P0 | ps:486 | list is one raw text line per row |
| FLOW-07 | Save as a file (git bundle, no internet) | [ ] | P0 | ps:5238 | Phase 6 |
| FLOW-08 | Open a work file | [ ] | P0 | ps:4611 | Phase 6 |
| FLOW-09 | Send to a paired PC | [ ] | P0 | ps:4941 | Phase 6 |

## BUILD - Commit & Build (Phase 2)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| BUILD-01 | Project card: source folder or ZIP, repo (name or owner/name, validated), private-if-new, branch label, commit message (default "Update <date>") | [u] | P0 | ps:224, 1045 | detect Android project and workflows; repo from origin; name from folder/ZIP. `BuildSource.Inspect(source, typedRepo, type, workflow, remoteUrl)` -> `SourceInfo`; `WorkFolder`, `SafeName`, `BranchLabel`. Gap: not seen on screen |
| BUILD-02 | Run command inside the project before commit | [u] | P0 | ps:1219 | `PreCommand(shell).Run(cmd, folder)`; Gap: not seen on screen |
| BUILD-03 | Android app name | [u] | P0 | ps:1172 | `AndroidApp.FindMain/SetName`; also finds the version-catalog plugin form; Gap: not seen on screen |
| BUILD-04 | Logo -> ic_launcher + round at every density, preview, crop-to-fill, adaptive-icon warning | [u] | P0 | ps:912-940 | `LogoIcons.Apply(folder, logo, crop)` -> `IconResult(Ok, Message, Written, Note)`; preview on the Build page. Gap: not seen on screen |
| BUILD-05 | Create signing key (keytool debug key, reused) | [u] | P0 | ps:1172 | |
| BUILD-06 | Build card: type (commit&push / Android APK / existing workflow), workflow file, Publish to Releases, Java, Gradle, task | [u] | P0 | ps:224, 1251 | Gap: not seen on screen |
| BUILD-07 | Checkboxes: Commit & push, Build on GitHub, Pull first (rebase), Open folder when done, Starter files | [u] | P0 | ps:224 | Gap: not seen on screen |
| BUILD-08 | Go button relabels itself and turns into Cancel | [u] | P0 | ps:1664 | Go and Cancel are two buttons that swap; Gap: not seen on screen |
| BUILD-09 | Tool + sign-in + workflow-scope check, switch to project's account, `gh auth setup-git` | [u] | P0 | ps:1428 | Core `BuildPreflight.Check`, wired into Go. Gap: switching to the project's saved account (the rewrite stores none yet); not run for real |
| BUILD-10 | Create repo (private/public) or link existing; line fresh local history up | [u] | P0 | ps:1337 | |
| BUILD-11 | ZIP: unwrap single top folder, mirror into working copy keeping signing key | [u] | P0 | ps:1126 | Core `ZipMirror.Apply(zip, dest)` -> `MirrorResult(Ok, Message, Lines)`; managed mirror, keeps `.git` and both signing-key paths; Gap: wired into Go, not seen on screen |
| BUILD-12 | Generate .gitignore by project kind (Android, Node, C/C++, Python, general) | [u] | P0 | ps:1228 | Core `GitIgnoreTemplates.EnsureExists(dir)`; Gap: wired into Go, not seen on screen |
| BUILD-13 | Starter README + MIT LICENSE | [u] | P0 | ps:2074 | Core `StarterFiles.Ensure(dir, name, login)`; Gap: wired into Go, not seen on screen |
| BUILD-14 | Write Android workflow if missing, or reuse own and switch type | [u] | P0 | ps:1251 | Core `AndroidWorkflow.Prepare(dir, type, file, options)`; Gap: wired into Go, not seen on screen |
| BUILD-15 | Stage, refuse files > 95 MB, warn on .env/keys/.pem/.pfx | [u] | P0 | ps:1314 | Core `SendChecks` (100 MB there; PowerShell says 95, keep 95 and test it) |
| BUILD-16 | Commit, pull --rebase (abort on conflict), push, or trigger workflow if nothing new | [u] | P0 | ps:1428 | `GitActions` commit/`Push` (false = nothing new)/`PullRebase`, `BuildRuns.Trigger`; Gap: wired into Go, not seen on screen |
| BUILD-17 | Wait for run (<=150 s to start, <=25 min, timer); on failure print key error lines | [u] | P0 | ps:1388-1428 | Core `BuildRuns.Wait` / `FailLines`, cancellable; Gap: wired into Go, not seen on screen, not run against real GitHub |
| BUILD-18 | Download artifacts, copy APKs to Downloads\GitDock Builds\<repo>\<App>_<time>.apk, open folder | [u] | P0 | ps:1586 | Core `BuildArtifacts.Download`; same-named APKs are numbered, not overwritten; Gap: wired into Go, not seen on screen, opening the folder, not run against real GitHub |
| BUILD-19 | APK folder button, Install APK on USB phone (adb, hint when signatures differ) | [u] | P0 | ps:2595 | Core `PhoneInstaller` (`FindAdb`, `Install`); Gap: no UI yet, APK folder button, not run with a phone |

## HIST - History & Branches (Phase 3)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| HIST-01 | Branch box: Checkout, New branch, Merge in (confirm, abort on conflict), Delete (local, safe), Tags (show, push all, delete here + GitHub) | [u] | P0 | ps:343, 1745 | Gap: not seen on screen; confirm dialogs (merge, delete branch, delete tag, push tags) not tried by hand |
| HIST-02 | Status, Fetch (--all --prune), Pull (--rebase, abort cleanly), Push, Undo last commit (soft reset) | [u] | P0 | ps:343 | Gap: not seen on screen; fetch/pull/push not run against real GitHub |
| HIST-03 | Commit table (last 80: id, date, author, message) | [u] | P0 | ps:1745 | Gap: not seen on screen |
| HIST-04 | Diff, Revert, Cherry-pick, Tag (annotated, optional push) | [u] | P0 | ps:343 | Gap: not seen on screen, not run against real GitHub (tag push) |
| HIST-05 | Stash (incl. untracked), Pop stash | [u] | P0 | ps:343 | Gap: not seen on screen |
| HIST-06 | Reset hard (type RESET, safety branch first) | [u] | P0 | ps:343 | danger level 3. Gap: not seen on screen |

## REPO / ACT / REL / ISS / GIST / SET / EXP - GitHub tools (Phase 4)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| REPO-01 | Owner box ((me) + orgs); table repository, visibility, updated, description | [u] | P0 | ps:286, 2397 | `RepoList`, `Pages/Repos`; not seen on screen |
| REPO-02 | New repo, Clone (adds as project), Use for project, Open | [u] | P0 | ps:2409 | `RepoActions`, `ProjectOrigin.Use` (sets origin, asks first). Gap: not seen on screen; not run against GitHub |
| REPO-03 | Visibility (public warning), Delete (type full name, delete_repo scope), Rename, Archive/Unarchive | [u] | P0 | ps:2665, 2677, 3045, 3068 | `RepoManage`, card on `Pages/Repos`; not seen on screen, never run against real GitHub. Archive uses `gh api PATCH` like the PowerShell app |
| REPO-04 | Fork (name or link), Sync fork, Star/Unstar, Watch/Stop watching | [u] | P0 | ps:3031, 3040, 3077, 3081 | `RepoSocial`, "Fork, star and watch" card; not seen on screen, never run against real GitHub |
| REPO-05 | Description/website/topics, Change default branch, Transfer ownership | [u] | P0 | ps:3054, 3084, 3091 | `RepoSettings`, two cards on `Pages/Repos`; topics are sent from a temp JSON file; not seen on screen, never run against real GitHub |
| REPO-06 | Copy clone link, Open on GitHub, Settings..., Backup (full mirror) to folder, right-click More menu | [u] | P0 | ps:2418 | `RepoActions.Backup`; buttons + context menu. Gap: PowerShell "Settings..." opens the in-app Settings page (secrets, access, website), which is not ported, so this opens GitHub's page instead; not seen on screen; not run against GitHub |
| ACT-01 | Runs table (#, workflow, title, branch, coloured result, started) | [u] | P0 | ps:307, 1698 | `ActionRuns`, Actions page (list). Gap: result not coloured; not seen on screen |
| ACT-02 | Refresh, Re-run, Cancel run, Delete run, Open | [u] | P0 | ps:307 | Gap: not seen on screen; not run against GitHub |
| ACT-03 | Download artifacts, Failed log (key lines), Full log viewer | [u] | P0 | ps:1414 | A re-download goes to a new folder instead of replacing. Gap: long logs show only the end; not seen on screen; not run against GitHub |
| ACT-04 | Run workflow (workflow, ref, inputs), Workflows (turn on/off) | [u] | P0 | ps:2505 | `WorkflowControl`, "Start a workflow" card on the Actions page (inline form instead of a popup). Gap: not seen on screen; not run against GitHub |
| REL-01 | Table (tag, title, published, Release/Draft/Pre-release) | [u] | P0 | ps:319, 1711 | `ReleaseActions.List`, Releases page. Gap: not seen on screen; not run against GitHub |
| REL-02 | New release (next version suggested, title, notes, auto-notes, draft, pre-release, attach files), Edit, Upload files | [u] | P0 | ps:319 | `Create`, `Details`/`Edit`, `Upload`; forms are inline cards. Next tag comes from the release list (the PowerShell app used local git tags). Gap: not seen on screen; not run against GitHub |
| REL-03 | Download, Delete (+tag), Clean old builds (keep newest N `build-<n>`), Open, Copy link | [u] | P0 | ps:319 | Download goes to a new folder each time. Clean-up asks first and can be cancelled. Gap: not seen on screen; not run against GitHub |
| ISS-01 | Issues / Pull requests + open/closed/all; table (#, title, state/draft, author, labels or branch) | [u] | P0 | ps:329, 1724 | `IssueActions.List`, Issues page ("Issues & PRs"; also Open, Copy link). Gap: not seen on screen; not run against GitHub |
| ISS-02 | New issue, New PR (from current branch, pushes first), Comment, Close, Reopen | [u] | P0 | ps:329 | `IssueActions.CreateIssue`, `CreatePullRequest` (pushes, base = GitHub default branch, refuses on it), `Comment`, `Close`, `Reopen`; two cards on the Issues page. Gap: not seen on screen; not run against GitHub |
| ISS-03 | Merge PR (squash / merge commit / rebase, optionally delete branch) | [u] | P0 | ps:329 | `IssueActions.Merge(repo, n, MergeMethod, deleteBranch)`, `CanMerge`; merge card with a confirm dialog (level 2). Only open non-draft PRs; GitHub still applies the branch rules and its refusal is logged. Gap: not seen on screen; not run against GitHub |
| ISS-04 | Labels, Assign to me, Approve, Request changes, View diff, Checkout PR, Open | [u] | P0 | ps:329, 3221-3263 | `IssueActions.AddLabels`, `AssignToMe`, `Approve`, `RequestChanges`, `Diff`, `Checkout`; on the Issues page, confirm before Approve and Check out. Gap: not seen on screen; not run against GitHub |
| GIST-01 | Table (description, files, visibility, updated, id); Refresh, New (public/secret), Open, Clone, Description, Delete | [u] | P0 | ps:361, 2423 | `GistActions`, Gists page. Seen on screen, list read from real GitHub (empty account). Gap: New, Clone, Description, Delete never run for real |
| SET-01 | Secrets (write-only, hidden input), Variables | [u] | P0 | ps:368, 2441-2475 | `RepoConfig`, Repo settings page (`$` in a secret is escaped; the PowerShell app did not). Gap: not seen on screen; not run against GitHub |
| SET-02 | Collaborators (invite with permission level) | [u] | P0 | ps:368 | `RepoConfig.Invite`/`Delete`. Gap: not seen on screen; not run against GitHub |
| SET-03 | Website/Pages (enable from branch with / or /docs, open site) | [u] | P0 | ps:368 | `RepoConfig.EnableSite`. Gap: not seen on screen; not run against GitHub |
| SET-04 | Branch protection (protect/unprotect selected branch) | [u] | P0 | ps:368 | Same rule body as the PowerShell app (no approval count), not `ClubRules.ProtectionBody`. Gap: not seen on screen; not run against GitHub |
| SET-05 | Webhooks, Deploy keys | [u] | P0 | ps:368 | `RepoConfig.AddWebhook`/`AddDeployKey` (a private key is refused). Gap: not seen on screen; not run against GitHub |
| EXP-01 | Search: Repositories / Code / Notifications (GitHub syntax, Enter runs) | [u] | P0 | ps:379, 2475 | `ExploreActions`, Explore page. Repository search and Enter seen working on real GitHub. Gap: Code and Notifications not run for real |
| EXP-02 | Open, Fork, Star, Clone, Watch, Mark all read | [u] | P0 | ps:379 | Mark all read asks first. Gap: not seen on screen; not run against GitHub |

## INBOX / PIPE / CLUB - team pages (Phase 1)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| INBOX-01 | Show: asked me / open requests from others / work files received; columns #, title, from, branch, opened | [u] | P0 | ps:530, 4139 | one list, raw text; add the filter and columns |
| INBOX-02 | Read the changes | [u] | P0 | ps:4177 | |
| INBOX-03 | Approve (with confirm), Request changes, Comment | [u] | P0 | ps:4177 | confirm exists for Approve only |
| INBOX-04 | Open on GitHub | [ ] | P0 | ps:530 | |
| INBOX-05 | Send received work to GitHub for review, Discard received work | [ ] | P0 | ps:4611 | Phase 6 |
| PIPE-01 | Five cards Working / In review / Staging / Testing / Production | [u] | P0 | ps:4223 | Core `Pipeline.Read`; needs a real GitHub run |
| PIPE-02 | Promote (Leads) | [u] | P0 | ps:4297 | real run needs a person watching |
| PIPE-03 | Undo release (Leads, revert request) | [u] | P0 | ps:4297 | same |
| PIPE-04 | Open on GitHub, Refresh button | [ ] | P0 | ps:556 | the page only has "Read the pipeline" |
| CLUB-01 | Organization box + Create new org (opens GitHub), Open on GitHub | [ ] | P0 | ps:442, 3647 | |
| CLUB-02 | Team-permission status + Grant team permission | [c] | P0 | ps:3568-3582 | `GhAccount.HasTeamScope` exists |
| CLUB-03 | Project box + New project (public/private, README, staging branch, offer to apply rules) | [c] | P0 | ps:3599, 3668-3721 | `ClubClient.EnsureTeams/GrantTeams/EnsureStagingBranch` exist |
| CLUB-04 | People table with "(you)", role, status, greyed pending invitations | [u] | P0 | ps:3608 | |
| CLUB-05 | Invite by username or email | [ ] | P0 | ps:442 | username only today; invitations by email missing |
| CLUB-06 | Change role, Remove / cancel invitation | [u] | P0 | ps:3702 | |
| CLUB-07 | Five safety-rule checkboxes, Apply, Check current rules, plain-language paid-plan / not-owner errors | [u] | P0 | ps:3721-3767 | `Apply` never run for real |

## LOG / BAK / LAN / ACC / MIG - rest (Phases 5-7)

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| LOG-01 | Activity page: newest 500 lines, Refresh, Open folder, Copy | [x] | P0 | ps:575, 4367 | `ActivityLog` + Activity page; seen on screen (shows the PowerShell app's earlier lines too) |
| BAK-01 | Back up this project / all projects (mirror), table (repo, last backup, size, folder), Open folder | [u] | P0 | ps:589, 4381-4466 | `RepoBackups` (Core + tests); `Pages/Backups`, `BackupRunner`. Gap: not seen on screen, not run against GitHub |
| BAK-02 | Automatic schedule (1/6/12/24 h) while open | [u] | P0 | ps:4445 | `BackupSchedule` (Core + tests); `BackupTimer` (1 min tick, needs a checked sign-in like the PS app). Gap: not seen on screen |
| BAK-03 | Backup that also runs when the app is closed (OS scheduled task / tray) | [ ] | P2 | README | |
| LAN-01 | Pairing code (6 digits, 5 min, 3 tries, never on the wire) | [ ] | P0 | ps:4691-4730 | spec page first, port the 78 lantest checks |
| LAN-02 | Pair by address + code, paired PCs list with Forget | [ ] | P0 | ps:4775-4850 | peer secrets behind a secret-store seam (DPAPI only on Windows) |
| LAN-03 | "Accept work from paired PCs" switch | [ ] | P0 | ps:5158 | |
| LAN-04 | UDP discovery by name; signed, checksummed TCP transfer | [ ] | P0 | ps:4885-5069 | |
| ACC-01 | Accounts table (account, In use, projects using it, permissions) | [u] | P0 | ps:389, 2045 | Gap: Core done and tested (`GhClient.ListAccountRows` / `GhScopes.Overview`). The Accounts page now shows account, In use and permissions per row (written, not seen on screen, so `[u]` stays); "projects using it" needs the project list (ProjectStore, 0.4) |
| ACC-02 | Switch account | [u] | P0 | ps:2026 | |
| ACC-03 | Add account, Use for this project, Sign out, Open profile | [c] | P0 | ps:2033, 2994-3027 | Gap: Core and page buttons done: Add account (`LoginArguments` through `IExternalLauncher`), Sign out (confirm), Open profile, Use this account. Not seen on screen. Still open: Use for this project (needs ProjectStore, roadmap 0.4) |
| ACC-04 | Setup card: Install tools, Sign in/Grant permissions, Check again, status text | [u] | P0 | ps:389, 852-862, 2066-2070 | Gap: card and tool-version detection written, not seen on screen. Install tools still open (roadmap 0.5) |
| MIG-01 | From/To accounts, Load repositories, All/None, include forks/archived | [u] | P0 | ps:402, 2092 | Gap: not seen on screen; not run against real GitHub. |
| MIG-02 | Copy: wiki, releases + files, labels, issues + comments, PRs as closed records, Actions variables, collaborators, Pages setting, stars/following, gists (resumable), make everything private | [u] | P0 | ps:2096-2289, 2353-2384 | one Core step class per item. Gap: UI wired (options boxes, run in `MigrateViewModel`), not seen on screen, never run against real GitHub (needs the user and the throwaway account). Code/branches/tags/topics/default branch and "make everything private" (`makePrivate`) in `MigrationCodeStep` (tested on local repos); wiki, labels, variables, collaborators, Pages, archive in `MigrationExtrasStep`; releases + files in `MigrationReleasesStep`; issues + comments + PRs as records in `MigrationIssuesStep`; stars/following + gists in `MigrationAccountStep` (gist ids already copied are passed in and reported back, the caller keeps the file; a gist file GitHub cut short is reported, not copied half). |
| MIG-03 | If it exists: skip or overwrite; Preview plan, Start/Stop, Backup to folder, Open reports, Markdown report, list of what GitHub cannot copy | [u] | P0 | ps:2302-2394 | Gap: Core `MigrationRun` (plan, confirm text, run order, Markdown report, gist state file) tested with fakes; page has Show plan, Start copying, Stop, overwrite box and shows the report. "Backup to folder" (`MigrationBackup`, read-only mirrors into a dated folder) and "Open reports" (opens `MigrationStore.DefaultFolder()`) are on the page. Still missing: a list of past reports inside the app; not seen on screen, backup not run against real GitHub. |

## SHIP - Phase 8

| ID | Feature | St | Pri | PS | Gap / upgrade |
|---|---|---|---|---|---|
| SHIP-01 | Installer + auto-update (Velopack), replaces install.ps1, both .bat files, team zip | [ ] | P0 | install.ps1 | |
| SHIP-02 | Docs cleanup (README trimmed), retire `GitDock.ps1` once every P0 row is `[x]` | [ ] | P0 | - | |
| SHIP-03 | Final product name decision (other projects use "GitDock") | [ ] | P0 | README | keep the name in `ProductInfo` only |
| SHIP-04 | Group chat about a repo / push / update | [ ] | P2 | README | after networking works |
| SHIP-05 | macOS support | [ ] | P2 | README | still open |
