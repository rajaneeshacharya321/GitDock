# The pipeline board (specification for the rewrite)

Source: Phase 4 of the PowerShell app (`Refresh-Pipeline`, `Pipe-IsLead`, the Promote and Undo release buttons).
Code: `src/GitDock.Core/Pipeline.cs`. Tests: `tests/GitDock.Core.Tests/PipelineTests.cs`.

## The five stages (left to right)

| Stage | Big value | Line under it |
|---|---|---|
| Working | `task/*` branches on GitHub without an open request (case ignored) + draft requests | task(s) started, not sent for review yet |
| In review | open requests that are not drafts | request(s) waiting for approval |
| Staging | commits on staging not in the default branch (`compare/<default>...staging`, `ahead_by`) | approved change(s) on staging, not in <default> yet |
| Testing | newest Actions run on staging (default branch when there is no staging): Running / Passing / Failing / the conclusion's own word | <workflow> on <branch>, <yyyy-MM-dd HH:mm local> |
| Production | newest release tag, else the first 7 characters of the newest commit on the default branch | latest release, <date>. On <default>: <first line of the commit message> |

Colours: Passing good, Failing bad, Running or any other conclusion a warning, everything else neutral.

When something cannot be read the board still shows the rest: no staging → "No staging branch yet. Create it on
the Club setup page."; no comparison → "Could not compare staging with <default>."; no run → "No tests"; nothing on
the default branch → "Could not read <default>.". Failing to list requests or branches counts them as 0 and adds a
note (the PowerShell app wrote it to the log). A project GitHub will not show at all is an error.

## Promote to production

Only for club projects (owner is an organization) and only for Leads (active member of `club-leads`). Refuses when
there is no staging branch or staging has nothing new (when GitHub cannot compare, it goes ahead). An open release
request (staging into the default branch) is reported instead of opening a second one. After a confirmation it
opens "Release yyyy-MM-dd" with the body "Promote staging to production. Opened with GitDock by <login>.". It still
needs the approvals the club rules ask for before it goes live.

## Still to port

- **Undo release**: find the newest merged release request, refuse a duplicate "Undo <title>" request, and open a
  request that reverts it.
