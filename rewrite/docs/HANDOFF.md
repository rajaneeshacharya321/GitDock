# Handoff

Read this after `AGENTS.md`. Open other files only when the task needs them. Rewrite the "State" and "Next" parts after every commit. Keep this file under 60 lines.

## State
- BAK-01/02 are `[u]` (page `Pages/Backups`, `Services/BackupRunner` + `BackupTimer`, started in `App.axaml.cs`; the timer only runs once the sign-in was checked, like ps). Core: `new RepoBackups(MigrationCodeStep.CreateGitRunnerAs(token), RepoBackups.DefaultRoot())` -> `Backup(full)` -> `BackupResult(Ok, Message, Folder)`, `BackupAll(repos, log, ct)` -> `BackupAllResult(Done, Failed, Lines, Summary)`, `List()` -> `BackupRow(Repo, When, Megabytes, Folder, Path, Line)`; `RepoBackups.CheckFull`, `DistinctRepos`, `ProjectRepos(projects, git, workRoot)`. `BackupSchedule.Default()` -> `Load()`/`Save`/`MarkRun(when)`, statics `IsDue(settings, now)`, `NextText`, `HoursChoices`. Repo of a project: `BuildSource.RepoFromRemoteUrl(origin)` of `BuildSource.WorkFolder(source, repo, workRoot)`.
- Last code commit: BAK-01/02 UI. Core tests 946/946 on 2026-12-12. Before that: APP-01/03 (`ProjectStore` -> `Projects`, `Current`, `Add(source)`, `Select`, `Remove`, `Save`; `ProjectSettings` has the PowerShell JSON names).
- Projects: `host.CurrentProject`, `host.Projects` (all, for the backup page), `host.SaveProjects()`. A page with per-project form text overrides `PageViewModel.OnSaving()` (copy the form into `host.CurrentProject`) and reloads on host `CurrentProject` change (see `BuildViewModel.LoadProject`). `ShellViewModel.AddProject(path)`.
- ISS-03: `IssueActions.Merge(repo, number, MergeMethod, deleteBranch)`, `MergeFlag`, `MergeMethodTexts`, `CanMerge(kind, row)`; merge card on the Issues page, confirm first.
- ISS-02: `new IssueActions(GhClient.CreateRunner(), host.Git)` adds `CreateIssue(repo, title, body)`, `CreatePullRequest(repo, folder, branch, title, body)`, `Comment(repo, kind, n, text)`, `Close`, `Reopen` -> `RepoManageResult`; bodies go through a temp `--body-file`.
- ISS-01: `new IssueActions(GhClient.CreateRunner())` -> `List(repo, IssueKind, state)` -> `IssueList(Ok, Message, Rows)` with `IssueRow(Number, Title, State, Author, Detail)`; statics `CleanState`, `Link(repo, kind, number?)`; page `Pages/Issues`. `dotnet test` does not build the app: run `dotnet build` too.
- REL-01..03: `new ReleaseActions(GhClient.CreateRunner())` -> `List`, `Create(repo, ReleaseForm, files)`, `Details`, `Edit`, `Upload`, `Download(repo, tag, folder)`, `Delete`, `FindOldBuilds(repo, keep)` + `DeleteAll(repo, tags, step, ct)`; statics `NextTag`, `CheckTag`, `FreeFolder`, `Link`, `OldBuildTags`; page `Pages/Releases`; `host.Dialogs.PickFilesAsync`.
- ACT-04: `WorkflowControl` (`List`, `Run(repo, id, ref, inputsText)`, `SetEnabled`, `Check`); inline "Start a workflow" card on the Actions page; `IShellHost.Branch`.
- REPO-06 is `[u]`: `RepoActions.Backup(owner, name, parent)`, `host.Dialogs.CopyTextAsync`. Gap: "Settings..." opens GitHub until the Settings page is ported.
- REPO-05: `new RepoSettings(GhClient.CreateRunner())` -> `Read(full)` (`RepoDetailsResult.Details`), `Save(full, desc, site, topicsText)`, `SetDefaultBranch(full, branch)`, `Transfer(full, owner, typedFull)`; `ParseTopics`, `IsValidBranch`.
- REPO-04: `new RepoSocial(GhClient.CreateRunner())` -> `Fork(text)`, `SyncFork(full)`, `SetStar(full, bool)`, `SetWatch(full, bool)` -> `RepoManageResult`; `RepoSocial.ParseSpec(text)` -> "owner/name" or null (links ok). Page helper `SocialAsync`.
- REPO-03: `new RepoManage(GhClient.CreateRunner())` -> `SetVisibility(full, makePublic)`, `Delete(full, typed)`, `Rename(full, newName)`, `SetArchived(full, archive)` -> `RepoManageResult(Ok, Message, NeedsDeleteScope)`. On `NeedsDeleteScope` the page asks, then `host.Launcher.RunGhInWindowAsync(GhClient.RefreshArguments("delete_repo"))`. Page pattern: `ChangeAsync(title, (m, full) => ...)` on `ReposViewModel`, `FullName` = picked owner/name.
- BUILD-09 gap: no switch to a project's saved account (nothing stores one yet).
- Build page is `[u]`: project card, build card, Go/Cancel, step lines. Pipeline log/step callbacks are posted to the UI thread. Never run against real GitHub.
  Branch label and logo preview are on the page. ZIP work folder is `%LOCALAPPDATA%/GitDock/work`.
  A property named like a Core class (`PreCommand`) hides the class inside the view model; it is `BeforeCommand`.
