# Working agreements

Keep a change to one deliverable. Check the [design](../design.md) and
[owner decisions](../architecture/decisions/owner-decisions.md) against the implementation and tests.
Plans describe intent, not approval to change behaviour. Raise a consequential conflict with the owner;
do not turn a guess into a decision. The [coding and data rules](../../AGENTS.md) apply to people and agents.

## Git

Use `gh` with GitHub (`origin`, `red-dot-camel/kenny`). `dev` is the integration branch.
The repository allows commits, pushes, feature/fix/docs PRs and merges **into `dev`** without
owner approval. A more restrictive session or agent instruction still applies, notably
[Copilot's confirmation step](../../.github/copilot-instructions.md).

Use the **Kennyban** GitHub Project owned by `red-dot-camel` as the implementation board:

- **Ready** — the owner moves an issue here when it is ready to implement.
- **In Progress** — the owner moves an issue here while implementation is active.
- **In Review** — the owner moves an issue here after its change is merged into `dev`.
- **Done** — the owner moves an issue here after deployment to production.

The owner controls board status. Agents and workers do not move issues between statuses. Start implementation
from issues in **Ready**, leave issues in **In Progress** or **In Review** alone unless the owner explicitly
reassigns or asks for work on them, and do not treat a merged issue or production release as complete until
the owner moves it to **Done**.

For a feature, redesign, migration or non-trivial fix:

1. **Issue.** Use `gh issue create` with a short imperative title, the problem, intended change and
   checkable acceptance criteria. A typo or broken link may skip the issue, not the branch or PR.
   Behaviour, configuration and deployment changes always need an issue.
2. **Linked branch.** Preserve uncommitted work. From an up-to-date `dev` (`git pull --ff-only origin dev`),
   run `gh issue develop <n> --base dev --name <type>/<n>-<slug> --checkout`.
   Use `feature`, `fix` or `docs` and a short lowercase slug, e.g. `feature/42-review-side-by-side`.
3. **Small commits.** Use an imperative English subject of at most 72 characters, a blank line, then
   what changed and why. Check the [definition of done](definition-of-done.md) before committing.
4. **Review.** Use `gh pr create --base dev --fill`. Explain what and why, list actual checks and gaps,
   and end with `Closes #<n>` for the linked issue. Review the full diff against the criteria, including
   failure paths, tests and private data. Address feedback on the same branch.
5. **Integrate.** Use `gh pr merge <pr> --merge --delete-branch`, then
   `git switch dev && git pull --ff-only origin dev`. Verify the merge and issue closure.

## Releases

`main` is for releases only. Opening the PR from `dev` and merging into `main` both require the owner.
This is a working rule, not enforced branch protection. Never push directly to `main` on GitHub,
force-push it or delete it. Set the [release version](../operations/releases.md#publishing-a-release)
on `dev`, dispatch the **Release** workflow to open or update the release PR, and verify the combined release locally.
The owner uses `gh pr merge <pr> --merge` **without**
`--delete-branch`. Squashing or rebasing loses the shared history and caused conflicts in later releases.

After a release merge, fast-forward the local branch and mirror it to the owner's Forgejo backup:

```bash
git switch main && git pull --ff-only origin main && git push local-backup main
```

`local-backup` is a mirror, not a PR target. Release PRs run a lightweight merge gate without rebuilding.
The push to `main` runs the single full build, tests the production image once and retains that tested artifact
for publication and stable promotion. The owner separately controls [release publication and production promotion](../operations/releases.md#publishing-a-release).

## Agent collaboration

Select local tests by [scope and risk](../testing/verification.md#choose-a-check); full validation
is mandatory at the release boundary, not after every implementation iteration. Review the diff
against the acceptance criteria. Developers may explicitly initiate AI assistance in their own
environment. To control costs, do not assign AI reviewers on GitHub or enable automatic review,
push reviews or bot follow-ups. Human review, CI, scanning and development tools are unaffected.

- Give parallel workers independent issues, linked branches and isolated worktrees. Serialize changes
  to the EF model snapshot; coordinate shared files, ports and the development database.
- Agree who publishes. A worker assigned publication stops after reporting its verified PR.
  In [Issue Fixer](../../.github/agents/issue-fixer.agent.md), workers **do not publish**:
  the coordinator reviews their diffs, gets approval and integrates one issue at a time.
- Follow active sessions, then their PRs. Send corrections only to a running or waiting worker;
  do not restart a finished session to recover a worktree removed after merge. Verify the PR commit
  on the target branch before cleaning up the worktree and archiving completed or stale-error chats.

## Documentation and evidence

Update the source of the changed fact and link to it elsewhere:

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
