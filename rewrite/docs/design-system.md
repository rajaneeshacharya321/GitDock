# Design system

Look, layout, wording and UX rules. The goal: a beginner on a first day can use it, and it looks like a
finished product, not default grey Fluent.

## Look

**Tokens** (one resource file `Design/Tokens.axaml`; never hard-code colours in a page):

| Token | Dark | Light |
|---|---|---|
| `Bg` | `#11151D` | `#F4F6FA` |
| `Panel` (cards, sidebar) | `#1B212D` | `#FFFFFF` |
| `Input` | `#242B3A` | `#EEF1F6` |
| `Accent` | `#4285F4` | `#2F6FDB` |
| `Ok` | `#58CC82` | `#2E9E5B` |
| `Warn` | `#F0BE50` | `#C28A12` |
| `Error` | `#F06060` | `#D64545` |
| `TextMuted` | 65 % of text colour | same |

Spacing scale 4 / 8 / 12 / 16 / 24. Corner radius 8 on cards, 6 on inputs and buttons. One typeface
(system UI font). Page titles 20, card titles 14 semibold, body 13.

**Components** (styles in `Design/Styles.axaml`):
Card (panel, radius, 16 padding, optional title) - primary / secondary / danger button - nav item (icon +
label, accent fill and white text when active, hover tint) - badge (Ok/Warn/Error/Muted pill) - toast
(bottom right, auto-hide 5 s, Error stays) - empty state (icon, one sentence, one button) - busy bar (thin
indeterminate bar under the title row) - step strip (5 steps with pending/running/done/failed).

## Layout

- **Shell:** sidebar left (sections WORK, GITHUB, TEAM, ACCOUNTS), top project bar (project picker, Add
  folder, Add ZIP, Remove, account chip), page area, bottom log strip (Copy log, and on Commit & Build
  APK folder / Install APK). Tools line under the sidebar title.
- **Window is resizable.** No fixed widths like `Width="520"`; use `MinWidth`, `*` columns, `MaxWidth`
  only for readable text blocks. Pages scroll vertically when needed.
- **Pages** are stacks of Cards. A page that lists things is: toolbar (buttons + filter) over a table over
  a one-line hint. Tables have real columns, coloured status badges, right-click menu with the same
  actions as the toolbar.
- **Order of controls** inside a card follows the order of the task, left to right, top to bottom; the
  one primary action per card is the accent button.

## Wording (plain words)

Buttons are verbs a beginner understands; the Git word goes in the tooltip, not the label.

| Say | Not | Tooltip may mention |
|---|---|---|
| Start a task | Create branch | branch `task/<name>` |
| Send for review | Push and open PR | push, pull request |
| Get latest | Pull / merge | fetch, merge, autostash |
| Back to the shared version | Checkout staging | checkout |
| Save my changes | Commit | commit |
| Request | Pull request | |
| Shared version / staging | Branch, remote | |
| Waiting / Approved / Changes requested / Draft | OPEN / APPROVED ... | |
| Safety rules | Branch protection | |

- **Every control has a tooltip** (what it does, what it will change, what it needs). A UI test enforces
  it.
- **No "Advanced mode".** All options stay visible; tooltips teach the words.
- Messages say what happened, why, and what to do next, in one or two sentences. Never show a raw
  exception or stack trace; the log has the details.
- Language: English; strings live in one place per page (a `Texts` class) so translation is possible later.

## Danger levels (destructive or outward-facing actions)

| Level | Examples | Dialog |
|---|---|---|
| 0 read-only | list, refresh, read changes | none |
| 1 changes local state, easy to undo | start task, get latest, stash, checkout | none, or a short confirm if unsent changes are involved |
| 2 changes GitHub or loses local work | send for review, approve, merge PR, promote, push tags, apply rules, remove person, release | Yes/No dialog naming the exact thing ("Approve #12 'Fix login'?"), button text is the verb |
| 3 hard to undo | reset hard, delete repo, delete release + tag, transfer ownership, overwrite on migrate | type the name or the word (`RESET`, full repo name) before the button enables; safety branch or backup first where possible |

Destructive buttons use the danger style. A refusal (wrong role, shared branch, free-plan limit) is a
disabled button plus a tooltip, or a plain message, never a crash.

## Glossary (use these words in the UI)

| Word | Meaning shown to the user |
|---|---|
| Task | your own working copy of the project (a branch) |
| Request | a proposal to add your task to the shared version (pull request) |
| Shared version | the branch everyone's work joins: `staging` (or the default branch) |
| Production | the `main` branch / newest release |
| Review | someone reads your request and approves it or asks for changes |
| Safety rules | GitHub settings that stop one person breaking the project |
| Role | Intern, Developer, Lead, Admin (see `roles-and-rules.md`) |
| Work file | a task saved as one file to send without internet (git bundle) |

## Accessibility

Contrast at least 4.5:1 for text; never colour alone (badges also carry text); every control reachable
by keyboard; Enter triggers the primary action of a dialog, Esc cancels.