- BuildPipeline: `BuildPipeline.Check(plan)` -> first problem text or null. `new BuildPipeline(git, gh, PreCommand.CreateShell(), buildRuns, buildArtifacts, workRoot).Run(plan, confirmSecrets, new BuildReport(log, step, state), ct)` -> `BuildPipelineResult(Ok, Message, Repo, Type, Workflow, Folder, Artifacts, Open, FailedStep)`.
  Cancel and a declined secrets question throw `OperationCanceledException` (use inside `host.RunCancellableJobAsync`). After a run copy `Repo`, `Type`, `Workflow` back into the form (they may change). `Open` is a folder, an APK or an https address: hand it to the launcher. The host does the BUILD-09 checks (tools, sign-in, workflow scope, `gh auth setup-git`, project account) BEFORE `Run`. `plan.Login`/`UserId` come from the signed-in account.
- Host API for the Build page: `host.RunCancellableJobAsync(title, ct => message)` (check `ct` between steps, throw `OperationCanceledException`), `host.CanCancel`, `host.CancelJob()`, `host.Dialogs.PickFileAsync(title, "zip")`, `PickFolderAsync`.
- BUILD-01 Core is `[c]`: `BuildSource.Inspect(source, typedRepo, currentType, currentWorkflow, remoteUrl?)` -> `SourceInfo(IsZip, IsAndroid, Repo, Workflows, Type, Workflow)` or null
  (fill the form from it when the source box changes; pass `path => repo origin url` for a folder). `BuildSource.WorkFolder(source, repo, workRoot)` is the folder the work happens in. `SafeName`, `RepoFromRemoteUrl`.
- BUILD-11 is `[c]`: `ZipMirror.Apply(zipPath, destination)` -> `MirrorResult(Ok, Message, Lines)`; log `Lines`, stop when `!Ok`. Unwraps single top folders
  (not app/src/lib/docs), mirrors into the folder, leaves `.git` alone, and keeps an existing `debug.keystore` / `app/debug.keystore`.
- BUILD-10 is `[c]`: `new RepoLink(git, gh).Ensure(folder, repo, login, userId, isPrivate)` -> `RepoLinkResult(Ok, Message, Repo, Kind, Lines)`;
  log `Lines`, stop when `!Ok`, use `Repo` (the repo actually linked, may differ from what was typed). Repo text starting with `-` is refused. Phase 3 (Commit & Build) has started: BUILD-12 (`GitIgnoreTemplates`) and BUILD-13 (`StarterFiles`),
  BUILD-14 (`AndroidWorkflow.Prepare` -> `WorkflowPlan(Ok, Type, FileName, Message)`; `Type` may switch to `ExistingWorkflow`) are `[c]`.
- BUILD-04 is `[c]`: `LogoIcons.Apply(folder, logoPath, crop)` -> `IconResult(Ok, Message, Written, Note)`; log `Message` and `Note` when set, stop when `!Ok`. `LogoIcons.Read(path, out error)` gives an `SKBitmap` for the preview. Core now references SkiaSharp.
- BUILD-05 is `[c]`: `new SigningKey(new GitRunner(SigningKey.FindKeytool())).Create(folder)` -> `KeyResult(Ok, Message, Path, Created)`; log `Message`, stop when `!Ok`.
- BUILD-16/17 are `[c]`: `GitActions.Push` returns false when nothing was new; then `BuildRuns.Trigger(repo, wf, branch)` gives
  the old newest run id for `BuildRuns.Wait(repo, wf, branch, sha: null, afterId)`. After a real push pass `sha: HeadCommit()`.
