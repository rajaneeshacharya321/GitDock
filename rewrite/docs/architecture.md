# Architecture and code rules

Applies to all new code in `rewrite/`. Keep it short; change it when it is wrong (log a `Rule change:`).

## Solution layout

```
rewrite/
  GitDock.slnx
  src/GitDock.Core/        no UI, no Avalonia. Git, gh, rules, flows, stores. Targets net10.0.
  src/GitDock.App/         Avalonia 12 app. Shell, pages, services that touch the screen.
  tests/GitDock.Core.Tests xUnit. Real git in temp repos; fakes for gh and GitHub.
  tests/GitDock.App.Tests  (add in Phase 0.7) Avalonia headless tests.
  docs/
```

Core never references App. App never contains business rules.

## Core rules

- **Tools go through `IToolRunner`** (`GitRunner`, `GhClient.CreateRunner`). Tests use `FakeToolRunner`
  or a `GitHubScript` fake; nothing in Core starts a process directly.
- **Every long operation takes a `CancellationToken`** and honours it (kill the process tree).
  Add the parameter when you touch a method that lacks it.
- **Every call that talks to GitHub or git has a timeout** (default 2 minutes, `GitRunner`).
- **Results, not exceptions, for expected outcomes** (conflict, nothing to send, refused). Exceptions
  (`GitException`) are for failures. Messages are plain words a beginner can read.
- **Confirmation callbacks.** Core flows that need a yes/no (secret file found, unsent changes travel)
  take a callback `Func<string, Task<bool>>`; the UI supplies the dialog, tests supply `true`/`false`.
- **Names the user types are validated in Core** (repo, branch, login, task title), same rules as the
  PowerShell handlers.
- **Logging** goes through `IActivityLog` (Core interface; App implements the file + UI list).
  Never log a token; the implementation redacts anything that looks like one.

## Platform seams (cross-platform rule)

Anything the PowerShell app did with `explorer.exe`, `cmd /c`, `robocopy`, `taskkill`, DPAPI,
the registry or backslash paths goes behind an interface in Core, with the Windows implementation in
`GitDock.App/Platform` (or Core when it has no UI):

| Interface | Purpose | Windows | Linux/macOS |
|---|---|---|---|
| `IShell` | open folder/file/URL, run a command in a terminal window | `explorer`, `cmd` | `xdg-open`, `open`, default terminal |
| `ISecretStore` | peer secrets, tokens we must keep | DPAPI | libsecret / keychain, or an encrypted file |
| `IPaths` | data folder, downloads, backups | `%LOCALAPPDATA%\GitDock` | `$XDG_DATA_HOME/gitdock` |
| `IFileMirror` | copy a tree (ZIP -> working copy) | managed copy | same |

Use `Path.Combine`, never string-built backslashes. CI fails the build if `explorer.exe`, `robocopy`,
`cmd /c` or `DataProtection` appear outside the `Platform` folders (add the grep step in Phase 0.6).

## App structure (MVVM, one folder per page)

```
GitDock.App/
  Shell/            ShellViewModel, MainWindow, PageRegistry, sidebar
  Design/           Tokens.axaml, Styles.axaml, icons
  Services/         DialogService, ToastService, ActivityLog, EnvironmentService
  Platform/         Windows/Linux implementations of the seams
  Pages/<PageName>/ <PageName>View.axaml, <PageName>ViewModel.cs
```

- **Page registry.** Each page registers `{ id, title, section, icon, needsProject, needsSignIn,
  factory }`. The sidebar is generated from the registry. Adding a page touches only its own folder
  plus one registration line. Pages are created on first open and call `OnShownAsync()`.
- **ViewModels** use CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`). Buttons bind to
  commands; **no click handlers in code-behind** (this removes the "button with no handler" bug class
  that `wiretest.ps1` had to catch). Code-behind is allowed only for things XAML cannot do, and each case
  gets a one-line comment.
- **Compiled bindings** stay on (`AvaloniaUseCompiledBindingsByDefault`); always set `x:DataType`.
- **Busy handling.** `ShellViewModel.RunJobAsync(title, job)` runs one job at a time, shows the busy bar,
  exposes Cancel, and routes errors to the log and a toast. Page commands call it; they do not manage
  busy flags themselves.
- **Prerequisites.** A command is disabled (with a tooltip saying why) rather than throwing when there
  is no project, no sign-in or the wrong role.
- **Lists** are tables (`DataGrid`) with real columns and coloured status, through one reusable list
  page pattern (table, toolbar, context menu, refresh, empty state) built with Repositories in Phase 4.
- **Dialogs** only through the dialog service (confirm, input, multi-field form, text viewer, pickers).

## Tests

- Core: xUnit, one test class per Core class. Port the PowerShell test scripts as the spec:
  `flowtest` (29 checks), `lantest*` (78), `updatetest` (12), `scopetest` (9).
- App: headless test that opens every registered page, checks every button has a command and a tooltip.
- A feature is `[x]` only with parity + tests + seen on screen (+ one real GitHub run for GitHub-facing
  items). See `AGENTS.md`.
- Command (run in `rewrite/`; see `AGENTS.md` for the environment variables):
  `dotnet test GitDock.slnx --no-restore --nologo -v q`.

## Dependencies

Allowed without asking: Avalonia 12.x packages, CommunityToolkit.Mvvm, Avalonia.Controls.DataGrid,
xUnit, Velopack (Phase 8). Anything else: log a `Decision:` line with the reason. Pin versions; pick
releases at least two weeks old.
