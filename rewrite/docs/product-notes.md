
# GitDock

**GitHub, made easy - for small teams and beginners.**

> Note (2026-12-12): this file used to be the repository's `README.md`. It is now the long product notes: goals, roadmap, rules for AI assistants and the progress log. The short public overview is in the root `README.md`.

GitDock is a desktop app that helps a group of people work on the same projects through GitHub
without needing to know Git. Beginners get a few big, plainly worded actions. Guardrails on
GitHub itself stop one person from breaking everyone else's work.

> Status: early development. Currently a Windows PowerShell app; a full rewrite is planned (see
> [Rewrite plan](#rewrite-plan)).

---

## Goals

1. **Easy for beginners.** Plain-language labels, tooltips on everything, no hidden "Advanced mode".
   All options stay visible; we teach the words instead of hiding them.
2. **Safe for teams.** Rules are enforced on GitHub (protected branches, required approvals), not
   only inside the app, so they cannot be bypassed with plain git.
3. **No server of our own.** GitHub is the shared home. Each person runs GitDock with their own
   GitHub account. GitDock never stores or shares anyone's password or token.
4. **Works offline on the same network.** Teammates can send work to each other directly over a LAN,
   with the same approval rules applied.
5. **Professional.** Installer, auto-update, resizable/fullscreen layout, consistent look,
   good docs.

## The team workflow

```
Intern / Junior            Developer / Lead            Lead / Admin
 Start a task   ──►  Send for review  ──►  Review & approve  ──►  staging  ──►  testing  ──►  Promote to main (production)
 (own branch)        (pull request)        (inbox)                         (automatic tests)
```

| Role      | Can do                                             |
|-----------|----------------------------------------------------|
| Intern    | Work on own branches, send work for review         |
| Developer | The above, plus review and approve others' work    |
| Lead      | The above, plus approve releases to main           |
| Admin     | Runs the club: people, roles, rules                |

On GitHub these map to organization teams `club-interns`, `club-developers`, `club-leads`
(Admins are organization owners and are also placed in `club-leads`).

## Where we are now

### Done

- **Commit & Build, History & Branches, Repositories, Actions, Releases, Issues & PRs, Gists,
  Repo settings, Explore, Accounts** - the original everyday GitHub tools.
- **Migrate account** - copy repositories, history, releases, issues, etc. from one GitHub account
  to another. Fixed so "already exists" is decided by asking GitHub who owns the repository on the
  new account, and every repository is verified after creation (links are shown in the log).
- **Club setup (Phase 1)** - first version built, *not yet tested in the real app*:
  - pick a GitHub organization and a project
  - create a club project (with a `staging` branch)
  - invite people by username or email, change roles, remove people / cancel invitations
  - apply safety rules: required approvals on `staging` and `main`, no force-push or branch
    deletion, approvals only from Developers/Leads, optional "applies to admins too"
  - check which rules are currently on
  - needs one extra GitHub permission (`admin:org`), requested with a "Grant team permission" button
- **Simple flow (Phase 2)** - new *Simple flow* page (first entry under WORK), *built, not yet
  tested in the real app*. Three big actions in plain words, plus a status card and a list of your
  open requests:
  - **Start a task** - fetches from GitHub and creates your own branch `task/<your-words>` from
    `staging` (or the default branch when the project has no `staging`). Unsent changes come along.
  - **Send for review** - saves your changes (with the secret/size checks of Commit & Build), pushes
    the task branch and opens a pull request into `staging`. If the task already has an open request
    it is updated instead of duplicated. Refuses to run on `main` / `staging` / the default branch.
  - **Get latest** - fetches and brings in the newest shared work: on a task it merges the latest
    `staging` into it (cancelled cleanly on a conflict); on the shared branch it only fast-forwards.
    Unsent changes are set aside and put back (`--autostash`).
  - **Back to the shared version** - switches back to `staging` once your work is sent.
  - It never pushes to `main`/`staging`; the approval step relies on the Phase 1 rules on GitHub.
- **Review inbox, part A (Phase 3)** - new *Review inbox* page (under TEAM), *built, not yet tested in the real app*: list of open requests (asked of me, or everyone else's), *Read the changes* in a window, *Open on GitHub*. Part B adds *Approve*, *Request changes* and *Comment* buttons (run with `gh pr review` / `gh pr comment`; GitHub decides whether an approval counts, e.g. not your own).
- **Pipeline board, part A (Phase 4)** - new *Pipeline* page (under TEAM), *built, not yet tested in the real app*, read-only: five cards Working, In review, Staging, Testing (newest test run), Production (newest release or change). *Promote* (Leads only; opens a staging -> main release request, merges nothing) and *Undo release* (Leads only; opens a revert request for the newest release, never a force-push) are built.

### Known limits

- Protection rules on **private** repositories need a paid GitHub plan (free for public repositories).
  Check GitHub's current plans before relying on private repos.
- `main` approvals currently accept Developers *and* Leads. Lead-only approval needs GitHub's
  required-reviewers feature (to be verified); until then the Promote button will be limited to
  Leads inside the app.
- The window is a fixed size.
- Automatic backups only run while GitDock is open and you are signed in. A backup that also runs when the app is closed (a background service) belongs in the rewrite.
- Everything lives in one large PowerShell script.

## Roadmap

| Phase | What | Status |
|-------|------|--------|
| 1 | Club setup: organization, people, roles, safety rules | Built, needs real-world testing |
| 2 | **Simple flow:** *Start a task*, *Send for review*, *Get latest* (plain-language wrappers for branch / pull request / pull) | Built, needs real-world testing |
| 3 | **Review inbox:** requests waiting for me, readable changes, approve / request changes / comment | Built (list, read changes, approve, request changes, comment), needs real-world testing |
| 4 | **Pipeline board:** Working, In review, Staging, Testing, Production; test status; **Promote** (role-gated); **Undo release** (revert) | Part A (read-only board), Promote and Undo release built, need testing |
| 5 | **Safety net:** scheduled backups (mirror copies), activity log | Built, needs real-world testing: every log line is saved to `activity.log` (*Activity* page); the *Backups* page makes mirror copies on demand and automatically on a timer while GitDock is open |
| 6 | **Offline LAN transfer** (see below) | Parts A-B built (save a task as a `git bundle` work file; received work shows in the *Review inbox* and is sent to GitHub as a normal review request); parts C1-C3 (pairing code, pairing exchange over TCP, and the *LAN transfer* page to pair PCs) built; the file transfer engine (E1) built; E2a built (*Accept work from paired PCs* switch on the LAN transfer page); E2b built (*Send to a paired PC (no internet)* button on the Simple flow page); part F built (UDP discovery: a paired PC is found by its name, so nobody has to type an address; core tested on loopback by `lantest-disc.ps1`); testing between two real PCs next |
| 7 | **Polish:** installer, auto-update, first-run tutorial, docs | In progress: PC picker for *Send to a paired PC*, first-run welcome, Help button and page guide built; installer built (`install.ps1`, not yet run on a clean PC); update check built (Help window; needs `$UpdateRepo` set), silent auto-update left for the rewrite |
| later | **Group chat** about a project, a push or an update (see below) | Idea |
| later | Resizable / fullscreen, roomier layout | Planned (done properly in the rewrite) |

### Revised plan (2026-12-04)

State today: the PowerShell app has Phases 1-7 built but has never run against real GitHub. The rewrite has a verified Core (296 tests pass) and an Avalonia app with one window. Order of work from here:

1. **Make the work safe.** This folder is not a git repository, so nothing has history or a backup. Run `git init`, add a `.gitignore` (`bin/`, `obj/`, `*.zip`), commit, and push to a private GitHub repository. Add the `LICENSE` file (MIT is decided; the file is missing). Then fill in `$UpdateRepo` in `GitDock.ps1`.
2. **CI instead of paste-the-result.** A GitHub Actions workflow runs `dotnet test` on `windows-latest` and `ubuntu-latest`; the Linux run also proves the "must run on Linux" goal. Until it exists, agents run the tests themselves (command in the 2026-12-04 log entry).
3. **First real run (needs the user).** `gh auth login`, make a throwaway organization and project, and walk Phases 1-4 once. Save the real `gh` answers as test fixtures so the fakes in the tests match reality (Club setup and Pipeline are the least proven).
4. **Grow the Avalonia app** on the verified Core: sidebar pages (Simple flow, Review inbox, Pipeline, Club setup, Accounts), remember the last folder, a confirmation before *Approve*, then *Read the changes*, *Comment* and *Promote*.
5. **Port what is left:** Undo release, activity log, backups, work files (`git bundle`), then LAN pairing / discovery / transfer (spec page first).
6. **Ship:** installer and auto-update (Velopack), the final name decision, and a smaller README (rules to `AGENTS.md`, progress log to `docs/progress-log.md`).

The PowerShell app gets bug fixes only; new features go to the rewrite.

### Offline LAN transfer (phase 6)

1. *Send for review* with no internet: GitDock finds the reviewer's PC on the local network and sends
   the work as a single **git bundle** file.
2. The two PCs **pair with a short code**, so strangers on the network cannot send things.
3. The bundle lands in the reviewer's **inbox**, not in the project. It only enters `staging` after
   approval - the same rule as everywhere else.
4. When anyone with internet next syncs, it goes up to GitHub, which stays the source of truth.

Different networks: no special system - GitHub is the relay (pull request, approval). Direct
peer-to-peer over the internet is intentionally avoided (routers/firewalls make it unreliable and
it adds security risk).

### Group chat (later)

A simple team chat where people can pick a project, a push or an update and discuss it. To be
designed after networking and team features work. Open question: build our own small relay vs. use
GitHub Discussions / comments.

## Rewrite plan

The PowerShell script (about 3,500 lines in a single file) is fine for proving the ideas, but a
professional app needs more: background sync, LAN discovery, a resizable modern UI, an installer
and auto-update, automated tests.

**Stack (decided 2026-12-02; work lives in `rewrite/`):**

- **Language / runtime:** C# on .NET 10 (LTS, supported to Nov 2028; .NET 8 is out of support since 2026-11-10)
- **UI:** Avalonia (modern, resizable, runs on Windows, Linux and macOS) - alternative: WPF
  (Windows only, very well documented)
- **Structure:** a UI-free *core library* (GitHub, git, roles, rules, LAN transfer) plus the app on
  top, so logic can be unit-tested
- **GitHub access:** start by calling `git` and `gh` like today; later replace `gh` with the GitHub
  API (Octokit) and GitHub's device-login so users do not need to install extra tools
- **LAN transfer:** UDP broadcast for discovery, TCP for transfer, pairing code for trust,
  `git bundle` as the payload
- **Packaging:** installer plus auto-update (for example Velopack)
- **Quality:** automated tests for the rules/roles logic, CI on GitHub Actions, signed releases later

**When to rewrite:** keep improving the PowerShell version through phases 2-4 so the club has
something usable soon and the real workflow is proven. Decide on the rewrite before phase 5/6
(background backups and LAN transfer are the parts PowerShell is worst at). Each feature is
written down here first so the rewrite is a port of a known-good design, not a guess.

**Decided:** Avalonia (Windows first, must also run on Linux); keep the name GitDock for now (other projects use it, so decide again before any public release); MIT license. **Still open:** whether to support macOS.

## What GitDock should NOT become

- A server, database or login system of its own
- A way to push straight to `main` / `staging`, or to force-push them
- A code editor (people already have VS Code)
- A full task tracker or video chat (GitHub Issues covers tracking)
- Live co-editing of the same file (Git is built around branches and merging)
- Auto-merging without a human approval
- Enterprise extras (SSO, billing)

## Working rules for AI assistants (read this first)

Several Claude sessions and accounts may work on this project one after another. Any session can be
cut off by a usage limit without warning, and the next one will not have the earlier chat. These
rules keep the work recoverable.

**Starting a session**

1. Read this README and the connector's shared project context, then check the **Progress log**
   below for the last entry. Continue from there; do not start something new.

**Making changes**

2. **Small changes only.** One small, self-contained change at a time. Never begin a large edit
   that cannot be finished in one go.
3. **Prepare in the chat first, then touch the file.** Work out the full change in the chat
   (buffer it), then edit the file in one quick step: remove the few old lines and paste the new
   lines. Do not build a change up piece by piece inside the file.
4. **Update this README immediately after every change.** Add an entry to the Progress log
   (what changed, in which file, what is next) before doing anything else.
5. **Never leave a file half-edited or broken.** Each edit must leave the script runnable.

**Keep going until the limit**

6. **Do not stop early.** Do not guess whether the limit is near and do not pause "to be safe". Work
   in a loop of small chunks until the limit really cuts you off:
   1. Prepare one small change in your own buffer (the chat).
   2. When it is ready, apply it to the file in one quick step (remove the few old lines, paste the
      new lines) and check that the file still parses.
   3. Update this README straight away (Progress log, plus Done / Roadmap if they changed).
   4. Start the next small chunk.

   If the limit cuts you off while a chunk is still only in your buffer and was not pasted, that is
   fine: the file is untouched and still works. The next agent reads this README and the project
   context, sees the last logged entry, and redoes that chunk. Never paste unfinished code into the
   file, and never leave half-done work in the file.
**Do not ask for permission to continue** (the user's standing instruction)

   Never ask the user whether to continue, and do not stop to offer a menu of options. The next step is
   whatever the Progress log and the Roadmap say. When a design choice is open, pick the default this
   README names (or the safest sensible one), write the decision into the Progress log and keep going.
   Stop only for a real blocker that cannot be solved without the user (for example, signing in to
   GitHub), and then say exactly what is needed. Keep working until the usage limit really cuts you off.
**Never end your turn after a chunk** (the user's standing instruction, repeated)

   Finishing a chunk is not a stopping point. Do not write a summary of what you did and then wait for the
   user to say "continue". Right after the README and project context are updated, start the next chunk in
   the same turn, and keep chaining chunks one after another. A reply that ends with "next is X" instead of
   doing X is a mistake. Only two things end the work: the usage limit really cutting you off, or a real
   blocker the user must solve (say exactly what is needed). Status text may be short and goes between
   chunks, never in place of them.

**Handoff**

7. Also save the active task, its status and the to-do list in the connector's shared project
   context, so the next session can pick up with one line from the user, such as: "Read the README
   and project context and continue."

### Progress log

Newest entry first. Each entry: date, what changed, file(s), what is next.

- 2026-12-04 - **Account switching on the Accounts page; dotnet test 350/350.** Core: `GhScopes.Accounts`, `GhClient.ListAccounts` / `SwitchAccount` (`gh auth switch`), 6 tests in `GhAccountsTests.cs`. App: *Show accounts* and *Use this account* (asks first; also changes the account gh uses in the terminal); after a switch the old role and loaded lists are cleared and the sign-in is checked again. Builds; not seen on screen, and no real switch was run. **Next:** try it at the screen, then the real-GitHub checks (people, rules, role-based Approve, Promote and Undo release), then review the `admin:org` warning in `GhScopes`.
- 2026-12-04 - **People page in the Avalonia app; Core `ListPeople` / `RemovePerson`; dotnet test 344/344.** New in Core (`ClubClient.cs`): `ListPeople(org)` (members, owners, the three club teams and pending invitations; about five calls; highest role first, then people without a club role, then pending invitations), `RemovePerson(org, login)` (`DELETE orgs/{org}/memberships/{login}`; also cancels an invitation), `IsValidLogin` and a login check in `SetRole` / `RemovePerson` (refused before any call), and the `ClubPerson` record with plain-words `RoleText`. 24 new tests in `ClubPeopleTests.cs`. App: sidebar entry *People* (page 5, `IsPeoplePage`, `ShowPage` now accepts 0-5) with *Show the people*, a user-name box, a role drop-down, *Invite / set role* and *Remove* (both ask first; admins only through `CanManage`; you cannot remove yourself or lower your own role there). New `ViewModels/PersonItem.cs`. App builds with 0 warnings, not seen on screen; no real invite, role change or removal was run (they change the real organization). **Next:** commit and push; run *Check the current rules* and *Show the people* as Rajaneesh-Acharya (person at the screen) and save the real answers as fixtures; add Rajaneesh-Acharya to club-developers and test role-based Approve in the app.

- 2026-12-04 - **Avalonia app: Club setup page; dotnet test 320/320.** New sidebar entry *Club setup* (TEAM, after Pipeline; page number 4, `IsClubPage`, `ShowPage` now accepts 0-4). Five tick boxes (main needs 1 approval, staging needs 1 approval, no force-push / delete, only Developers and Leads approve, applies to admins too; the first four start ticked) and two buttons: *Check the current rules* (`MainViewModel.CheckRulesAsync`, read-only, Core `ClubClient.CheckRules`) and *Apply the safety rules* (`ApplyRulesAsync`, Core `ClubClient.ApplyRules`; asks first, needs the signed-in check; GitHub refusals are shown in plain words through `ClubRules.Explain`). The report is a list of lines marked ✓ / ✗ / – (`ViewModels/RuleLineItem.cs`). Not in the app yet: creating a club project, inviting people and changing roles (Core has `SetRole`; invitations are not ported). App builds with 0 warnings, not seen on screen; *Apply* was NOT run (it changes real GitHub settings). **Real read-only look at club-demo-public (raw `gh api`):** `main` protection requires 1 approval; `.github/CODEOWNERS` on main answers 404 (not written); the team-access call for club-leads answers 404 and gh asks for the `admin:org` scope, which only Rajaneesh-Acharya has (the active account rajaneeshacharya321 does not). So *Check the current rules* run as the active account will show the team lines as not granted; switch accounts first (`gh auth switch --user Rajaneesh-Acharya`). **Next:** run *Check the current rules* in the app as Rajaneesh-Acharya (person at the screen), save the real answers as fixtures; then people and roles (invite, change role, remove).

- 2026-12-04 - **Undo release ported to Core and added to the Avalonia app; dotnet test 320/320.** New in Core: `GhClient.ListMergedPullRequests` (`gh pr list --head staging --base <default> --state merged --json number,title,url,id,mergedAt`, newest merge first), `GhClient.RevertPullRequest` (GraphQL `revertPullRequest` through `gh api --method POST graphql --input`; a refusal that GitHub sends as an `errors` list becomes an `InvalidOperationException` with GitHub's words), the pure `ParseMergedPullRequests` / `ParseRevertUrl`, and `Pipeline.UndoRelease(repo, login, confirm)` (same checks as Promote: club project, Lead; refuses when nothing was merged; reports an open "Undo <title>" request instead of a second one; opens "Undo <title>" with the body "Reverses release #N. Opened with GitDock by <login>."). 12 new tests in PipelineTests.cs (the pretend GitHub now also records request bodies sent with `--input`). App: `MainViewModel.UndoReleaseAsync` and an *Undo the newest release* button on the Pipeline page (enabled for Leads, asks first; the log reminds that staging still holds the undone changes). docs/pipeline.md updated: nothing of Phase 4 is left to port. App builds with 0 warnings, not seen on screen and the real revert was NOT run (it would open a real request on GitHub; the throwaway org has no merged release yet). **Next:** sidebar page for Club setup, or run Promote then Undo release once end to end on the throwaway org with a person watching.

- 2026-12-04 - **Real GitHub check of the calls behind the Pipeline board (read-only, raw `gh api`, not through GitDock's C# code).** On GitDock-Team-Manager/club-demo-public with rajaneeshacharya321: repo read gives default branch `main`; branches are `main` and `task-pr-flow-test` (the task has open PR #1, so Working 0, In review 1); `branches/staging` is 404 (no staging yet, so Staging shows "-" and the Club setup hint); `actions/runs?branch=...` gives total_count 0 (Testing: "No tests"); `releases/latest` is 404 (no release, so Production falls back to the newest commit on main, a380627). All of these match what `Pipeline.Read` expects (`TryApi` turns a 404 into null). **Tool note:** in run_command a quoted URL with `?` is passed with its quotes and GitHub answers 404; write the URL unquoted and escape `&` as `^&`. **Next:** run *Read the pipeline* in the app on this project (needs a person at the screen), save the real answers as fixtures, then Undo release.

- 2026-12-04 - **Avalonia app: Pipeline board; dotnet test 308/308.** The Pipeline page now has *Read the pipeline* (`MainViewModel.LoadPipelineAsync`, uses Core `Pipeline.Read`) and shows the five stages as cards (Working, In review, Staging, Testing, Production) with the big value coloured by tone; new `ViewModels/StageItem.cs`; notes that could not be read go to the log. *Promote* stays below the board. App builds with 0 warnings, not seen on screen and not yet run against real GitHub (`Pipeline.Read` has only been tested with fakes). **Next:** run the board once against the throwaway org (club-demo-public) and save the real answers as fixtures, then Undo release.

- 2026-12-04 - **Avalonia app: sidebar with four pages; dotnet test 308/308.** `MainWindow.axaml` now has a left sidebar (WORK: Simple flow; TEAM: Review inbox, Pipeline; ACCOUNTS: Accounts) and shows one page at a time (`IsVisible` bound to `MainViewModel.IsFlowPage / IsInboxPage / IsPipelinePage / IsAccountsPage`; `Page` and `ShowPage(int)` in MainViewModel.cs; four `Nav*Button` Click handlers in MainWindow.axaml.cs). The repository bar, status line, branch switcher and log stay on every page. Simple flow: task row, changed files, save row, *Send for review* (title + button). Review inbox: request list, *Read the changes*, note, Approve / Request changes / Comment. Pipeline: *Promote* only (the five-stage board is not in the app yet). Accounts: *Check sign-in*. The active sidebar button is bold (class `active`). App builds with 0 warnings; the layout was not seen on screen. **Next:** Pipeline board in the app (Core `Pipeline.Read` exists), then Undo release, Club setup page.

- 2026-12-04 - **Avalonia app: Promote button.** `MainViewModel.PromoteAsync(confirm)` runs the Core `Pipeline.Promote` (Leads only; checks organization project, Lead membership, staging exists and is ahead, no duplicate request) and logs opened / already open / cancelled; `CanPromote` enables the new *Promote staging to production* button for Leads and admins. The confirmation is the shared `ConfirmAsync` dialog (now with a configurable Yes text), called from the work thread through the UI dispatcher. App builds, 0 warnings; not seen on screen and not run against GitHub (staging of the throwaway club has no new changes, so it would refuse). **Next:** sidebar pages, Undo release.

- 2026-12-04 - **Avalonia app: Read the changes; dotnet test 308/308.** New `GhClient.GetPullRequestDiff(repo, number)` (`gh pr diff N -R repo --color never`; 2 tests); the same command was run for real against PR #1 of club-demo-public and returned the diff. `MainViewModel.ReadChangesAsync` / `DiffText` / `CanRead`; new *Read the changes* button opens a read-only monospace window with the diff (`ShowText` in MainWindow.axaml.cs). App builds, not seen on screen. **Next:** sidebar pages, Promote.

- 2026-12-04 - **Avalonia app: Comment button.** `MainViewModel.CommentAsync` (uses `GhClient.CommentOnPullRequest`; needs a signed-in person and a picked request, no club role; the note box is the comment text and is cleared after sending) and `CanComment`; new *Comment* button next to Approve / Request changes. App builds with 0 warnings, not seen on screen. **Next:** Read the changes (diff of the picked request), then sidebar pages, Promote.

- 2026-12-04 - **Real pull-request and review check on the throwaway org (raw `gh api`, not yet through GitDock's own code).** Rajaneesh-Acharya is already an org member (not on any club team). Done as rajaneeshacharya321: branch `task-pr-flow-test` + file `pr-flow-test.txt` on club-demo-public, PR #1 opened. Done as Rajaneesh-Acharya (via `gh auth switch`): a *Request changes* review (state CHANGES_REQUESTED) and then an *Approve* review (APPROVED) both worked; a different account approving works as expected. Active gh account was switched back to rajaneeshacharya321. **Tool note:** in run_command, quoted values with spaces are split (use hyphenated values), `--jq` must be unquoted, and `gh auth switch --user X` works. **Not yet run:** the same calls through `GhClient.CreatePullRequest / ApprovePullRequest / RequestChanges`, Promote, Undo release, CODEOWNERS write. **Next:** run those through the C# code (a small opt-in integration test or the Avalonia app), then sidebar pages.

- 2026-12-04 - **Avalonia app remembers the last folder; dotnet test 306/306.** New Core class `LastFolderStore` (rewrite/src/GitDock.Core/LastFolderStore.cs): reads and writes `lastFolder` in `%LOCALAPPDATA%\GitDock\app-settings.json`, keeps other keys, returns null when the file is missing, damaged or the folder is gone, never throws. `MainViewModel.Open` saves the folder after a successful open; new `OpenLast()` is called from `App.OnFrameworkInitializationCompleted`. New LastFolderStoreTests.cs (6 cases). App builds, not seen on screen. **Next:** sidebar pages in the Avalonia app (Simple flow, Review inbox, Pipeline, Club setup, Accounts).

- 2026-12-04 - **Avalonia app: confirmation before Approve.** `MainWindow.axaml.cs` now has a small `ConfirmAsync` Yes/No dialog (centered on the window, Cancel is the Esc button, "Yes, approve" is the Enter button); the Approve button names the selected review request in the question and only calls `vm.ApproveAsync()` after Yes. Request changes is unchanged (it already needs a note). `dotnet build src/GitDock.App` succeeds with 0 warnings; not seen on screen. **Next:** sidebar pages in the Avalonia app (Simple flow, Review inbox, Pipeline, Club setup, Accounts), then remember the last folder.

- 2026-12-04 - **Workspace check, plan revised, review buttons wired in the Avalonia app.** From the tool side: `dotnet test` in rewrite/ gives **296 of 296 passed** and Core, App and tests build with 0 warnings, so the "NOT built or run" notes in the entries below (ClubClient, ClubRules, GhClient, flow code) are settled. The log had no entries for the Avalonia app, which already exists in rewrite/src/GitDock.App: open a folder, branch switcher, changed-file checkboxes, Save all / Save checked, Send to GitHub, Start a task, Get latest, Check sign-in (with club role), Send for review, list review requests; the view model also has Approve and Request changes. **This session:** MainWindow.axaml showed the review-request list as raw record text and had no way to pick a request or approve it; the list now uses an item template (`PullRequestItem.Display`), is bound to `SelectedPullRequest`, and has a note box with *Approve* and *Request changes* buttons (MainWindow.axaml and MainWindow.axaml.cs; builds, not seen on screen). **Tool note, replaces "the tool environment cannot build .NET":** NuGet only fails there because APPDATA, LOCALAPPDATA and ProgramData are not set. Setting them in the same command works: `set APPDATA=C:/Users/alexis/AppData/Roaming&& set LOCALAPPDATA=C:/Users/alexis/AppData/Local&& set ProgramData=C:/ProgramData&& dotnet test --no-restore --nologo -v q`, run in rewrite/ (forward slashes, because backslashes get mangled). Do not run `-t:Rebuild` or `clean` without those variables: the clean step removes cached assets and the next build fails with "Value cannot be null (path1)" (it happened once this session; the command above repaired it). **Also found:** the folder is not a git repository; several 2026-12-02 entries contain control characters from backtick escapes in patch scripts (for example "ewrite/" for "rewrite/", "dmin:org" for "admin:org"); this README is about 80 KB; the shared project context was behind this log and has been refreshed. New plan: see *Revised plan (2026-12-04)* above. **Added:** `.gitignore` and `.github/workflows/ci.yml` (plan steps 1 and 2: `dotnet test` on Windows and Ubuntu; it only runs once the folder is pushed to GitHub, and the Linux run is untested, so the first run may show small portability fixes). **Next:** the rest of step 1: `git init`, first commit, the `LICENSE` file (needs the copyright holder's name from the user) and the private GitHub repository (needs `gh auth login`).

- 2026-12-04 - **Rewrite step 6 verified up to the generic GitHub calls (dotnet test: 204 of 204 passed); step 6 third piece written, NOT built or run: ClubClient.** New rewrite/src/GitDock.Core/ClubClient.cs (thin GitHub calls of Club setup on top of GhClient and ClubRules; ports of Ensure-ClubTeams, Grant-ClubTeams, Ensure-StagingBranch, Set-ClubFile, Set-ClubRole): `EnsureTeams(org)` (creates missing teams as closed teams, logs "Creating the team ...", returns the ids), `GrantTeams(org, repo)`, `EnsureStagingBranch(org, repo, defaultBranch)` (true when created; throws InvalidOperationException when the default branch has no commit), `SetFile(org, repo, branch, path, text, message)` (UTF-8 without byte order mark; false when the file already has exactly this text, GitHub's line-wrapped base64 is compared without whitespace; passes the old sha when replacing), `SetRole(org, login, role, repo?)` (admin = organization owner and also member of club-leads; leaves the other club teams, a failed removal is ignored). New tests rewrite/tests/GitDock.Core.Tests/ClubClientTests.cs (about 17 cases) with a `GitHubScript` fake (answers "METHOD address" from a table, 404 otherwise, records bodies). **Next:** the user runs dotnet test in rewrite/ and pastes the result; then `ApplyRules` / `CheckRules` in ClubClient (the Apply-ClubRules and Check-ClubRules flows, producing the report lines of ClubRules).

- 2026-12-04 - **Rewrite step 6 verified (dotnet test: 189 of 189 passed, ClubRules included); step 6 second piece written, NOT built or run: generic GitHub calls in GhClient.** rewrite/src/GitDock.Core/GhClient.cs: `Api(method, endpoint, jsonBody?)` (runs `gh api --method M endpoint --hostname github.com`, body travels as a temporary `--input` file that is always deleted; refusal throws GitException "GitHub call PUT ... failed: ..."), `TryApi` (null instead of an error, the Club-Try of the PowerShell app), `ApiList` (`--paginate --slurp`, pages flattened; needs a gh version with `--slurp`, 2.48 or newer), `TryApiList` (empty list on refusal, Club-TryList) and the pure `ParseList`. New tests rewrite/tests/GitDock.Core.Tests/GhApiTests.cs (about 17 cases with FakeToolRunner). **Next:** the user runs dotnet test in rewrite/ and pastes the result; then the Club-setup calls on top of these: ensure teams, grant teams to a project, staging branch, CODEOWNERS file, apply and check rules.

- 2026-12-04 - **Rewrite step 6, first piece: pure Club-setup rules in Core (NOT built or run yet).** New rewrite/src/GitDock.Core/ClubRules.cs (ports of the text and decision parts of Apply-ClubRules, Check-ClubRules and Club-Explain; no GitHub calls): `ClubRules.Teams` (club-interns push, club-developers push, club-leads maintain), `CodeOwners(org)` (only Developers and Leads), `ShouldProtect` (a branch with no rule chosen and no force-push blocking is left alone), `ProtectionBody` (JSON for GitHub's update-branch-protection call: 1 approval, stale approvals dropped, code-owner reviews optional, conversations must be resolved when reviews are on, force-push/deletion blocked together), `Explain` (paid-plan limit and not-an-owner messages in plain words; the plan message wins over a 403), `ParseProtection` (reads GitHub's answer; null = nothing to read) and `Describe` / `DescribeTeamAccess` / `DescribeCodeOwners` (the lines of the *current rules* report as Ok/Fail/Skip, wording identical to the PowerShell app). Records: ClubTeam, RuleLine, BranchProtection, ProtectionChoice. New tests rewrite/tests/GitDock.Core.Tests/ClubRulesTests.cs (about 35 cases). **Next:** the user runs dotnet test in rewrite/ and pastes the result; then the thin GitHub calls on top (generic `gh api` call with a JSON body, ensure teams, grant teams to a project, staging branch, CODEOWNERS file, apply / check rules), tested with FakeToolRunner.

- 2026-12-04 - **Club rules flow, status card and Send for review ported to Core; 258 of 258 pass** (the user ran dotnet test and got 235/235 before the last piece; 258/258 was run with --no-restore from the tool, which builds fine that way). New: `ClubClient.ApplyRules` / `CheckRules` + `ApplyOptions` (Club setup: roles, CODEOWNERS, staging, protection of main and staging, each step reported, a refused step does not stop the next; ClubRulesFlowTests.cs, 9 cases); `GitRepo.CompareWithBase` + `FlowStatus` / `SyncCount` (the Simple-flow status card, same texts as Refresh-Flow; FlowStatusTests.cs, 7 cases); `SendChecks` (100 MB and secret-file checks of Check-Staged) and `TaskFlow.SendForReview` (the full Send for review button: refusals, checks, save, ahead check, push, update the open request or open a new one; secrets confirmed through a callback; TaskFlowTests.cs, 23 cases). `GitActions.CommitAll` split into StageAll / StagedPaths / Unstage / CommitStaged. docs/task-cycle.md updated: nothing left in Core for the four actions. **Then the pipeline board (274 of 274 pass):** `Pipeline.Read` (the five stages Working / In review / Staging / Testing / Production with tones and notes, port of Refresh-Pipeline), `Pipeline.Promote` and `IsLead` (port of the Promote button and Pipe-IsLead); PipelineTests.cs, 16 cases; spec page docs/pipeline.md. Undo release is not ported yet (listed in docs/pipeline.md). The user said to improvise on the order as needed. **Tip:** in the tool environment `dotnet test --no-restore` works once the user has restored once. **Next:** the LAN pairing spec + Core, or start the Avalonia 12 GitDock.App (read the Avalonia 12 docs first; adding Avalonia packages needs a restore, which only works in the user's terminal).

- 2026-12-04 - **Rewrite steps 4 and 5 verified: dotnet test in rewrite/ gave 158 of 158 passed** (build clean, 51.5 s; git write operations, GhScopes, GhClient including the review calls). Nothing is half-done. **Next:** the gh calls for Club setup (teams, members, invitations, branch protection) in GhClient, ported from the Club-* functions of GitDock.ps1, one small piece at a time with FakeToolRunner tests.

- 2026-12-04 - **Rewrite step 5, second piece: review calls in GhClient (NOT built or run yet).** rewrite/src/GitDock.Core/GhClient.cs: new `ApprovePullRequest(repo, number)`, `RequestChanges(repo, number, note)` and `CommentOnPullRequest(repo, number, note)` (ports of the Phase 3 part B buttons: `gh pr review --approve`, `gh pr review --request-changes --body-file`, `gh pr comment --body-file`). The temporary-body-file code of `CreatePullRequest` moved into one private helper `RunWithBodyFile` (file written without a byte order mark and always deleted), now shared by all three; a blank note throws ArgumentException before gh is run (the screen checks it first, like the PowerShell version, which just returns). GitHub decides whether an approval counts; GitDock only reports its refusal as a GitException ("Approving failed: ..."). Tests added to GhClientTests.cs (9 cases: exact arguments, note travels in a file and the file is deleted, refusal and failure messages, blank notes). **Next:** the user runs dotnet test in rewrite/ and pastes the result (covers steps 4 and 5, none of which has been run); then the gh calls for teams, members and branch protection (Club setup).

- 2026-12-04 - **Rewrite step 5 (gh wrapper): code written earlier but never logged, tests added now; NOT built or run yet.** A previous session had already written (without a log entry, probably cut off by the limit) rewrite/src/GitDock.Core/GhScopes.cs (port of Get-ScopesFor / Missing-Scopes / Club-HasScope: `For` picks the permission list of the right account out of the `gh auth status` text, `Missing`, `HasTeamScope`, `Split`), rewrite/src/GitDock.Core/GhClient.cs (GhAccount and PullRequestInfo records; `GhClient.GetAccount`, `ListPullRequests`, `FindOpenPullRequest`, `CreatePullRequest`, `ParsePullRequests`, `CreateRunner`: gh runs with prompts, colours and update notices switched off) and an `IToolRunner` interface in GitRunner.cs (GitRunner implements it, so gh code is tested with a fake and needs no sign-in). **This session:** (1) GhScopes.For now matches logins without regard to case (OrdinalIgnoreCase), like the PowerShell original and like GitHub; (2) new rewrite/tests/GitDock.Core.Tests/GhScopesTests.cs (about 30 cases: all nine scopetest.ps1 cases plus case-insensitive login, CRLF text, Split, Missing, HasTeamScope) and GhClientTests.cs (about 25 cases with a `FakeToolRunner`: GetAccount with two accounts / not signed in / no scopes line, pull request list arguments and parsing, CreatePullRequest body file made without a byte order mark and always deleted, errors become GitException). **Next:** the user runs dotnet test in rewrite/ and pastes the result (this also covers the still-unrun GitActionsTests.cs of step 4); then more gh calls (review, comment, teams, branch protection) one small piece at a time, then the specification pages for the LAN protocol and the pipeline board.

- 2026-12-04 - **Rewrite step 3 verified; step 4 (git write operations) written, NOT built or run yet.** The user ran dotnet test in rewrite/ after a one-line fix (GitTests.cs lacked `using Xunit;`): **72 of 72 passed** (git wrapper tests included). New: rewrite/src/GitDock.Core/GitActions.cs (Fetch, EnsureIdentity, StartTask, CommitAll, Push, SwitchTo, GetLatest; ports of Flow-Fetch / Flow-Identity / Start a task / Send for review / Get latest; GetLatest on a task merges origin/base with --autostash and cancels cleanly on a conflict, on a shared branch only fast-forwards; result enum GetLatestOutcome: UpToDate, Updated, Conflict, NothingToGet, Failed) and rewrite/tests/GitDock.Core.Tests/GitActionsTests.cs (about 21 cases using the temp repo, a bare repo as GitHub and a second clone as a colleague). Design decisions: task branches use --no-track (push -u links them later); the shared-branch refusal stays in TaskRules.IsSharedBranch, callers check it before Push; the secret/size checks of Send for review are not ported yet (they belong to a later Core piece). **Next:** the user runs dotnet test in rewrite/ and pastes the result; then the gh wrapper (pull requests, auth status with Get-ScopesFor logic).
- 2026-12-04 - **Rewrite step 3: git wrapper in Core written and verified (72/72 tests pass with step 4's predecessors; see entry above).** (PowerShell app untouched.) New in rewrite/src/GitDock.Core: GitRunner.cs (GitResult, GitException, GitRunner: runs git with an argument list, no window, GIT_TERMINAL_PROMPT=0, UTF-8, 2-minute default time limit, kills the process tree on timeout, never throws for a failing or missing git), StatusParser.cs (StatusEntry + StatusParser for git status --porcelain=v1 -z: renames, conflicts, untracked, staged/unstaged), GitRepo.cs (read-only questions: IsRepository, CurrentBranch, HasCommits, RefExists, HeadCommit, LocalBranches, RemoteBranches, RemoteHead, BaseBranch via TaskRules.ChooseBase, Status, ChangeCount, OriginUrl; ports of Flow-Ref / Flow-Base / Flow-Dirty). New in rewrite/tests/GitDock.Core.Tests: TempRepo.cs (throwaway repo + bare repo standing in for GitHub; ignores the user's git config via GIT_CONFIG_GLOBAL / GIT_CONFIG_NOSYSTEM) and GitTests.cs (about 45 cases: parser, runner, repo; real git, no network). **Not run:** the tool environment cannot build .NET. Not covered on purpose: the timeout path (needs a slow command). **Next:** the user runs dotnet test in rewrite/ and pastes the result; then write operations in Core (fetch, checkout -b, commit, merge --autostash, push) tested the same way, then the gh wrapper.

- 2026-12-02 - **Handoff: rewrite step 2 verified, work stopped at the usage limit.** The user ran dotnet test in ewrite/: **36 of 36 passed** (12 roles tests + 24 task-rule tests). Nothing is half-done; no file is in a broken state. **State of the rewrite:** ewrite/ holds GitDock.slnx, 
uget.config, src/GitDock.Core (Roles.cs, TaskRules.cs, ProductInfo.cs), 	ests/GitDock.Core.Tests (xUnit) and docs/ (oles-and-rules.md, 	ask-cycle.md). The PowerShell app (GitDock.ps1) is still the working app and is unchanged; GitDock-team.zip was built from it earlier. **How to work here:** the tool environment cannot restore or build .NET (NuGet fails: APPDATA and similar variables are missing), so write code and tests, then ask the user to run dotnet test in ewrite/ in a normal terminal and paste the result. Do not write Avalonia UI code before reading the Avalonia 12 docs (current stable 12.2.0; its API differs from 11). **Next steps, in order:** (1) git wrapper in Core: run git, parse status and branches, tested against a temporary local repository (model: lantest-onwork.ps1); (2) gh wrapper; (3) specification pages for the LAN pairing protocol and the pipeline board, each with Core code and tests; (4) Avalonia GitDock.App (window, sidebar, Accounts page first); (5) installer and auto-update. **Open items for the user:** delete the empty stray folder %ProgramData% in the GitDock folder (a failed NuGet run created it); decide the app name again before any public release (other projects use GitDock); the old $UpdateRepo in the PowerShell app is still empty.

- 2026-12-02 - **Rewrite step 2: task rules ported to Core.** The user ran dotnet test in ewrite/: **12 of 12 passed** (roles logic; the package versions were fine). New in ewrite/: src/GitDock.Core/TaskRules.cs (Slug, IsSharedBranch, ChooseBase, NewTaskBranch: the pure rules of Simple flow, ported from Flow-Slug, Flow-IsShared, Flow-Base and the naming code of *Start a task*), 24 more test cases in 	ests/GitDock.Core.Tests/TaskRulesTests.cs (not run yet), and the specification page docs/task-cycle.md. Porting notes: names are compared without regard to case, like PowerShell; an empty slug falls back to 	ask/task-yyyyMMdd-HHmm. Next: the user runs dotnet test again; then the git wrapper in Core (run git, parse status / branches, testable against a temporary local repository), then the gh wrapper, then the Avalonia GitDock.App.

- 2026-12-02 - **Rewrite step 1: Core library and tests started (PowerShell app untouched).** The user ran dotnet build in ewrite/ in a normal terminal: succeeded (the tool environment cannot build, see the entry below, so the user runs builds and tests). New in ewrite/: src/GitDock.Core/Roles.cs (ClubRole, RolePolicy: who can send for review, approve, promote, manage the club; role from team names), src/GitDock.Core/ProductInfo.cs (the app name in one place), new test project 	ests/GitDock.Core.Tests (xUnit, 12 tests in RolePolicyTests.cs, added to GitDock.slnx), and docs/roles-and-rules.md (the first specification page, including the finding that all organization owners are equal). The empty template Class1.cs was removed. The test packages were written without being restored here (versions Microsoft.NET.Test.Sdk 17.14.1, xunit 2.9.3, xunit.runner.visualstudio 3.1.0), so the first dotnet test may need a version fix. The README stack lines were updated to .NET 10 and the decisions. Next: the user runs dotnet test in ewrite/ and reports the result; then the next spec pages (task cycle, LAN pairing protocol) with matching Core code and tests, then the git / gh wrapper, then the Avalonia GitDock.App.

- 2026-12-02 - **Rewrite decisions made; rewrite folder started (PowerShell app untouched).** Decided by the user: **Avalonia** UI (Windows first, must also run on Linux), **keep the name GitDock** for now (a web search found other projects called GitDock: a GitHub-repo dashboard gitdock-dev/gitdock, GitLab's 2021 desktop app, a macOS GitLab notifier and a Docker tool; decide again before any public release; keep the name in one place in the code so a rename is cheap), **MIT** license, and the spec / skeleton / work order are left to the assistant. **Target .NET 10 (LTS, supported to Nov 2028), not .NET 8**: .NET 8 and 9 went out of support on 2026-11-10. Avalonia current stable is 12.2.0 (2026-11-23); its API differs from 11, so check the Avalonia 12 docs before writing UI code. Installed the .NET 10 SDK (10.0.404) with winget. New folder ewrite/ with 
uget.config (nuget.org only), GitDock.slnx and an empty class library src/GitDock.Core (net10.0). **Blocker for the tool environment:** dotnet restore/build fails there (Value cannot be null (path1) in NuGet) because Windows folder variables such as APPDATA are missing in the tool process, so builds must be run by the user in a normal terminal until that is fixed. Next: the user runs dotnet build in ewrite/ and reports the result; then write the specification documents in ewrite/docs/ (roles and rules, task cycle, LAN protocol, behaviours taken from the test scripts), add GitDock.Core.Tests (xUnit) and the Avalonia GitDock.App.

- 2026-12-02 - **Folder cleaned and team package made (no app code changed).** The user wants to give the app to teammates. Deleted all pply_*.ps1, ix_*.ps1, *.bak-*, and scratch scripts (g1, g2, grep, show, measure-title, scopeprobe). Kept GitDock.ps1, Start GitDock.bat, Install GitDock.bat, install.ps1, this README, and the test scripts (*test*.ps1, parsecheck.ps1; run with -STA where noted above) so later changes can be checked. New GitDock-team.zip = GitDock.ps1 + both .bat files + install.ps1 + README.md only. Checked: no tokens or passwords are stored in these files; sign-in lives in GitHub CLI's own folder on each PC and in %LOCALAPPDATA%\GitDock (project list, pairing secrets), none of it in the zip. Each teammate signs in with their own account. Next: teammates install from the zip; the owner joins them to the organization via *Club setup*, then test Phases 1-4 together on a throwaway project. Note: the removed backups mean a bad edit can no longer be undone from a .bak file; copy GitDock.ps1 before editing.

- 2026-12-02 - **Accounts page now says when the team permission is missing.** The user's screen showed "all granted" for both accounts although neither has dmin:org (Missing-Scopes only checks the six everyday permissions, by design). GitDock.ps1: the Permissions column and the Permissions line of the Setup card now add "team permission not granted" when Club-HasScope is false (same check as Club setup; unknown scopes still count as granted). Two text spots changed (pply_accounts_teamperm.ps1, parse-checked; backup GitDock.ps1.bak-before-teamperm). Next: the user switches to the organization's account and runs *Grant team permission* on Club setup, then tests Phase 1; cleanup of pply_*.ps1 / *.bak-* files after the user sees the new text.

- 2026-12-02 - **Real `gh auth status` checked on this device (no code changed).** New read-only `scopeprobe.ps1`
  (sets `GH_CONFIG_DIR` itself because `APPDATA` is not set in the tool environment, prints the status with tokens
  hidden, and shows what `Get-ScopesFor` reads per account). Both signed-in accounts (`rajaneeshacharya321` active,
  `Rajaneesh-Acharya`) have exactly the same six permissions (`delete_repo, gist, read:org, repo, user:follow,
  workflow`) and **neither has `admin:org`**. So: (1) the Accounts page text "all granted" is correct for both, because
  it only checks those six; (2) the earlier "one account's admin:org shown for the other" was NOT what the user saw,
  the fix of the entry below is a correct hardening but was not the cause; (3) the extra team permission (`admin:org`)
  is still not granted on either account, so *Club setup* must say "needed" until the user runs *Grant team permission*
  for the right account (the browser must be signed in to that same GitHub account when it asks to authorize). Next:
  the user checks *Club setup* for each account; optional: show each account's permission list on the Accounts page.

- 2026-12-02 - **Bug fixed: with two GitHub accounts signed in, one account's permissions were shown for the other.**
  The user granted the extra team permission (`admin:org`) for one account and *Club setup* said "Team permission:
  granted" for the other account too. Cause: `Get-Auth` in `GitDock.ps1` read the permission list ("Token scopes")
  from `gh auth status`, which prints one block per signed-in account, and took the FIRST "Token scopes" line of the
  whole output, whichever account that belonged to (the same for the `workflow` check). Fix: new function
  `Get-ScopesFor <status text> <login>` picks the block of the account that is in use (also understands the old
  one-account format and the "Failed to log in ... account NAME" header; returns empty = unknown when it cannot tell,
  never another account's list); `Get-Auth` uses it (`apply_fix_scopes.ps1`, `apply_fix_scopes2.ps1`, parse-checked;
  backups `*.bak-before-fixscopes`, `*.bak-before-fixscopes2`). New test `scopetest.ps1` (sample output of two
  accounts in both orders, old format, no scopes line): 9/9; `windowtest.ps1` 13/13. Not yet seen with the user's
  real accounts (gh is not signed in on the tool device). **Still true, by design:** the *Grant team permission*
  button runs `gh auth refresh` for the account gh currently has active, so make the right account active first
  (Accounts page) and the label now follows that account. An empty/unknown scope list still shows "granted" so that
  a failed read never blocks the user. Next: cleanup of `apply_*.ps1` / `*.bak-*` files once the user confirms the
  app runs.

- 2026-12-02 - **Wiring test added (no app code changed).** New `wiretest.ps1` (run with `-STA`; same loading
  trick, temp `LOCALAPPDATA`, no sign-in, no network). It walks every control of the built window and fails for
  any button that has no Click handler. Result: **171 buttons, all wired, 0 failures** (this is the check that
  would have caught the sidebar bug fixed in the entry below). It also lists, as notes only, 24 option checkboxes
  that have no event handler: they are read later when their button is used, so that is expected. Also re-run
  after the sidebar fix: `updatetest.ps1` 12/12, `flowtest.ps1` 29/29, `windowtest.ps1` 13/13. Next: the
  `lantest*.ps1` scripts once more for completeness, then the cleanup of `apply_*.ps1` / `*.bak-*` files once the
  user confirms the app runs; real testing needs `gh auth login` (user) and two PCs for LAN transfer.

- 2026-12-02 - **Bug fixed: the sidebar buttons *Activity*, *Backups* and *LAN transfer* did nothing.** Found by
  a new test, `clicktest.ps1` (run with `-STA`; builds the window without showing it and raises the Click event of
  every sidebar button, 19 checks). The loop that connects the sidebar buttons to `Show-Page` in `GitDock.ps1`
  (section "events: top area") stopped at page 14, so the buttons of pages 15, 16 and 17 (added in Phase 5 and 6)
  had no click handler; the pages themselves worked, only the buttons did not. Fix: `0..14` -> `0..17`, one word
  changed (`apply_fix_nav.ps1`, parse-checked; backup `GitDock.ps1.bak-before-fixnav`). After the fix:
  `clicktest.ps1` 19/19, `pagetest.ps1` 38/38, `windowtest.ps1` 13/13. **Rule for this project:** when a new page
  is added, the wiring loop must cover its number (`clicktest.ps1` now catches it). Next: re-run the other
  headless tests, then the cleanup of `apply_*.ps1` / `*.bak-*` files once the user confirms the app runs.

- 2026-12-02 - **Page-switch test added (no app code changed).** New `pagetest.ps1` (run with `-STA`; same loading
  trick as `windowtest.ps1`, temp `LOCALAPPDATA`, no sign-in, no network, no project). It calls `Show-Page` for
  every page 0-17 in order and then in a mixed, repeating order, and checks 38 things: no error, exactly the
  chosen page is visible and `$script:page` is remembered, only the chosen sidebar button has the accent colour,
  pages 9 / 15 / 16 / 17 load by themselves, pages that need a project or sign-in (1-7, 10, 11, 13, 14) stay
  unloaded and do not fail, and `activity.log` has no ERROR line afterwards. Result: **38 passed, 0 failed.**
  **Test note:** `Control.Visible` is always False while the form was never shown, so the test reads the
  control's own visible flag (internal state bit 2, `GetState`) through reflection. Next: a headless check that
  every sidebar button has a click handler that reaches its page (the `foreach ($pgIdx in 0..14)` loop covers
  only 15 pages; confirm pages 15-17 are wired elsewhere), then the cleanup of `apply_*.ps1` / `*.bak-*` files
  once the user confirms the app runs.

- 2026-12-02 - **Window test added (no app code changed).** New `windowtest.ps1` (run with `-STA`): loads
  `GitDock.ps1` up to the `# start` marker, so the whole window is built but never shown, and checks 13 things:
  the form and sidebar exist, 18 pages exist, every page has a sidebar button and all of them lie inside the
  sidebar, the title text fits its label, the *Help* button starts after the title and lies inside the sidebar,
  the update-check pieces exist. It also lists (as notes, not failures) any control that sticks out of its page
  panel. Result: **13 passed, 0 failed, 0 layout notes** (at 200% screen scale on this device, so it also shows
  the layout holds when scaled). **Safety:** the test points `LOCALAPPDATA` at a temporary folder, so it never
  touches the real GitDock data (`LOCALAPPDATA` is not set at all in the tool environment on this device, which
  is why the first try failed). `measure-title.ps1` (the text-width check behind part H) is kept as a helper.
  The old Phase 7 claim "not seen on screen" now means only: not seen by a human; the geometry is verified.
  Next: use the same loading trick to test page logic that needs no GitHub (for example that `Show-Page`
  can switch to every page without an error), then the cleanup of `apply_*.ps1` and `*.bak-*` files once the
  user has confirmed the app runs.
- 2026-12-02 - **Phase 7 part H (Help button position fixed after measuring) built; tests re-run.** The word
  "GitDock" in the sidebar title font measures 98 px (`measure-title.ps1`, Windows text measuring at 96 dpi),
  wider than the 96 px label made in part C, so the end of the word could have been cut and the button would
  have touched it. `GitDock.ps1`: title label now 102 wide (ends at 118), *Help* button at x=120, 40 wide (ends
  at 160 of the 168 px sidebar). Also run after the Phase 7 changes, all passing: `updatetest.ps1` 12/12,
  `flowtest.ps1` 29/29, `lantest.ps1` 21/21, `lantest-net.ps1` 15/15, `lantest-xfer.ps1` 15/15,
  `lantest-disc.ps1` 9/9, `lantest-onwork.ps1` 18/18. Applied as one patch (`apply_phase7h.ps1`, parse-checked;
  backups `*.bak-before-phase7h`). Still not seen on screen. Next: a headless check that the whole window can be
  built and every sidebar button is inside the sidebar (see how much of `GitDock.ps1` can be loaded without
  showing the form).
- 2026-12-02 - **Phase 7 part G (testable version comparison) built.** `GitDock.ps1`: the version comparison of
  the update check is now its own function `Test-NewerVersion <tag> <current>` (ignores a leading `v` and
  spaces, reads a bare `2` as `2.0`, throws a plain message for a tag that is not a version number, such as
  `1.0-beta`); `Check-Updates` calls it. New test `updatetest.ps1` (no window, no network) cuts the function out
  of `GitDock.ps1` with the parser and checks the cases. Applied as one patch (`apply_phase7g.ps1`,
  parse-checked; backups `*.bak-before-phase7g`). Next: run `updatetest.ps1`, then the remaining no-sign-in
  checks.
- 2026-12-02 - **Phase 7 part F (update check, first piece of auto-update) built.** `GitDock.ps1`, Help section:
  new `$AppVersionNumber` ('0.7.0'; bump it together with `$AppVersion` when releasing), `$UpdateRepo` and
  `Check-Updates`. The Help window now ends with "Check for a newer version now?" (Yes / No). *Yes* asks
  `https://api.github.com/repos/<$UpdateRepo>/releases/latest` (no sign-in, 10 s timeout), compares its tag
  (a leading `v` is ignored) with `$AppVersionNumber` as version numbers, and offers to open the download page
  when the release is newer; the page is only opened when its address starts with `https://github.com/`.
  Failures show a plain message and are written to the log. **Design decisions:** nothing is downloaded or
  replaced silently (a silent self-replace of a script that other people run needs signing and a rollback,
  which belongs in the rewrite); `$UpdateRepo` is empty because the GitDock repository is not known yet, and
  with it empty the check says it is not set up instead of failing. **Open item for the user:** put the
  `owner/repo` of the GitDock repository into `$UpdateRepo` and publish a release there to try it. Applied as
  one patch (`apply_phase7f.ps1`, parse-checked; backups `*.bak-before-phase7f`). Not yet tested in the real
  app. Next: Phase 7 is now complete in its smallest forms; continue with the open testing items that need no
  sign-in (a headless test of `Check-Updates` version comparison, then cleanup of `apply_*.ps1` / `*.bak-*`
  files once the user confirms the app runs).
- 2026-12-02 - **Phase 7 part E (installer, first piece) built.** New files, `GitDock.ps1` untouched:
  `install.ps1` (per-user, no admin: parse-checks `GitDock.ps1` first and refuses to install a broken one,
  copies `GitDock.ps1` and `Start GitDock.bat` to `%LOCALAPPDATA%\Programs\GitDock`, makes a Start-menu
  shortcut `GitDock.lnk`; `-Uninstall` removes both and never touches `%LOCALAPPDATA%\GitDock`),
  `Install GitDock.bat` (double-click wrapper) and `parsecheck.ps1` (parse-checks files without running
  them). **Design decisions:** per-user folder instead of Program Files so no admin prompt is needed; a plain
  copy rather than an MSI/Velopack package, which belongs in the rewrite; the installed copy is replaced by
  running the installer again (auto-update will automate that). `install.ps1` and `parsecheck.ps1` were
  parse-checked; the installer itself has not been run (it changes the PC), so test it on a spare account
  first. Applied to the README by `apply_readme_installer.ps1` (backup `README.md.bak-before-phase7e`). Next:
  auto-update, smallest piece first: a *Check for updates* button that compares `$AppVersion` with the
  newest GitHub release of the GitDock repository and opens the download page (no silent self-replace yet).
- 2026-12-02 - **Rule added: never end the turn after a chunk.** The user had to say "continue" after every
  chunk. New rule above *Handoff*: finishing a chunk is not a stopping point; no summary-and-wait; chain the
  next chunk in the same turn until the usage limit cuts in or a real blocker appears. README only; no code
  changed (`apply_readme_rule_noend.ps1`; backup `README.md.bak-before-noend`).
- 2026-12-02 - **Phase 7 part D (page guide in the README) built.** README only, no code changed. New section
  *Page guide (for beginners)* before *Running the current version*: one or two plain sentences for every
  sidebar page, grouped like the sidebar, starting with *Simple flow*. **Design decision:** the guide lives in
  the README for now; a first-run tutorial inside the app and proper docs belong to the rewrite. Applied as
  one patch (`apply_readme_docs.ps1`; backup `README.md.bak-before-phase7d`). Next: Phase 7 installer and
  auto-update, smallest piece first (a script that copies GitDock to `%LOCALAPPDATA%\Programs\GitDock` and
  makes a Start-menu shortcut).
- 2026-12-02 - **Phase 7 part C (Help button) built.** `GitDock.ps1`: a small *Help* button next to the GitDock
  title in the sidebar (the title label is 96 wide now, the button sits at x=116). It opens a message box with
  the version (`$AppVersion`, "0.7 (development)"), the three first steps, a pointer to the *Activity* page and
  the data folder (`$AppDir`). **Design decisions:** no new page, because the sidebar is full (the last entry
  already ends at the bottom edge); a message box is enough until the rewrite. Bump `$AppVersion` by hand when
  releasing. Applied as one patch (`apply_phase7c.ps1`, parse-checked; backups `*.bak-before-phase7c`). Not yet
  tested in the real app (check that the button does not overlap the title text). Next: Phase 7 docs (a short
  `docs` section in the README for beginners: what each page is for), then installer and auto-update.
- 2026-12-02 - **Phase 7 part B (first-run welcome) built.** `GitDock.ps1`: new block just before the
  `# start` section. When the window is first shown and `%LOCALAPPDATA%\GitDock\welcome-shown.txt` does not
  exist, a short message box explains the three first steps (sign in on *Accounts*, add a project, then
  *Simple flow*: *Start a task* / *Send for review*) and the file is written so it never shows again. Any
  error is swallowed (a welcome must never stop the app). **Design decision:** a plain message box, not a
  multi-page tutorial; a fuller guided tour belongs in the rewrite. To see it again, delete
  `welcome-shown.txt`. Applied as one patch (`apply_phase7b.ps1`, parse-checked; backups
  `*.bak-before-phase7b`). Not yet tested in the real app. Next: Phase 7, next smallest piece (a short
  *Help / About* page or button with the version and the README's "Running" steps).
- 2026-12-02 - **Phase 7 part A (PC picker) built.** `GitDock.ps1`: *Send to a paired PC* (Simple flow page) no
  longer asks the user to type the PC's name when more than one PC is paired; it shows a drop-down list of the
  paired PCs (`Ask-Form` with a combo box, button *Send*). With one paired PC nothing is asked, as before. The
  old "is not one of your paired PCs" check stays as a safety net. **Design decision:** reuse `Ask-Form`'s
  existing combo field instead of a new dialog, so the change is four lines. Applied as one patch
  (`apply_phase7a.ps1`, parse-checked; backups `*.bak-before-phase7a`). Not yet tested in the real app. Next:
  Phase 7, next smallest piece (a first-run welcome that points to Accounts, then the Simple flow).
- 2026-12-02 - **Test added for the receiving callback (no app code changed).** New `lantest-onwork.ps1`
  (no GUI, no network, no GitHub; real git with a local bare repository standing in for GitHub, the
  project's origin URL faked). It pulls `Lan-FindProject`, `Lan-OnWork`, `Get-RepoDir` and
  `Get-OriginFull` out of `GitDock.ps1` with the parser and checks 18 things: project found by origin
  (also in other upper/lower case, and a missing project folder in the list is skipped), good work lands
  in `refs/gitdock/inbox/<branch>` without creating a branch or touching files, a newer file for the same
  task replaces the received copy, and the refusal messages for the sender (no such project, branch not
  in the file, earlier work missing with the "Get latest" hint, missing file). All 18 pass; `lantest-disc.ps1`
  9/9 and `lantest-xfer.ps1` 15/15 still pass. Next: Phase 7 (polish), smallest piece first.
- 2026-12-02 - **Phase 6 part F2 (discovery hooked into the screens) built.** `GitDock.ps1`: (receiver) the
  *Accept work from paired PCs* switch now also opens the UDP discovery socket (`$script:lanDiscSock`, port
  `$LanDiscPort` 47823); the existing 700 ms timer answers waiting questions with `Lan-DiscPoll` (also while
  a transfer is being taken in, because answering is instant); `Lan-AcceptStop` closes it. If the port
  cannot be opened, accepting still works and the log says other PCs must type the address. (sender)
  *Send to a paired PC* first runs `Lan-DiscFind` (1.5 s); a found PC is used without asking and logged
  ("Found X at ..."); only when it does not answer does GitDock ask for the address (default = last known).
  **Design decision:** no confirmation click when the PC is found, because the answer is HMAC-checked and
  the send itself is HMAC-checked again. Applied as one patch (`apply_phase6f2.ps1`, parse-checked;
  backups `*.bak-before-phase6f2`). Phase 6 is now complete in code; what is missing is a test between two
  real PCs (Windows Firewall will ask about TCP 47821/47822 and UDP 47823). Next: a headless test of the
  receiving callback with real git (`Lan-OnWork`), then Phase 7 (polish) starting with the smallest piece.
- 2026-12-02 - **Phase 6 part F1 (find a paired PC by name, UDP) built, functions only, no screen yet.**
  `GitDock.ps1`: new block before the `(part C3)` marker (so `lantest-*.ps1` can load it without the GUI):
  `$LanDiscPort` = 47823, `Lan-DiscStart` / `Lan-DiscStop`, `Lan-DiscPoll` (receiver; answers every waiting
  question, returns how many) and `Lan-DiscFind` (sender; returns the address or `$null`). Protocol: the
  sender broadcasts `{find, from, n}` (n = fresh 128-bit value); only a PC that is paired with `from`
  answers, straight back to the sender, with `{here, name, n, mac}` where `mac` = HMAC over
  `here|n|name` made with the stored peer secret. The sender accepts only a reply with the right `n`, the
  right name and a valid `mac`, then takes the **source address of the reply** as the PC's address.
  **Design decisions:** strangers get no answer at all; nothing secret is broadcast; the reply is
  unicast; broadcast goes to `255.255.255.255` and to the `x.y.z.255` of each local address (a guess that
  is harmless when wrong); `Lan-DiscFind` waits 1.5 s by default. Tests: new `lantest-disc.ps1`
  (loopback, receiver in its own runspace). Applied as one patch (`apply_phase6f1.ps1`, parse-checked;
  backups `*.bak-before-phase6f1`). Next: part F2, the hooks: *Accept work* also starts the UDP listener
  (polled by the same timer, Windows may ask about the firewall for UDP too), and *Send to a paired PC*
  first tries `Lan-DiscFind` and offers the found address as the default.
- 2026-12-02 - **Phase 6 part E2b (sending side of the LAN transfer) built.** `GitDock.ps1`: Simple flow page
  (12), card *Send for review*, got a third button *Send to a paired PC (no internet)*; the "what did you
  change" box is shorter (72 -> 40 high) and the two button rows moved up to make room. New function
  `Flow-BundleForLan` (the same saving steps as *Save as a file*: shared-branch refusal, title needed,
  secret/size checks, commit, bundle of the task against `origin/<base>`, verified, but written to a
  temporary file) and the button handler before the `# start` section. The handler: needs a paired PC and
  a project with a GitHub origin; asks which PC (only when more than one is paired) and its address
  (default = the last known address of that PC), then `Lan-SendFile` on port `$LanXferPort`; the temporary
  file is always deleted; on success the address is remembered (`Lan-SetPeerAddr`) and the title box is
  cleared. Errors from the other PC (not accepting, no such project, earlier work missing, damaged file)
  show in the log as they come. **Design decisions:** the PC is picked by typing its name when several are
  paired (a proper picker comes with the polish phase); the window pauses during the send (the receiver
  confirms with its own HMAC at the end, so "Work sent." means the paired PC really got it). The
  duplicated saving steps stay duplicated on purpose (small, safe chunks); fold both handlers into one
  helper in the rewrite. Applied as one patch (`apply_phase6e2b.ps1`, parse-checked; backups
  `*.bak-before-phase6e2b`). Not yet tested between two real PCs. Next: part F, UDP discovery (find a
  paired PC's current address by its name so nobody types an address), then a loopback test of
  `Lan-OnWork` / the whole send path.
- 2026-12-02 - **Phase 6 part E2a (receiving side of the LAN transfer) built.** `GitDock.ps1`: LAN transfer
  page (17) got a card *Accept work from paired PCs* with a switch *Accept work from paired PCs while GitDock
  is open* (needs at least one paired PC; listens on `$LanXferPort` 47822; a 700 ms timer polls
  `Lan-XferPoll`, like the pairing timer, so no extra thread). The card *Paired PCs* became shorter (list
  170 -> 90 high, buttons moved up) to make room. New GUI-side functions after the `(part C3)` marker:
  `Lan-AcceptStop`, `Lan-FindProject` (the project in the list whose GitHub origin equals the `owner/repo`
  the sender named), `Lan-OnWork` (the `$onFile` callback: `git bundle verify`, checks the branch is in the
  file, then fetches it into `refs/gitdock/inbox/<branch>` exactly like *Open a work file*; returns a
  message to the sender when it cannot, e.g. no such project on this PC, or earlier work missing: connect
  once and *Get latest*). Received work shows in the *Review inbox* under *Work files received (no
  internet)*; nothing joins a branch. **Design decisions:** the switch is not remembered between runs (it
  is off when GitDock starts, so the port is only open on purpose); a newer file for the same task
  replaces the earlier received copy; while a file is being taken in the window may pause briefly and
  other buttons say "please wait". Applied as one patch (`apply_phase6e2a.ps1`, parse-checked; backups
  `*.bak-before-phase6e2a`). Not yet tested in the real app or between two real PCs. Next: part E2b, the
  *Send to a paired PC* button on the Simple flow page (makes the bundle like *Save as a file*, asks which
  paired PC and its address, then `Lan-SendFile`), then part F, UDP discovery.
- 2026-12-02 - **Phase 6 part E1 fix.** `GitDock.ps1`: in `Lan-XferHandle` and `Lan-SendFile` the network
  stream was called `$ns` and the nonce `$nS`; PowerShell variable names are not case-sensitive, so the nonce
  overwrote the stream and the first real transfer failed ("String does not contain a method named Write").
  The stream is now `$net`. **Rule for this project:** never use two variable names that differ only in
  case (`$nS`/`$ns`, `$nR`/`$nr`). The test `lantest-xfer.ps1` caught it (it now also prints the sender's
  message when a send fails). Applied as one patch (`apply_phase6e1fix.ps1`, parse-checked; backups
  `*.bak-before-phase6e1fix`). Next: part E2, the buttons.
- 2026-12-02 - **Phase 6 part E1 (work-file transfer engine over TCP) built, functions only, no buttons yet.**
  `GitDock.ps1`: new block before the `(part C3)` marker (so it stays testable without the GUI): `Lan-XferHandle`
  / `Lan-XferPoll` (receiver) and `Lan-SendFile` (sender), own port `$LanXferPort` = 47822, max 200 MB.
  Order: sender *send* (who, project `owner/repo`, branch, title, size, SHA-256) -> receiver *auth* (fresh
  value) -> sender *auth* with an HMAC made from the stored peer secret over all of those fields -> receiver
  *go* -> raw bytes -> receiver checks the SHA-256 and hands the file to a callback (`$onFile`) -> *done*
  with the receiver's own HMAC, so the sender knows a paired PC really received it. Only paired PCs are
  accepted; unknown names, a bad HMAC, a damaged file, oversize files and a callback error each give the
  sender a clear message; the temporary file is always deleted. The callback only receives the file: the
  screen (E2) will import it into the matching project's `refs/gitdock/inbox/` exactly like *Open a work
  file*, so nothing joins a branch without a review. Also: `lan-peers.json` now keeps each peer's last
  address (`addr`; set at pairing from the connection / the typed address; `Lan-SetPeerAddr` is for UDP
  discovery later). **Design decision:** transfers use their own port, not the pairing port, so neither
  needs a dispatcher. Tested on loopback by `lantest-xfer.ps1`. Applied as one patch (`apply_phase6e1.ps1`,
  parse-checked; backups `*.bak-before-phase6e1`). Not yet tested between two real PCs. Next: part E2, the
  buttons: *Accept work from paired PCs* (receiver; imports into the project whose origin matches) on the
  LAN transfer page and *Send to a paired PC* on the Simple flow page; then part F, UDP discovery.
- 2026-12-02 - **Phase 6 part C3 (LAN transfer page, pairing screen) built.** `GitDock.ps1`: new page 17
  "LAN transfer" (sidebar entry under TEAM, after Backups; page count 17 -> 18; the sidebar still fits, the
  last button ends at 775 of 776). Card *Receive from another PC*: *Show a pairing code* starts the
  listener on port 47821 and shows the code as `123 456`; a 1-second timer polls for the other PC
  (`Lan-ListenPoll`), shows the seconds left, this PC's addresses and the wrong tries; it stops by itself
  when the code is used, expires or runs out of tries (*Stop* does it by hand). Card *Pair with another PC*:
  address + code + *Pair* (`Lan-PairConnect`). Card *Paired PCs*: list from `lan-peers.json` with *Forget* and
  *Refresh*. The page needs no project or sign-in and refreshes every time it is opened (`Show-Page`
  treats it like pages 15 and 16). While the receiver waits, a connection is handled on the screen
  thread (about a second), so the window may pause briefly. Applied as one patch (`apply_phase6c3.ps1`,
  parse-checked; backups `*.bak-before-phase6c3`). Not yet tested in the real app or between two PCs.
  Next: part D, UDP discovery (find paired PCs by name, so nobody types an address), then part E, TCP
  transfer of the work file to a paired PC (stored peer secret signs the transfer; the file lands in the
  receiver's received list).
- 2026-12-02 - **Phase 6 part C2 (pairing exchange over TCP) built, functions only, no screen yet.**
  `GitDock.ps1`: new functions before the `# start` section: `Lan-ListenStart` / `Lan-ListenPoll` /
  `Lan-ListenStop` (receiver; the screen will poll once a second, so no extra thread), `Lan-PairHandle`
  (one connection) and `Lan-PairConnect` (sender), port `$LanPort` = 47821. One JSON line per message:
  sender *hello* -> receiver *challenge* (salt + fresh value) -> sender *proof* (one try used) -> receiver
  *ok* with its own proof, or *error*. **Design decision (tightens C1):** the receiver proves itself only
  after the sender proved the code, so a stranger who connects gets no material to guess the code from; a
  wrong code just uses one of the 3 tries. Names are limited to letters, digits and `. _ - space`; reads
  time out after 10 seconds. Tested on loopback with two separate data folders by `lantest-net.ps1` (wrong
  code, right code, pairing closed afterwards, both sides hold the same secret). Applied as one patch
  (`apply_phase6c2.ps1`, parse-checked; backups `*.bak-before-phase6c2`). Not yet tested between two real
  PCs (Windows Firewall will ask to allow GitDock when the receiver starts listening). Next: part C3, the
  *Pair a PC* screen (new page 17 "LAN transfer": receiver shows the code, sender types address + code,
  list of paired PCs with *Forget*).
- 2026-12-02 - **Phase 6 part C1 fix + test.** `GitDock.ps1`: `Lan-LoadPeers` now unrolls the JSON list
  (Windows PowerShell 5.1 hands back a JSON array as one nested object, so a file with two peers looked
  like one). New regression test `lantest.ps1` (no GUI, no network, no git; cuts the C1 block out of
  `GitDock.ps1` and checks code shape, a full good handshake, wrong code, the 3-try limit, expiry, and the
  peers file: save, replace, read back, forget). Applied as one patch (`apply_phase6c1fix.ps1`,
  parse-checked; backups `*.bak-before-phase6c1fix`). Next: part C2, the *Pair a PC* card.
- 2026-12-02 - **Phase 6 part C1 (pairing code core) built, no screen or network yet.** `GitDock.ps1`:
  new `Lan-*` functions before the `# start` section. The receiving PC calls `Lan-StartPairing` and shows
  a 6-digit code (valid 5 minutes, 3 tries); the sending PC's user types it. The code never travels:
  both sides derive a key from it (PBKDF2, 100,000 rounds, salt from the receiver) and prove they know it
  with HMAC-SHA256 over two fresh random values (`Lan-Proof`, roles `receiver` / `sender`). After a good
  proof both sides derive the same long-term peer secret on their own (`Lan-PeerSecret`) and keep it in
  `%LOCALAPPDATA%\GitDock\lan-peers.json`, protected for the current Windows user (DPAPI); `Lan-SavePeer`,
  `Lan-LoadPeers`, `Lan-ForgetPeer`. **Design decision (honest limit):** a 6-digit code cannot stop someone
  who records the pairing traffic from guessing it offline later. That is accepted: pairing only keeps
  strangers from filling the inbox, and everything received still lands in the Review inbox and needs the
  normal GitHub approval, so a guessed code cannot put anything into `staging`. Applied as one patch
  (`apply_phase6c1.ps1`, parse-checked; backups `*.bak-before-phase6c1`). Not yet tested in the real app.
  Next: part C2, a *Pair a PC* card (receiver shows the code, sender types it), then UDP discovery, then TCP
  transfer of the work file using the stored peer secret.
- 2026-12-02 - **Phase 6 part B (received work in the Review inbox) built.** `GitDock.ps1`: the Review
  inbox "Show" box got a third choice, *Work files received (no internet)*, which lists
  `refs/gitdock/inbox/*` (short id, title, author, task name, date) without needing sign-in or network;
  *Read the changes* shows the diff against the shared version; new buttons *Send to GitHub for review*
  and *Discard received work*. **Design decision (refines the earlier "accept into staging" idea):**
  received work never goes straight into `staging` (GitHub's protection would refuse it and it would
  skip the approval). A Developer or Lead who is online clicks *Send to GitHub for review*: GitDock
  pushes the work as its task branch (refused for shared branch names, or when GitHub already has a
  different branch of that name; a newer file for the same task fast-forwards it), opens a normal
  review request that says who wrote it and who sent it, and removes the received copy. Someone else
  approves it on GitHub under the usual rules (GitHub does not let people approve their own request).
  *Approve / Request changes / Comment* explain this when used on received work. New functions
  `Pick-Received`, `Refresh-Received`, `Read-Received` and two handlers sit before the `# start` section;
  `Refresh-Inbox`, the *Read the changes* handler and `Inbox-Pick` got a short check at the top. Applied
  as one patch (`apply_phase6b.ps1`, parse-checked; backups `*.bak-before-phase6b`). Not yet tested in
  the real app. Next: part C, the pairing code (short code both PCs must enter) and the LAN pieces:
  UDP discovery, then TCP transfer of the work file into the other PC's received list.
- 2026-12-02 - **Rule added: do not ask permission to continue.** The user asked for this explicitly:
  keep working through the roadmap until the usage limit hits, decide open design questions yourself
  (and log the decision), stop only for a real blocker. README only; no code changed. Decision taken
  under this rule: received work files (Phase 6) may be accepted by Developers and Leads, the same
  group that can approve on GitHub.
- 2026-12-02 - **Phase 6 part A (work files) built.** `GitDock.ps1`: Simple flow page got two buttons.
  *Save as a file (no internet)* (in the "Send for review" card): needs no sign-in or network; refuses
  on the shared branch, needs the title box filled, saves the changes like *Send for review* (secret and
  size checks included), then asks where to save and writes
  `git bundle create <file> <task branch> ^origin/<base>` (a small file holding only the new work),
  verified right after. *Open a work file...* (in the "requests" card): verifies the file (a clear
  message when earlier work is missing: connect once and *Get latest*), then fetches each branch in it
  into `refs/gitdock/inbox/<branch>`, never into a branch of the user's own, and shows who wrote what
  and which files changed. Branch names from a file are checked (letters, digits, `. _ / -`, no `..`).
  Git commands were first tried by hand in a throwaway repository (export, verify, prerequisite
  error, import into the inbox ref). Handlers sit before the `# start` section. Applied as one patch
  (`apply_phase6a.ps1`, parse-checked; backups `*.bak-before-phase6a`). Not yet tested in the real app.
  Next: part B, an inbox list of received work (from `refs/gitdock/inbox/*`) with *Read the changes*
  and *Accept into staging* (the approval step), then the pairing code, discovery and transfer.
- 2026-12-02 - **Phase 5 part D (automatic backups) built - Phase 5 is complete.** `GitDock.ps1`: the
  *Backups* page got *Back up all projects now*, a checkbox *Back up all my projects automatically
  while GitDock is open* and a *every 1 / 6 / 12 / 24 hours* choice (default 24). Settings live in
  `%LOCALAPPDATA%\GitDock\backup-settings.json` (enabled, hours, lastRun). A timer checks once a minute;
  when the schedule is due, GitDock is not busy and an account is signed in, it records the run time
  first (so a failing run waits for the next slot instead of retrying every minute) and backs up every
  project in the list that has a GitHub origin, once per repository, logging each result. A failed
  repository does not stop the others. New functions `Read-BackupLastRun`, `Save-BackupSettings`,
  `Load-BackupSettings`, `Update-BackupNext`, `Backup-All`, the handlers and the timer sit before the
  `# start` section. Applied as one patch (`apply_phase5d.ps1`, parse-checked; backups
  `*.bak-before-phase5d`). Not yet tested in the real app. Next: Phase 6, offline LAN transfer (start
  with the smallest piece: a `git bundle` export/import of a task branch to a file).
- 2026-12-02 - **Phase 5 part C (Backups page, on demand) built.** `GitDock.ps1`: new page 16
  "Backups" (sidebar entry after Activity; page count 16 -> 17; sidebar spacing tightened, 35 -> 33
  and 30 -> 28, so all entries still fit). *Back up this project now* makes a full mirror copy of the
  selected project's GitHub repository in `Documents\GitDock Backups\<owner>__<repo>.git` (first time
  `git clone --mirror`, afterwards `git remote update`, with the signed-in account's token via
  `Get-AccToken` and `Git-As`, so private projects work). A small file `gitdock-last-backup.txt` in
  each copy records the time; the list shows repository, last backup, size and folder, with
  *Refresh* and *Open folder*. Branches deleted on GitHub stay in the copy (no `--prune`); a
  force-push on GitHub does overwrite that branch in the copy. New functions `Backup-Dir`,
  `Backup-Repo`, `Refresh-Backups` and the handlers sit before the `# start` section. Applied as one
  patch (`apply_phase5c.ps1`, parse-checked; backups `*.bak-before-phase5c`). Not yet tested in the
  real app (gh not signed in on this device). Next: part D, the automatic schedule (back up on a timer
  while GitDock is open, plus a setting for how often and which projects).
- 2026-12-02 - **Phase 5 part B (Activity page) built.** `GitDock.ps1`: new page 15 "Activity"
  (sidebar entry under TEAM, after Club setup; page count 15 -> 16): a read-only text box with the
  newest 500 lines of `activity.log`, newest first, plus *Refresh*, *Open folder* and *Copy*. It needs
  no project or sign-in and is refreshed every time the page is opened (`Show-Page` treats it like
  page 12). New function `Refresh-Activity` and the three handlers sit before the `# start` section.
  Applied as one patch (`apply_phase5b.ps1`, parse-checked; backups `*.bak-before-phase5b`). Not yet
  tested in the real app. Next: part C, scheduled backups (mirror copies of the selected project's
  repository).
- 2026-12-02 - **Phase 5 part A (activity log kept on disk) built.** `GitDock.ps1`: new function
  `Write-Activity` (just before `Write-Log`); `Write-Log` now also appends every line, with date and
  time, to `%LOCALAPPDATA%\GitDock\activity.log`. The file is cut back to the newest 3,000 lines once
  it passes 1 MB, and a failure to write it never stops the app. Applied as one patch
  (`apply_phase5a.ps1`, parse-checked; backups `*.bak-before-phase5a`). Not yet tested in the real
  app. Next: part B, an *Activity* page (new page 15, sidebar entry) that shows the file; then the
  scheduled backups (mirror copies).
- 2026-12-02 - **Phase 4 part B2 (Undo release) built.** `GitDock.ps1`: Pipeline page got an *Undo
  release* button (next to *Promote to production*). Leads only (same `Pipe-IsLead` check, club
  projects only). It finds the newest merged request from `staging` into the default branch, stops if
  an "Undo ..." request for it is already open, asks for confirmation, then asks GitHub to revert that
  request (`gh api graphql`, `revertPullRequest` mutation) which opens a normal revert request. Nothing
  is merged, deleted or force-pushed: the usual approvals still apply. The log reminds that staging
  still holds the undone changes. Handler `$btnPipeUndo.Add_Click` before the `# start` section.
  Applied as one patch (`apply_phase4b2.ps1`, parse-checked; backups `*.bak-before-phase4b2`). Not yet
  tested in the real app (gh not signed in on this device). Next: sign in and test Phases 1-4 end to
  end on a throwaway club project; then Phase 5 (safety net: scheduled backups, activity log).
- 2026-12-02 - **Phase 4 part B1 (Promote) built.** `GitDock.ps1`: Pipeline page got a *Promote to
  production* button. It checks that the project is inside an organization, that you are an active
  member of the `club-leads` team (organization owners are placed there by Club setup), that staging
  exists and is ahead of the default branch, and that no release request is already open; after a
  confirmation it opens a request `staging` -> default branch titled "Release <date>". It does not
  merge anything: the usual approvals on the Review inbox / GitHub still apply. New functions
  `Pipe-IsLead` and the button handler before the `# start` section. Applied as one patch
  (`apply_phase4b1.ps1`, parse-checked; backups `*.bak-before-phase4b1`). Not yet tested in the real
  app. Next: part B2, *Undo release* (revert).
- 2026-12-02 - **Phase 4 part A (Pipeline board, read-only) built.** `GitDock.ps1`: new page 14
  "Pipeline" (sidebar entry under TEAM; page count 14 -> 15) with five cards: Working (task/* branches
  without a request, plus drafts), In review (open requests), Staging (commits on staging not yet in
  the default branch, via the compare API), Testing (newest workflow run on staging: Passing /
  Failing / Running / No tests), Production (newest release, else newest commit on the default
  branch). New functions `Pipe-Get`, `Refresh-Pipeline` before the `# start` section. Applied as one
  patch (`apply_phase4a.ps1`, parse-checked; backups `*.bak-before-phase4a`). Read-only: nothing is
  changed on GitHub. Not yet tested in the real app (gh not signed in on this device). Next: part B,
  *Promote* (role-gated, via a request staging -> main) and *Undo release* (revert).
- 2026-12-02 - Rule 6 replaced ("The 90% rule" is gone): do not stop early or guess the limit; work in
  small chunks (buffer, paste, update README, next chunk) until the limit really hits. If a chunk is
  cut off before it was pasted, the next agent just redoes it. No code changed.
- 2026-12-02 - **Phase 3 part B (approve / request changes / comment) built.** `GitDock.ps1`: Review
  inbox page got three buttons (*Approve* with a confirmation, *Request changes*, *Comment*), run with
  `gh pr review --approve` / `--request-changes --body-file` and `gh pr comment --body-file`; the list
  is shorter (330 -> 290) to make room; new function `Inbox-Pick` and the handlers sit before the
  `# start` section. Applied as one patch (`apply_phase3b.ps1`, parse-checked; backups
  `*.bak-before-phase3b`). GitHub decides whether an approval counts (own requests cannot be
  approved; protected branches need the approvals the club rules ask for). Not yet tested in the real
  app (gh not signed in on this device). Next: sign in and test Phases 1-3 end to end on a throwaway
  club project; then Phase 4 (pipeline board).
- 2026-12-02 - **Phase 3 part A (Review inbox, read-only) built.** `GitDock.ps1`: new page 13 "Review
  inbox" (sidebar entry under TEAM; page count 13 -> 14): list of open requests ("Asked me to review"
  = `review-requested:@me`, or "Open requests from others" = `-author:@me`), *Read the changes*
  (`gh pr diff` in a text window), *Open on GitHub*. New function `Refresh-Inbox` before the `# start`
  section. Applied as one patch (`apply_phase3a.ps1`, run once, parse-checked; backups
  `GitDock.ps1.bak-before-phase3a` and `README.md.bak-before-phase3a`). To verify: whether
  `review-requested:@me` also shows requests sent to a team (e.g. `club-developers`); if not, use the
  second filter. Not yet tested in the real app (gh is not signed in on this device yet).
  Next: test Phase 1-3A after signing in; then part B (approve / request changes / comment from inside
  GitDock, reusing the Issues & PRs page code).
- 2026-12-02 - **Phase 2 (Simple flow) built.** `GitDock.ps1`: new page 12 "Simple flow" (sidebar
  entry first under WORK; page count 12 -> 13; `Show-Page` always refreshes page 12) with *Start a
  task*, *Send for review*, *Get latest*, *Back to the shared version*, a status card and a list of
  your open requests; new functions `Flow-*`, `Refresh-Flow`, `Clear-Flow` before the `# start`
  section. Applied as one patch (`apply_phase2.ps1`, run once, parse-checked). The original is kept as
  `GitDock.ps1.bak-before-phase2`; both extra files can be deleted once Phase 2 is confirmed working.
  README: Done, Roadmap updated. Not yet tested in the real app. Next: test Phase 1 and Phase 2
  on a throwaway club project (staging branch, one task, one pull request), fix what breaks, then
  Phase 3 (review inbox).
- 2026-12-01 - Rule 6 updated: the assistant must estimate by itself whether it is near 90% of its
  limit (and assume yes when unsure). No code changed.
- 2026-12-01 - Added these working rules to the README. No code changed. Next: Phase 2 (*Start a
  task*, *Send for review*, *Get latest*), after real-world testing of Phase 1 (Club setup).

## Page guide (for beginners)

The sidebar groups the pages. Start at the top with **Simple flow**; the rest is there when you need it.

**WORK**

- **Simple flow** - the everyday page. *Start a task* gives you your own place to work, *Send for review*
  shares it as a request, *Get latest* brings in other people's work, *Back to the shared version* goes back
  to `staging`. Without internet: *Save as a file* and *Send to a paired PC*.
- **Commit & Build** - the original tool for saving changes and building a project.
- **History & Branches** - look at what changed before and switch between branches.

**GITHUB**

- **Repositories** - your projects on GitHub. **Actions** - automatic checks and their results.
  **Releases** - published versions. **Issues & PRs** - problems, ideas and review requests.
  **Gists** - small shared snippets. **Repo settings** - settings of one repository. **Explore** - find
  other projects.

**TEAM**

- **Review inbox** - requests waiting for you, readable changes, *Approve*, *Request changes*, *Comment*.
  Also the work files received from other PCs.
- **Pipeline** - where work stands: Working, In review, Staging, Testing, Production. Leads can *Promote*
  to production and *Undo release*.
- **Club setup** - create a club project, invite people, set roles and the safety rules on GitHub.
- **Activity** - everything GitDock did, newest first.
- **Backups** - full copies of your repositories, on demand or automatic while GitDock is open.
- **LAN transfer** - pair two PCs with a short code and accept work from paired PCs without internet.

**ACCOUNTS**

- **Accounts** - sign in to GitHub (do this first). **Migrate account** - copy repositories from one GitHub
  account to another.

The small **Help** button next to the title shows the version and the first steps again.
## Running the current version

1. Install Git and GitHub CLI (GitDock offers to install them: *Accounts, Install tools*).
2. Double-click `Start GitDock.bat` (it launches `GitDock.ps1`).
3. Sign in on the *Accounts* page.

**Optional: install it.** Double-click `Install GitDock.bat` (or run `install.ps1`). It copies GitDock to
`%LOCALAPPDATA%\Programs\GitDock` and adds a Start-menu entry, with no administrator rights. To remove it, run
`install.ps1 -Uninstall`; your data in `%LOCALAPPDATA%\GitDock` is kept. Install again after an update to
replace the installed copy.

User data lives in `%LOCALAPPDATA%\GitDock`; migration reports in `Documents\GitDock Migrations`.