- BUILD-18 is `[c]`: after success, `BuildArtifacts(gh).Download(repo, result.Run, appName, requireApk)` -> `ArtifactResult(Ok, Message, Folder, Show, Apks)`. The UI opens `Show`.
- BUILD-19 is `[c]`: `new PhoneInstaller(new GitRunner(PhoneInstaller.FindAdb())).Install(apk)` -> `InstallResult(Ok, Message)`.
- BUILD-02 is `[c]`: `new PreCommand(PreCommand.CreateShell()).Run(cmd, folder)` -> `PreCommandResult(Ok, Message, Lines)`; log `Lines`, stop the run when `!Ok`.
- BUILD-03 is `[c]`: `AndroidApp.SetName(folder, name)` -> `AndroidEdit(Done, Message, Note)`; log `Note` when set. `AndroidApp.FindMain(folder)` gives `src/main` (BUILD-04 reuses it for the icons).
- Phase 2 (History) is done to `[u]`: HIST-01..06 wired. None seen on screen.
- HIST-05/06: Core `GitStashActions` (`Stash`, `Pop`), `GitResetActions.ResetHard(id, typedWord)`. Level-3 pattern on the
  History page: TextBox + `Classes="danger"` button, `CanExecute` needs the typed word, cleared when the pick changes.
- HIST-04: `GitCommitActions` wired (`SelectedCommit`, Show/Revert/Cherry-pick buttons, new-tag form).
- HIST-03 is `[u]`: `GitHistory(GitRunner, GitRepo).Recent(80)` -> `CommitRow(Id, Date, Author, Message)`, shown in the "Recent commits" card. The page reads branches + commits together (`Snapshot`); actions that change history call `Act(..., refresh: true)`.
- HIST-01 and HIST-02 are `[u]`: Core `GitBranchActions(GitRunner, GitRepo)` -> `BranchResult(Ok, Message)` (bc695da) and the page
  `Pages/History/HistoryViewModel` + `HistoryView` (section WORK, id `history`, needs a project). Not seen on screen, not run against real GitHub.
  Pattern for page actions: `Act(title, a => a.Method(...), refreshBranches)` runs one `GitBranchActions` call via `RunProjectJobAsync`.
- Phase 7 (Migrate) is done to `[u]` (MIG-01..03 wired). Nothing there was run against real GitHub or seen on screen.
- Gap left in MIG-03: a list of past reports inside the app (now "Open reports" opens the folder only).
- `rewrite/r.log` is an untracked build log. Leave it alone and do not commit it.

## Next
1. Small P0 gaps on finished pages: PIPE-04 (Open on GitHub + Refresh), INBOX-04 (Open on GitHub), CLUB-01 (organization box, Open on GitHub), FLOW-04 (Back to the shared version), CLUB-05 (invite by email), Repositories "Settings..." opening the `settings` page with the picked repository.
2. Then Phase 6 (work files + LAN): write the spec page first (`rewrite/docs/lan.md`), then FLOW-07/08, INBOX-05, LAN-01..04.

## API for MIG-01
- Accounts: `host.Gh.ListAccountRows()` -> `.Login`, `.IsActive`
- Client for the source account: `new GhClient(GhClient.CreateRunnerAs(host.Gh.GetToken(login)))`
- Repositories: `MigrationSource.Load(client, login, includeForks, includeArchived)` -> `MigrationRepo`
- Row text: `MigrationSource.Describe(repo)`

## How to add a page
- `Pages/<Name>/<Name>ViewModel.cs`: `sealed partial class`, extends `PageViewModel`, takes `IShellHost`.
  - Override `Title`. Use `[ObservableProperty]` and `[RelayCommand(CanExecute = ...)]`.
  - Slow work: `await host.RunJobAsync("Title", () => "log message")` (returns false on error).
  - On host `PropertyChanged` for `IsBusy`, call `NotifyCanExecuteChanged` on each command.
  - Override `OnSessionReset` to drop data read as the previous account.
- `<Name>View.axaml` + `.axaml.cs`: copy the shape of `Pages/Accounts/AccountsView.axaml`
  (`ScrollViewer` > `StackPanel` > `Border Classes="card"`; text classes `pageTitle`, `cardTitle`, `muted`;
  button class `primary`; a tooltip on every control).
- `App.axaml`: add the `xmlns` and a `DataTemplate`.
- `Shell/ShellViewModel.cs`: add the `using` and one line:
  `.Register(new PageDefinition(id, title, section, needsProject, needsSignIn, () => new XViewModel(this)))`
  For Migrate: `"migrate", "Migrate", "ACCOUNTS", false, true`.

## Commands (verified)
- Test, cmd shell, in `rewrite/`, timeout 200 s:
  `dotnet test GitDock.slnx --nologo -v q > test.out 2>&1 & type test.out & del test.out`
- Commit: `git add <explicit paths>` through `run_command` (cwd = repository root; the `git_add` tool may not load), then `git_commit` with `path` = repository root.
  Do not use `add_all` (it would take `r.log`). `git commit -m "..."` through `run_command` broke on quoting.

## Needs the user (not blocking)
- A screenshot of the pages; `[u]` items stay until seen.
