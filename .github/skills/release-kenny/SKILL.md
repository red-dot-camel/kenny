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

## Prepare the release

The skill does not bypass review or merge permissions.

1. Confirm the working tree is clean and switch to an up-to-date `dev`.
2. Confirm the proposed version with the owner.
3. Create the release version change on a normal feature branch, issue and PR when repository procedure requires it.
4. Update `VERSION` to the confirmed version without `v`, commit it, push it, and merge it into `dev`.
5. Dispatch **Release** from `dev`:

   ```text
   version=0.8.0
   ```

   The workflow verifies the version matches `VERSION` and that dev is ahead of main.

6. The workflow creates or updates one owner-reviewed `dev` → `main` release PR.
7. Obtain the owner merge approval for that release PR.

## Unattended work after merge approval

After the owner merges `dev` into `main`, the push to `main` must:

- Run one full build and test gate.
- Build one production OCI image.
- Test the image in Docker Engine 24.0.2.
- Retain that exact tested image artifact.
- Publish the same artifact to private GHCR.
- Create `v<version>` at the exact merge commit.

Stable releases then create an infrastructure PR for `omnom-infrastructure` and Doco-CD promotion.
Pre-release versions containing `-` are published but not promoted.

The skill must not rebuild or retest for publication or retry. Existing promotion safeguards remain authoritative:
immutable digests, exact revision checks, private-package checks and infrastructure review rules.
