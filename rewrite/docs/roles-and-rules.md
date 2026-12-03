# Roles and rules (specification for the rewrite)

Source: the README role table and the Phase 1 to 4 behaviour of the PowerShell app.
Code: `src/GitDock.Core/Roles.cs`. Tests: `tests/GitDock.Core.Tests/RolePolicyTests.cs`.

## Roles

| Role      | GitHub placement                                   | Can do in GitDock                                         |
|-----------|----------------------------------------------------|-----------------------------------------------------------|
| Intern    | team `club-interns`                                | work on own branches, send work for review               |
| Developer | team `club-developers`                             | the above, plus review and approve others' work           |
| Lead      | team `club-leads`                                  | the above, plus Promote (staging -> main) and Undo release |
| Admin     | organization owner, also placed in `club-leads`    | the above, plus people, roles and safety rules            |

A higher role can do everything a lower one can. A person's role is the highest club team they belong to;
an organization owner is always Admin; a person in no club team has no role.

## Important facts learned in testing

- GitHub has only two organization roles, Owner and Member. All owners are equal: one owner can demote
  another. GitHub only refuses to demote the last owner. Keep the Admin role for one or two trusted people.
- GitDock does not decide permissions by itself. It acts as the signed-in GitHub account, and GitHub refuses
  anything that account may not do.

## Safety rules applied on GitHub (Phase 1)

- Changes to `staging` need an approval.
- Changes to `main` need an approval.
- Nobody can force-push or delete these branches.
- Only Developers and Leads can approve (not Interns).
- Optional: the rules apply to admins too (off by default).

Known limits: protection rules on private repositories need a paid GitHub plan. Approval on `main` currently
accepts Developers and Leads; Lead-only approval needs GitHub's required-reviewers feature (to be verified),
so Promote is limited to Leads inside the app.
