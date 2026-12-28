---
name: release-kenny
description: Determine the next Kenny release version and run the one-build owner-approved release process.
---

# Release Kenny

Use this skill when starting or preparing a Kenny release.

## Version determination

Run:

```bash
python3 tools/release-version.py --revision origin/dev
```

The tool uses the latest reachable stable `v` tag and classifies commits since that tag:

- `BREAKING CHANGE`, breaking-footers or `type!:` commits propose a major bump.
- Conventional `feat:` commits propose a minor bump.
- Conventional `fix:`, `perf:`, `refactor:`, `docs:`, `test:`, `build:`, `ci:`, `chore:` and `style:` commits propose a patch bump.
- Unrecognized commits are conservatively treated as patch changes.
- With no commits, no bump is proposed.

Show the proposed version and commit summary before changing anything. Do not silently substitute the result:

- A breaking bump is consequential; confirm it even though it is the SemVer result.
- Pre-release releases require an explicit `-rc.1`, `-beta.1`, or similar suffix supplied by the owner.
- The workflow rejects a version that does not match `VERSION`.

Examples:

- Latest stable tag `v0.7.0`, `feat:` commit → propose `0.8.0`.
- Latest stable tag `v0.7.0`, only `fix:` commits → propose `0.7.1`.
- Latest stable tag `v0.7.0`, `feat!:` or `BREAKING CHANGE` → propose `1.0.0`.

## Release

1. Confirm the working tree is clean and `dev` is pushed.
2. Confirm the proposed version with the owner (a breaking or pre-release version must be passed explicitly).
3. Dispatch the one workflow and watch it:

   ```bash
   gh workflow run release.yml --ref dev            # version derived from commits
   gh workflow run release.yml --ref dev -f version=0.9.0-rc.1
   gh run watch
   ```

The single **Release** run bumps `VERSION` on `dev` if needed, merges `dev` into `main`, builds and tests that exact
commit once, tests the image on Docker Engine 24.0.2, publishes the same artifact to private GHCR, creates `v<version>`
at the merge commit and, for stable versions, squash-merges the infrastructure promotion PR. There is no release PR,
no owner approval and no backup step. Pre-release versions containing `-` are published but not promoted.

To retry, use *Re-run failed jobs* on that run; never rebuild or retest for publication.
