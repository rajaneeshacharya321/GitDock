# Handoff

Read this after `AGENTS.md`. Open other files only when the task needs them. Rewrite the "State" and "Next" parts after every commit. Keep this file under 60 lines.

## State
- Last code commit: bc695da (HIST-01/02 Core: `GitBranchActions` + tests). `dotnet test` 513/513, build 0 warnings, on 2026-12-11.
- HIST-01 and HIST-02 are `[c]`: Core + tests done, no page yet. `GitBranchActions(GitRunner, GitRepo)` returns `BranchResult(Ok, Message)`;
  methods: StatusText, Fetch, Pull, Push, UndoLastCommit, Checkout, NewBranch, Merge, DeleteBranch, TagsText, PushAllTags, DeleteTag.
- Phase 7 (Migrate) is done to `[u]` (MIG-01..03 wired). Nothing there was run against real GitHub or seen on screen.
- Gap left in MIG-03: a list of past reports inside the app (now "Open reports" opens the folder only).
- `rewrite/r.log` is an untracked build log. Leave it alone and do not commit it.

## Next
1. Wire the History & Branches page for HIST-01/02 (UI only, Core is done). Page recipe below; confirm dialogs for Merge, Delete branch,
   Delete tag and Undo last commit (danger levels in `design-system.md`). Then set HIST-01/02 to `[u]`.
2. After that: HIST-03 (commit table, ps:1745), then HIST-04..06.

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
