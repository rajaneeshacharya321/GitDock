# Handoff

Read this after `AGENTS.md`. Open other files only when the task needs them. Rewrite the "State" and "Next" parts after every commit. Keep this file under 60 lines.

## State
- Last code commit: 2de4107 (MIG-03 backup + open reports). `dotnet test` 486/486, build 0 warnings, on 2026-12-10.
- Phase 7 (Migrate) is done to `[u]`: MIG-01, MIG-02, MIG-03 are wired on the Migrate page (copy options, Show plan, Start/Stop,
  report, Backup to folder, Open reports). Core steps are in `Migration*Step`, orchestration in `MigrationRun`, backup in
  `MigrationBackup`; shared text helpers in `MigrationText`. Nothing here was run against real GitHub or seen on screen.
- Gap left in MIG-03: a list of past reports inside the app (now "Open reports" opens the folder only).
- `rewrite/r.log` is an untracked build log. Leave it alone and do not commit it.

## Next
1. Phase 2, History & Branches (`HIST-01`, `HIST-02` first; PowerShell source ps:343, 1745 in `GitDock.ps1`). Core first in
   `GitDock.Core` (branch, fetch/pull/push, undo last commit) with xUnit tests on a real temp repo, then the page. Open
   `feature-parity.md` only at the HIST IDs. Order after that: HIST-03 (commit table), HIST-04..06.
   The user may prefer another phase (roadmap says phases 2-6 can be reordered); this is the default.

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
