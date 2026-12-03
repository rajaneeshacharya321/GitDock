# The task cycle (specification for the rewrite)

Source: Phase 2 "Simple flow" of the PowerShell app (`Flow-*` functions and the four buttons).
Code so far: `src/GitDock.Core/TaskRules.cs`. Tests: `tests/GitDock.Core.Tests/TaskRulesTests.cs`.

## The four actions

1. **Start a task.** Fetch from GitHub, pick the base branch, create the person's own branch
   `task/<their words>` from `origin/<base>` (no tracking). Unsent changes come along after a confirmation.
2. **Send for review.** Save changes (secret and size checks first), push the task branch, open a pull request
   into the base branch. If the task already has an open request, update it instead of making a second one.
   Refuse to run on a shared branch. Refuse when the task has no changes compared with the base.
3. **Get latest.** Fetch. On a task branch: merge the latest base branch into it (cancel cleanly on a conflict).
   On the shared branch: fast-forward only. Unsent changes are set aside and put back (autostash).
4. **Back to the shared version.** Switch back to the base branch once the work is sent.

GitDock never pushes to `main` or `staging`; approval depends on the safety rules set on GitHub.

## Rules now in Core (pure functions, tested)

- **Slug**: lower case, letters and digits only, single dashes, at most 40 characters, no leading or trailing
  dash. Nothing usable left: empty.
- **Task branch name**: `task/<slug>`. Empty slug: `task/task-yyyyMMdd-HHmm`. A taken name gets `-2`, `-3`, ...
  (checked against local and remote branches).
- **Base branch**: `staging` if it exists on GitHub; else what the remote's HEAD points to; else `main`, then
  `master`, if they exist; else the default branch GitHub reports; else `main`.
- **Shared branches** (refused for sending work): the base branch itself, and `main`, `master`, `staging`,
  `develop` (case ignored).

- **Status card** (`FlowStatus`): the branch line ("Your task: ..." or "You are on: ... (the shared version)"),
  where reviewed work is collected, how many files are not sent yet, and "Compared with <base>: N of yours not
  in it yet, M new from others." (left out when this computer does not know the base on GitHub). "Back to
  <base>" is off when already on the base.

- **Send for review** (`TaskFlow.SendForReview`): refuses when not on a branch, on a shared branch, without a
  title, or when GitHub has no base branch. Then collects all changes and checks them (`SendChecks`): files over
  95 MB stop it (changes un-collected); files that look like secrets (`.env`, `.env.*`, `id_rsa`, `id_ed25519`,
  `*.pem`, `*.pfx`, `*.p12`, any folder, any case) are shown for confirmation, and "no" stops without saving.
  Saves with the title as the message, refuses when nothing is ahead of the base, pushes, then updates the open
  request for the branch or opens a new one (a failed lookup opens a new one).

## Still to specify and port

- Nothing left in Core for the four actions: Start a task, Get latest and Back are in `GitActions`, Send for
  review is in `TaskFlow`, all tested against a temporary local repository. Next: the window (UI project).
