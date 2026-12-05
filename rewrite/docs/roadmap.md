# Roadmap

Order of work, slices, exit criteria, decisions and risks. Per-feature status lives in
`feature-parity.md`; the running state lives in `progress-log.md` ("Now").

## Principles (why this order)

1. **Foundation before pages.** The rewrite today is one 600-line `MainViewModel` plus click
   handlers in code-behind. Twelve more pages on that would not be maintainable, and the UI looks
   worse than the original. Phase 0 fixes shell, design and shared services once.
2. **Vertical slices.** A slice ends with Core + tests + a wired page, never with "half a page".
3. **Team workflow before solo tools.** The club needs Simple flow, Review inbox, Pipeline and Club
   setup first (Phase 1). Commit & Build is for the owner's small apps and can follow.
4. **Reality gate after Phase 1.** The PowerShell app and most of the Core never ran against real
   GitHub. Before building much more on fakes, a person walks Phase 1 once on the throwaway org and the
   real `gh` answers become test fixtures (see `RealGitHubFixturesTests.cs`).
5. **PowerShell is the spec, not the design.** Port behaviour and wording, not layout.

## Phases

| Phase | Goal | Size | Exit criteria |
|---|---|---|---|
| 0 | Foundation: design system, modular shell, shared services, project store, tools + sign-in | M-L | The six current pages run on the new shell, re-skinned, behave as before; UI test: every page opens, every button is bound and has a tooltip |
| 1 | Finish the six team pages (Simple flow, Review inbox, Pipeline, Club setup, Accounts, People) | M | Every `FLOW/INBOX/PIPE/CLUB/ACC` P0 row is `[u]`; then the reality gate above |
| 2 | History & Branches (small, mostly `GitActions`) | M | `HIST-*` `[u]` |
| 3 | Commit & Build | L | `BUILD-*` `[u]`, one real APK build on the owner's machine |
| 4 | GitHub tools: Repositories first (builds the reusable list page), then Actions, Releases, Issues & PRs, Gists, Repo settings, Explore | L | `REPO..EXP` `[u]` |
| 5 | Safety net: Activity, Backups (on demand -> all -> scheduled) | S-M | `LOG/BAK` `[u]` |
| 6 | Work files + LAN transfer | L | Spec page first; the 78 `lantest*` checks ported as loopback tests; one real two-PC run |
| 7 | Migrate account | L | `MIG-*` `[u]`; scripted GitHub fake for tests |
| 8 | Ship: help/first-run, Velopack auto-update + installer, docs, retire PowerShell | M | `SHIP-*` `[x]` |

Phases 2-5 may be reordered by the user. 0 and 1 come first.

The previous plan had Commit & Build as Phase 2 and History after it. Changed on 2026-12-05: History is
cheap (Core already has most git calls) and helps the beginners the club is made of; Commit & Build is
large and serves the owner alone.

## Phase 0 slices (take them in this order)

- **0.1 Design tokens + styles.** One resource file. Palette from the original: bg `#11151D`, panel
  `#1B212D`, input `#242B3A`, accent `#4285F4`, ok `#58CC82`, warn `#F0BE50`, error `#F06060`, plus a
  light variant. Styles: Card, primary/secondary/danger button, nav item (accent fill when active, icon),
  badge, toast, empty state, busy bar. Details in `design-system.md`.
- **0.2 Shell + page registry.** `ShellViewModel` (nav, current project, account chip, tools line,
  busy/cancel, log). Sidebar generated from the registry. Move the six pages out of `MainViewModel`
  one at a time (smallest first: Accounts, Pipeline, Review inbox, Club/People, Simple flow). Buttons
  become commands (CommunityToolkit.Mvvm); code-behind click handlers go away.
- **0.3 Shared services.** Dialog service, `ActivityLog` (file, trim, redaction, Copy), toasts,
  cancellation tokens through `IToolRunner` and long Core operations.
- **0.4 ProjectStore + project bar.** Same fields as the old settings.json; import once; picker, Add
  folder, Add ZIP, Remove, per-project account.
- **0.5 Environment.** Detect git/gh/adb/keytool; install tools (winget on Windows, links elsewhere);
  sign in and grant permissions; account chip; tools line; recheck on focus; empty states.
- **0.6 Platform seams.** Interfaces `IShell` (open in file manager, run a command in a terminal),
  `ISecretStore`, `IPaths`. Windows implementations first; Linux stubs that work.
- **0.7 UI test.** Avalonia headless test: every registered page opens; every button is bound to a
  command and has a tooltip.

Done when: the six current pages sit on the new shell, re-skinned, and behave as before.

## Decisions (defaults; change by logging a `Rule change:` or `Decision:` line)

- Keep the original dark palette and add a light theme.
- CommunityToolkit.Mvvm for view-models/commands. Real tables with the `Avalonia.Controls.DataGrid`
  package (separate from the Fluent theme; check the version that matches Avalonia 12 on nuget before adding).
- `gh` stays behind `IToolRunner` / `GhClient`; Octokit + device login can replace it later (P2).
- No new Windows-only code without a seam (see `architecture.md`).
- The PowerShell app gets bug fixes only.
- Product name: GitDock until the user decides otherwise; the name lives in `ProductInfo`.
- License MIT (the `LICENSE` file is still missing; needs the copyright holder name from the user).
- Update repo for the PowerShell `$UpdateRepo` stays empty; Velopack in Phase 8 replaces it.

## Real-world facts (do not rediscover)

- **Throwaway org:** `GitDock-Team-Manager`, project `club-demo-public`. Only it may be used for manual
  trials that change GitHub (and only when the user is present and said so).
- **Accounts on the owner's PC:** `rajaneeshacharya321` (usually active) and `Rajaneesh-Acharya`
  (org owner; the only one that can hold `admin:org` for team calls). Switch with
  `gh auth switch --user <name>`; switch back afterwards.
- Neither account had `admin:org` on 2026-12-02; *Grant team permission* needs the browser signed in to
  the same account.
- Protection rules on private repositories need a paid GitHub plan; the demo project is public.
- `club-demo-public` state on 2026-12-04: no `staging` branch, no release, no workflow runs, one open PR
  (#1, branch `task-pr-flow-test`).
- `gh` 2.48+ is needed for `--paginate --slurp`; 2.40+ for several accounts.
- Tool-environment quirks (shell is `cmd`): set `APPDATA`, `LOCALAPPDATA`, `ProgramData` in the same
  command as `dotnet`; use forward slashes; in `run_command` a quoted URL with `?` is passed with its
  quotes (write it unquoted, escape `&` as `^&`); quoted values with spaces get split.
- Avalonia 12 API differs from 11. NuGet restore of new packages may only work in the user's terminal.

## Risks

| Risk | Mitigation |
|---|---|
| Core code tested only against fakes | Reality gate after Phase 1; save real answers as fixtures |
| Rewrite never reaches parity ("second system") | `feature-parity.md` is the finish line; no P2 work before P0 is done |
| Real GitHub changes by an agent | Hard rule in `AGENTS.md`; fakes in tests |
| UI cannot be seen by an agent | Headless UI tests; ask the user for a screenshot after each page; keep `[u]` until seen |
| `main`/Lead-only approvals not enforceable with CODEOWNERS on free plans | `README` known limit; Promote is role-gated inside the app |
| Linux claim untested | CI runs Windows + Ubuntu on every push; platform seams |
| Windows-only APIs creep in (explorer, robocopy, DPAPI) | Seams + a grep check in CI (see `architecture.md`) |
