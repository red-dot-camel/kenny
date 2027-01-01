# Working agreements

The [Trust Contract](trust-contract.md) sets what every change must preserve.
Keep a change to one deliverable. Check the [design](../design.md) and
[owner decisions](../architecture/decisions/owner-decisions.md) against the implementation and tests.
Plans describe intent, not approval to change behaviour. Raise a consequential conflict with the owner;
do not turn a guess into a decision. The [coding and data rules](../../AGENTS.md) apply to people and agents.

## Planning with Kennyban

Use [Kennyban](https://github.com/users/red-dot-camel/projects/1) to coordinate GitHub issues. Create an
`epic`-labelled parent issue when an outcome needs multiple deliverables; give it a finite outcome, completion
criteria and linked sub-issues. Permanent commitments, such as the Trust Contract, belong in their owning documents,
not in an always-open epic. A work issue has one deliverable and may be linked to an epic without requiring one.
Use `trust:T1` through `trust:T10` labels for affected guarantees across epics; labels do not replace the required
failure modes or evidence. The [issue templates](../../.github/ISSUE_TEMPLATE/) prompt for these details; the same
rules apply when creating issues through `gh`.

Close an epic when its outcome and acceptance criteria are met, or remaining work has an authorized, recorded
deferral with its risk and follow-up. Link evidence and state its limits. A closed issue is not proof that its
original goal was achieved: it may have been deferred or become inapplicable. Keep dated assessments as records,
not live dashboards.

- **Backlog:** unselected work or work awaiting a prerequisite. **Ready:** scoped work with checkable criteria and
  no known blocker. **In progress:** actively owned work. **In review:** work awaiting review. **Done:** closed work;
  check the issue for the closure outcome.
- Use the **Blocked** field for an owner decision, dependency or other impediment; record details in the issue and
  clear the field when resolved. It does not replace the work stage.
- Use P0 for a confirmed Trust Contract violation, P1 for selected hardening and P2 for other work. Priorities do
  not grant release approval. Order work within a priority as appropriate.
- Aim for one active work issue per worker. Epics do not count against this limit: an epic may remain In progress
  after delivery has started even if no child is currently active. Review epic progress, blockers and the Ready
  queue weekly.

Kennyban auto-added a synthetic repository issue to Backlog in the [automation check](https://github.com/red-dot-camel/kenny/issues/445).
In that check, moving it to Done closed it, and closing it moved the card to Done. Do not move an issue to Done
before its work is complete or an authorized deferral is recorded. Confirm new issues appear on the board and add
them if needed; the check did not establish the auto-add filter or test pull-request and sub-issue automation.

## Git

Use `gh` with GitHub (`origin`, `red-dot-camel/kenny`). `dev` is the integration branch.
The repository allows commits, pushes, feature/fix/docs PRs and merges **into `dev`** without
owner approval. A more restrictive session or agent instruction still applies, notably
[Copilot's confirmation step](../../.github/copilot-instructions.md).

For a feature, redesign, migration or non-trivial fix:

1. **Issue.** Use `gh issue create` with a short imperative title, the problem, intended change and
   checkable acceptance criteria. For a [significant change](trust-contract.md#applying-the-contract) add the affected
   guarantees, failure modes and planned evidence. A typo or broken link may skip the issue, not the branch or PR.
   Behaviour, configuration and deployment changes always need an issue.
2. **Linked branch.** Preserve uncommitted work. From an up-to-date `dev` (`git pull --ff-only origin dev`),
   run `gh issue develop <n> --base dev --name <type>/<n>-<slug> --checkout`.
   Use `feature`, `fix` or `docs` and a short lowercase slug, e.g. `feature/42-review-side-by-side`.
3. **Small commits.** Use an imperative English subject of at most 72 characters, a blank line, then
   what changed and why. Check the [definition of done](definition-of-done.md) before committing.
4. **Review.** Use `gh pr create --base dev --fill`. Explain what and why, list actual checks and gaps,
   and end with `Closes #<n>` for the linked issue. Review the full diff against the criteria and in the
   [contract's order](trust-contract.md#applying-the-contract), including failure paths, tests and private data. Address feedback on the same branch.
5. **Integrate.** Use `gh pr merge <pr> --merge --delete-branch`, then
   `git switch dev && git pull --ff-only origin dev`. Verify the merge and issue closure.

## Releases

A confirmed [Trust Contract](trust-contract.md#applying-the-contract) violation blocks the release of the affected functionality.

`main` is for releases only. Opening the PR from `dev` and merging into `main` both require the owner.
This is a working rule, not enforced branch protection. Never push directly to `main` on GitHub,
force-push it or delete it. Set the [release version](../operations/releases.md#publishing-a-release)
on `dev`, open the `dev` to `main` PR and verify the combined release locally. The owner establishes the recovery point,
merges, then dispatches **Release** on `main` with the recovery point. The workflow never merges.
The owner uses `gh pr merge <pr> --merge` **without**
`--delete-branch`. Squashing or rebasing loses the shared history and caused conflicts in later releases.

After a release merge, fast-forward the local branch and mirror it to the owner's Forgejo backup:

```bash
git switch main && git pull --ff-only origin main && git push local-backup main
```

`local-backup` is a mirror, not a PR target. Release PRs run a lightweight merge gate without rebuilding.
The push to `main` runs the single full build, runs the Full test profile on that exact commit, tests the production image once and retains that tested artifact
for publication and stable promotion. The owner separately controls [release publication and production promotion](../operations/releases.md#publishing-a-release).

## Agent collaboration

Select local tests by [scope and risk](../testing/verification.md#choose-a-check) and run them by the
[test profiles](../testing/verification.md#test-profiles): targeted tests during implementation, the Essential profile
(`tools/test.sh essential`) before completing a task, and the extended tests (`--also <Namespace>`) of the subsystems you
changed. The Full profile (`tools/test.sh full`) is mandatory at the release boundary, not after every implementation iteration.
Always report which profile ran and its outcome; an Essential pass is never comprehensive validation. Review the diff
against the acceptance criteria. Developers may explicitly initiate AI assistance in their own
environment. To control costs, do not assign AI reviewers on GitHub or enable automatic review,
push reviews or bot follow-ups. Human review, CI, scanning and development tools are unaffected.

- Give parallel workers independent issues, linked branches and isolated worktrees. Serialize changes
  to the EF model snapshot; coordinate shared files, ports and the development database.
- Agree who publishes. A worker assigned publication stops after reporting its verified PR.
  Otherwise workers **do not publish**: the coordinator reviews their diffs, gets approval
  and integrates one issue at a time.
- Follow active sessions, then their PRs. Send corrections only to a running or waiting worker;
  do not restart a finished session to recover a worktree removed after merge. Verify the PR commit
  on the target branch before cleaning up the worktree and archiving completed or stale-error chats.

## Documentation and evidence

Update the source of the changed fact and link to it elsewhere:

- Guarantees to users: [Trust Contract](trust-contract.md), changed only by the owner. How far they are proven:
  [trust assessment](trust-assessment.md).
- Behaviour and app settings: [design](../design.md). Owner-approved changes to a decision:
  [decision record](../architecture/decisions/owner-decisions.md). Component boundaries: [overview](../architecture/overview.md).
- Workstation setup: [development](../development.md). Test selection, fixtures and checks:
  [verification](../testing/verification.md). Access, data handling or external calls: [security](../security/access-and-data.md).
- Export, import and the archive format: [portable archive](../portable-archive.md).
- Image and schema contract: [deployment](../deployment.md). Delivery and operation:
  [releases](../operations/releases.md) and [NAS runbook](../operations/nas.md).
  Keep [README](../../README.md) current for status, deployment pointers and repository layout.

Report observations, not assumptions: a fake scanner is not a hardware check, a published image is
not a deployment, and a local restore is not a NAS rehearsal. Only the owner authorizes production
access, cutover and changes to spending or retention limits.
