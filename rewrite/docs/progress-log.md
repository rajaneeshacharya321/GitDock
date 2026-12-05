# Progress log

Top block "Now" is rewritten every slice; below it ONE line per slice, newest first.

## Now

- State: `green` (2026-12-05: `dotnet build GitDock.slnx` 0 warnings, 0 errors; `dotnet test` 350/350, Core untouched).
- Phase 0: 0.1 done. **0.2 in progress: 0.2a-0.2d done.** On the shell now (`Pages/`): Accounts, Pipeline, Review inbox, Club setup, People. Still inside `MainViewModel`: Simple flow only. The blocker below is solved (both packages installed: Mvvm 8.4.0, DataGrid 12.1.2).
- Next: **0.2e** move Simple flow to `Pages/Flow/` (task row, changes list with checkboxes, save, push, send for review, get latest; the repo bar/branch switcher stay in the shell); then generate the sidebar from `PageRegistry` and delete `Page`/`IsXPage`/`ShowPage`, the `Nav*` handlers, the dead `CanPromote` and the unused `ConfirmAsync` in `MainWindow.axaml.cs`; then rename `MainViewModel` to `ShellViewModel`.
- Needs the user (not blocking): a screenshot of Accounts, Review inbox, Club setup and People; `[u]` stays until seen.

## Log

- 2026-12-05 0.2d: Club setup and People moved to `Pages/Club/` and `Pages/People/` (commands with CanExecute, confirms through `IDialogService`, tooltips, cards; DataTemplates in `App.axaml`; registered as `club` and `people`). Old members, handlers and AXAML removed from `MainViewModel`/`MainWindow`. Fix over the old code: after a refused role change or removal the people list is no longer reloaded. Build green 0 warnings; Core untouched (350/350 from 0.2c); not seen on screen, no real Apply/invite/remove run.
- 2026-12-05 0.2c: Review inbox moved to `Pages/Inbox/` (`InboxViewModel` with CanExecute-gated commands Show requests / Read the changes / Approve with confirm / Request changes / Comment; `InboxView.axaml` with cards and tooltips; DataTemplate in `App.axaml`; page registered as `inbox`; old inbox members, code-behind handlers and AXAML removed from `MainViewModel`/`MainWindow`). Build green 0 warnings, 350/350 tests green; not seen on screen, no real approve/comment run. Picked up an unlogged, untracked `InboxViewModel.cs` from an earlier session and finished it. Tool note: `search_file` needs `include: "**/*.cs"` (a bare `*.cs` finds nothing) and scans `bin/obj` without a path scope.

- 2026-12-05 0.2b: Pipeline page moved to `Pages/Pipeline/` (Read pipeline, Promote, Undo release as commands; `IDialogService.ConfirmFromBackground`; `IShellHost` gained `Login`, `Role`, `GitHubRepoFullName`; `PageViewModel.OnSessionReset`, `PageRegistry.OpenPages`). Build green 0 warnings; not seen on screen, Promote/Undo not run against GitHub. Dead for now: `MainViewModel.CanPromote` (remove in cleanup).
- 2026-12-05 0.2a: shell skeleton (`Shell/`), dialog service, Accounts page moved to `Pages/Accounts/` on CommunityToolkit commands; build green 0 warnings, 350/350 tests green before; not seen on screen. Files: Shell/*, Services/*, Pages/Accounts/*, ViewModels/MainViewModel.cs, Views/MainWindow.axaml(.cs), App.axaml(.cs). Tool note: PowerShell env-var syntax is blocked in `run_command`; use the `cmd` form from AGENTS.md.
- 2026-12-04 0.1: design tokens + component styles added (`Design/Tokens.axaml`, `Design/Styles.axaml`), wired in `App.axaml`; build green.
- 2026-12-04 docs: `AGENTS.md`, `feature-parity.md`, `roadmap.md`, `architecture.md`, `design-system.md` written by the previous agent (untracked in git until committed); this log file was missing and is created now.
