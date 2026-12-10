# Handoff

Read this after `AGENTS.md`. Open other files only when the task needs them. Rewrite the "State" and "Next" parts after every commit. Keep this file under 60 lines.

## State
- Last code commit: 9d2dc72 (MIG-02 releases step). `dotnet test` 440/440, build 0 warnings, on 2026-12-10.
- MIG-01 is `[u]` (Migrate page wired in 5b2f4b3). MIG-02 Core done so far: code (`MigrationCodeStep`), wiki, labels,
  variables, collaborators, Pages, archive (`MigrationExtrasStep`), releases + files (`MigrationReleasesStep`).
  Shared text helpers (Neutralize, Iso, Text, Child, the "already existed" note) are in `MigrationText`.
- `rewrite/r.log` is an untracked build log. Leave it alone and do not commit it.

## Next
1. MIG-02 Core, remaining: issues + PRs as records (spec `GitDock.ps1` 2213-2243; skipped when the repository
   already existed, see `MigrationText.ExistingRepositoryNote`); then stars/following, gists, make everything private.
   Step pattern: see `MigrationReleasesStep` (runners in, report lines out, tests with `FakeToolRunner`).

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
- Commit: `git_add` with `path` = repository root and full file paths in `paths`, then `git_commit` with the same `path`.
  Do not use `add_all` (it would take `r.log`). `git commit -m "..."` through `run_command` broke on quoting.

## Needs the user (not blocking)
- A screenshot of the pages; `[u]` items stay until seen.
