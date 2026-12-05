# Progress log

Top block "Now" is rewritten every slice; below it ONE line per slice, newest first.

## Now

- State: `green` (2026-12-05: `dotnet build GitDock.slnx` 0 warnings, 0 errors; `dotnet test` 350/350 before this slice, Core untouched since).
- Phase 0: 0.1 done. **0.2 in progress: 0.2a done** = `Shell/` (`PageViewModel`, `PageDefinition`, `PageRegistry`, `IShellHost`), `Services/IDialogService` + `WindowDialogService` (dialogs moved out of code-behind), and the **Accounts page moved** to `Pages/Accounts/` (CommunityToolkit commands, tooltips, Card styles). `MainViewModel` implements `IShellHost` (`RunJobAsync`, `ResetSession`, `Gh`, `Dialogs`) and registers `accounts`; the other five pages are still inside `MainViewModel`. The blocker below is solved (both packages installed: Mvvm 8.4.0, DataGrid 12.1.2).
- Next: **0.2c** move Review inbox to `Pages/Inbox/` (list, Read the changes, Approve with confirm, Request changes, Comment), then Club/People, Simple flow; then generate the sidebar from `PageRegistry` and delete `Page`/`IsXPage`/`ShowPage` and the `Nav*` handlers; then rename `MainViewModel` to `ShellViewModel`. 0.2a and 0.2b (Accounts, Pipeline) are done.
- Needs the user (not blocking): a screenshot of Accounts (check sign-in, show accounts, use this account); `[u]` stays until seen.

## Log

- 2026-12-05 0.2b: Pipeline page moved to `Pages/Pipeline/` (Read pipeline, Promote, Undo release as commands; `IDialogService.ConfirmFromBackground`; `IShellHost` gained `Login`, `Role`, `GitHubRepoFullName`; `PageViewModel.OnSessionReset`, `PageRegistry.OpenPages`). Build green 0 warnings; not seen on screen, Promote/Undo not run against GitHub. Dead for now: `MainViewModel.CanPromote` (remove in cleanup).
- 2026-12-05 0.2a: shell skeleton (`Shell/`), dialog service, Accounts page moved to `Pages/Accounts/` on CommunityToolkit commands; build green 0 warnings, 350/350 tests green before; not seen on screen. Files: Shell/*, Services/*, Pages/Accounts/*, ViewModels/MainViewModel.cs, Views/MainWindow.axaml(.cs), App.axaml(.cs). Tool note: PowerShell env-var syntax is blocked in `run_command`; use the `cmd` form from AGENTS.md.
- 2026-12-04 0.1: design tokens + component styles added (`Design/Tokens.axaml`, `Design/Styles.axaml`), wired in `App.axaml`; build green.
- 2026-12-04 docs: `AGENTS.md`, `feature-parity.md`, `roadmap.md`, `architecture.md`, `design-system.md` written by the previous agent (untracked in git until committed); this log file was missing and is created now.
