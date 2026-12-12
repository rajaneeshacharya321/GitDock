# AGENTS.md - how to work on GitDock

Read this file first. It is short on purpose; everything else is linked and read only when needed.

## The project in 30 seconds

GitDock is a desktop app, "GitHub, made easy - for small teams and beginners". There are two code bases:

- **PowerShell app**: `GitDock.ps1` (+ `*.bat`, `install.ps1`, `*test*.ps1`). It works and has 18 pages. **Frozen: bug fixes only.** It is the behaviour spec for the rewrite.
- **Rewrite**: `rewrite/` (C#, .NET 10, Avalonia 12). `GitDock.Core` has no UI code. **All new work goes here.** Goal: every PowerShell feature, then better.

Today the rewrite has 6 of the 18 pages. What is left, item by item: `rewrite/docs/feature-parity.md`.

## Docs map (open only what you need)

| You need | Open |
|---|---|
| Where we are, what is next, API and page recipe, commands | `rewrite/docs/HANDOFF.md` (read first) |
| Blockers, history | `rewrite/docs/progress-log.md` (only if the handoff is not enough) |
| Every feature: status, PowerShell source lines, upgrades | `rewrite/docs/feature-parity.md` (search by ID, e.g. `FLOW-04`) |
| Order of work, slices, exit criteria, decisions, risks, real-world facts | `rewrite/docs/roadmap.md` |
| Code structure and rules for new code | `rewrite/docs/architecture.md` |
| Look, layout, wording, UX rules | `rewrite/docs/design-system.md` |
| Specs of ported areas | `rewrite/docs/pipeline.md`, `task-cycle.md`, `roles-and-rules.md` |
| Product goals, non-goals, user docs | `rewrite/docs/product-notes.md` (the public `README.md` is a short overview) |

## Start of a session

1. Read this file and `rewrite/docs/HANDOFF.md`. Nothing else yet.
2. If the handoff says `needs-run`, build and test first and fix what is red before anything new.
3. Take the slice named under "Next" in the handoff (otherwise the first open slice of the current phase in `roadmap.md`).
4. Open `feature-parity.md` only at the IDs of that slice, and read the PowerShell source lines it points to (`ps:NNNN` = line in `GitDock.ps1`).
5. Uncommitted changes you did not make: look at `git diff` first. Never discard someone else's work; note it in the log.
6. Save usage: never list a whole folder tree (`bin/` and `obj/` are huge). Search by name or text, and read only the lines you need.

## The loop (one slice at a time)

1. **Slice** = the smallest piece that ends in a consistent tree (Core + tests, or one page wired). If it will not fit in one go, split it.
2. **Core first.** Logic lives in `GitDock.Core` with xUnit tests (real git in a temp repo; fakes for `gh`). The UI only wires and shows. When a PowerShell test script covers the area, port its cases.
3. **UI** follows `design-system.md` and `architecture.md`. No logic in code-behind; buttons are commands from the action registry.
4. **Verify** with the highest rung you have:
   1. A shell is available: `dotnet build` and `dotnet test` on `rewrite/GitDock.slnx`. Zero warnings.
   2. No shell: run the editor diagnostics tool (e.g. `get_diagnostics`, errors only) on every C#/AXAML file you touched, then re-read your diff. Write `needs-run` under "State" in `HANDOFF.md`.
   Never write "tests pass" unless you ran them.
5. **Record** (always, 2 minutes): set the item's status in `feature-parity.md` and add ONE line to the log. Long reasoning goes in a commit message or a spec page, not in the log.
6. **Commit** if you can run git: one commit per slice on the current branch, message `<ID>: <what>`. Otherwise list the changed files in the log line so the user can commit.
7. **Hand off** after every commit, not at the end (the usage limit stops a session without warning): rewrite "State" and "Next" in `HANDOFF.md`, and add any pattern you had to read several files to learn. Commit it.
8. **Next slice** in the same turn (see Autonomy).

## Status ladder (used in feature-parity.md)

- `[ ]` nothing yet
- `[c]` Core + tests done, UI not wired
- `[u]` UI wired and builds, not yet seen on screen / not yet run against real GitHub
- `[x]` done: parity + tests + seen on screen (+ one real GitHub run for GitHub-facing items)

Put what is missing in a `Gap:` note. Priorities: **P0** parity (must) - **P1** upgrade to build together with the port - **P2** after parity.

## Autonomy (the user's standing instruction)

Do not ask whether to continue and do not offer menus. After a slice, update the docs and start the next one in the same turn. When a choice is open, take the default these docs name (or the safest sensible one) and log it in one line. Stop only for:

- a real blocker the user must solve (sign in to GitHub, a real-GitHub *write* test, a product decision with no default in these docs) - say exactly what is needed; or
- the usage limit.

You may change these docs, including this file, when you find something wrong or slower than needed. Fix it in the same slice and add a `Rule change:` line to the log.

## Hard rules

- **Real-world side effects need the user at the screen.** Never run anything that changes real GitHub state (apply rules, invite/remove people, promote, undo release, delete, transfer, migrate, publish a release) unless the user said so in this session. Tests use fakes. Manual trials only on the throwaway org named in `roadmap.md`. Read-only calls are fine.
- **Secrets.** Tokens never go in command-line arguments, logs, test fixtures or docs. Use environment variables or the platform secret store; redact in `ActivityLog`.
- **Cross-platform.** The app must run on Linux. No new `explorer.exe`, `cmd /c`, `robocopy`, DPAPI, registry or backslash paths outside the `Platform` seam.
- **Safe changes.** Destructive operations follow the danger levels in `design-system.md`. Validate every name the user types (the rules are in the PowerShell handlers).
- **Beginners first.** Plain words in the UI (glossary in `design-system.md`), a tooltip on every control, no hidden "advanced mode".
- **Scope.** Parity (P0) before upgrades (P2). Do not build anything listed under "What GitDock should NOT become" in `rewrite/docs/product-notes.md`.
- **Edits.** Prefer direct edit tools over scripts that embed backtick or quote escapes (they corrupted past log entries). New files: UTF-8, LF, no BOM. Do not rewrite a big file to change a few lines.
- **Honesty.** If you could not verify something, say so in the log and use `[u]`, not `[x]`.

## Environment notes

- Tool access differs per session: some sessions have a shell, some only file read/write, search, git status/diff and diagnostics. Decide your verification rung before you start.
- Restricted shells may lack `APPDATA`, `LOCALAPPDATA` and `ProgramData`; NuGet then fails with "Value cannot be null (path1)". Set all three in the same command, then run `dotnet test --no-restore --nologo -v q` (after the user restored once). Do not run `clean` or `-t:Rebuild` without them.
- Avalonia 12's API differs from 11. Check the Avalonia 12 docs before writing UI code.
- GitHub CLI (`gh`) 2.48 or newer is needed (`--paginate --slurp`); 2.40 or newer for several accounts.
- The folder is a git repository (branch `main`). CI: `.github/workflows/ci.yml` (Windows + Ubuntu).
- The connector's "shared project context", if there is one, must only say: `Read AGENTS.md in the repository root and follow it.` Do not keep state there; the repo is the single source of truth.
