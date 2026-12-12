# GitDock

**GitHub, made easy - for small teams and beginners.**

GitDock is a desktop app that lets a group of people work on the same projects through GitHub
without having to learn Git first. Beginners get a few big, plainly worded actions ("Start a task",
"Send for review", "Get latest"). The safety rules live on GitHub itself (protected branches,
required approvals), so one person cannot break everyone else's work, even with plain `git`.

> **Status: early development.** The app is usable for exploring, but large parts have not yet been
> run against real GitHub accounts. See [Project status](#project-status) for an honest list.

## Why

Git and GitHub are powerful but confusing at the start. A school club, a student team or a small
company often ends up with broken branches, lost work and nobody sure what is safe to press.
GitDock aims to fix that with:

- **Plain language.** Every control has a tooltip; nothing is hidden behind an "Advanced mode".
- **Rules enforced on GitHub**, not only inside the app.
- **No server of our own.** Each person signs in with their own GitHub account. GitDock never stores
  or shares anyone's password or token.
- **Offline teamwork.** Teammates on the same network can send work to each other directly
  (as a `git bundle`), with the same approval rules applied.

## The team workflow

```
Start a task  ->  Send for review  ->  Review & approve  ->  staging  ->  testing  ->  main (production)
(own branch)      (pull request)       (review inbox)                     (automatic tests)
```

| Role      | Can do                                           |
|-----------|--------------------------------------------------|
| Intern    | Work on own branches, send work for review       |
| Developer | The above, plus review and approve others' work  |
| Lead      | The above, plus approve releases to `main`       |
| Admin     | Runs the club: people, roles, rules              |

On GitHub these roles map to organization teams (`club-interns`, `club-developers`, `club-leads`).

## What is in the repository

There are two code bases:

| Folder / file      | What it is |
|--------------------|------------|
| `GitDock.ps1`      | The original Windows PowerShell app (about 18 pages). It works as the behaviour reference; it only gets bug fixes. |
| `rewrite/`         | The rewrite in **C# / .NET 10 / Avalonia**: a UI-free core library (`GitDock.Core`), the desktop app (`GitDock.App`) and xUnit tests. It is designed to run on Windows and Linux. All new work goes here. |

## Requirements

- [Git](https://git-scm.com/) and the [GitHub CLI](https://cli.github.com/) (`gh` 2.48 or newer)
- PowerShell app: Windows with Windows PowerShell
- Rewrite: the [.NET 10 SDK](https://dotnet.microsoft.com/download)

## Try it

**PowerShell app (Windows)**

1. Double-click `Start GitDock.bat` (it launches `GitDock.ps1`).
2. Sign in on the *Accounts* page. GitDock offers to install Git and the GitHub CLI if they are missing.
3. Optional: run `Install GitDock.bat` to add a Start-menu entry (no administrator rights needed).

**Rewrite (Windows or Linux)**

```bash
dotnet build rewrite/GitDock.slnx
dotnet test  rewrite/GitDock.slnx
dotnet run --project rewrite/src/GitDock.App
```

## Project status

- The PowerShell app has all planned phases built (club setup, simple flow, review inbox, pipeline
  board, backups and activity log, offline LAN transfer, installer), but much of it has **not yet
  been tested against real GitHub**.
- The rewrite has a tested core and a desktop app with part of the pages ported so far (backups,
  activity, explore, gists, issues, settings). The full list is in
  [`rewrite/docs/feature-parity.md`](rewrite/docs/feature-parity.md).
- Known limits: branch protection on **private** repositories needs a paid GitHub plan; automatic
  backups run only while the app is open.

More detail: [roadmap](rewrite/docs/roadmap.md), [architecture](rewrite/docs/architecture.md),
[design system](rewrite/docs/design-system.md) and the full
[product notes and progress log](rewrite/docs/product-notes.md).

## Development

The project is developed with the help of AI coding assistants. The working rules they follow are in
[`AGENTS.md`](AGENTS.md), and every change is recorded in the progress log, so the history stays
traceable. Issues and suggestions are welcome.

## License

[MIT](LICENSE)
