# CI, releases and production promotion

## GitHub Actions

| Workflow | Runs on | Does |
| --- | --- | --- |
| [ci.yml](../../.github/workflows/ci.yml) | Pull requests, except changes confined to `**/*.md`, `docs/**` and `.vscode/**` | Calls `build.yml`: full for `main`, fast otherwise. Publishes nothing. |
| [publish.yml](../../.github/workflows/publish.yml) | Published GitHub release | Checks tag and commit, calls `build.yml`, publishes the tested image, then proposes stable releases in an infrastructure PR. |
| [build.yml](../../.github/workflows/build.yml) | Called by the two above | Builds the solution, installs OCR/PDF tools and runs .NET tests with `KENNY_LIVE_MISTRAL=0`. A full run also builds and [tests the image](../deployment.md#testing-the-image). |

Pushes alone do not trigger CI. Fast runs normally exclude the `Kenny.Tests.Data` namespace and
live class. Changed paths can enable the full .NET test project and Docker availability check,
and separately the Python release-promotion tests. Full runs enable both. The exact selectors
live in `build.yml`; [local verification](../testing/verification.md) targets the area changed.

Only GitHub-hosted runners are used. The built-in `GITHUB_TOKEN` reads Kenny; only the publishing
job has `packages: write`. Promotion uses `packages: read` and a short-lived infrastructure-only
GitHub App token. Actions are pinned to full commit SHAs with a version comment. To update a pin,
take the SHA from the action's repository: `gh api repos/actions/checkout/commits/<tag> --jq .sha`.
Release images are built without a layer cache, with current packages.

## Publishing a release

The owner publishes a GitHub release with a semantic version tag such as `v0.1.0` or `v0.2.0-rc.1`
on a commit on `main`. The workflow checks both before building.

1. Wait for the release PR checks and follow the [owner-controlled merge and backup](../engineering/working-agreements.md#releases).
   There is no post-merge CI run.
2. Publish the new version (replace the example version and title), then watch the corresponding run:

   ```bash
   gh release create v0.1.0 --target main --title "Kenny 0.1.0" --generate-notes
   sleep 10    # until the run exists
   gh run watch "$(gh run list --workflow publish.yml --limit 1 --json databaseId --jq '.[0].databaseId')"
   ```

3. Check the image digest in the run summary. After the private-package check, stable releases
   can propose that digest in an infrastructure PR. A GitHub pre-release flag **or** a version
   suffix excludes promotion, not publication.
4. Review the infrastructure PR's **current head**, [back up production](nas.md#backup-and-restore),
   then have the owner approve and merge it when ready. Doco-CD deploys only after the infrastructure
   default branch changes. Kenny's workflow never merges that PR or connects to the NAS.

The image is tagged with the version (`0.1.0`) and commit (`sha-<full SHA>`); there is no `latest`.
The publisher refuses to overwrite a version. Fix a bad release with a new version. The commit
tag can move if the same commit is released again. Only the digest is immutable.

If publishing fails, use *Re-run failed jobs* within a day to reuse the tested image artifact.
After expiry a rebuild is necessary. *Re-run all jobs* also rebuilds and can produce a different
digest that cannot replace an existing version. If only promotion fails, *Re-run failed jobs*
reuses the successful publisher's digest without rebuilding or resolving a mutable tag.

The workflow copies the image tested on Docker Engine 24.0.2 byte for byte to GHCR.
To check the published manifest after signing in to GHCR, replace `<digest>` with the hex digest:

```bash
skopeo inspect --raw 'docker://ghcr.io/red-dot-camel/kenny@sha256:<digest>' | jq '{mediaType, layers: [.layers[].mediaType]}'
```

Expect `application/vnd.oci.image.manifest.v1+json` and only `…tar+gzip` layers.

### Checking that the package is private

Package visibility is separate from repository visibility. The workflow checks anonymous access
**after** publication, so a failed check does not unpublish the image. To check it yourself:

```bash
curl -s -o /dev/null -w '%{http_code}\n' 'https://ghcr.io/token?service=ghcr.io&scope=repository:red-dot-camel/kenny:pull'
```

`401` or `403` means anonymous access is refused. With `200`, check for public access immediately.
The package page (GitHub → profile → *Packages* → `kenny`) must show *Private*, and *Package settings*
must list only `kenny` and intended accounts. With `read:packages` (`gh auth refresh -s read:packages`):

```bash
gh api user/packages/container/kenny --jq .visibility    # private
```

Doco-CD needs its own classic personal access token with only `read:packages` on the NAS.
Keep it out of Git and GitHub Actions.

### Production promotion setup

[tools/promote-release.py](../../tools/promote-release.py) changes only the shared Kenny image
scalar in `red-dot-camel/omnom-infrastructure`'s `kenny/compose.yml` for both app and migrator.
Pinned PyYAML locates the scalar; the script does not reserialize the YAML. Comments, anchors,
database pins, secret references, settings, quoting and line endings outside it stay byte-for-byte
unchanged. Ambiguous, unpinned or unshared images fail closed. Compose validates the result with
`config --no-env-resolution --quiet` before any push, without reading NAS secret or service env
files, pulling images, running containers or printing private configuration.

1. Register a dedicated GitHub App owned by `red-dot-camel`. Disable webhooks. No callback, webhook
   secret, organization permissions or account permissions are needed.
2. Grant only these **repository permissions**:

   | Permission | Access | Reason |
   | --- | --- | --- |
   | Contents | Read and write | Read Compose and update the reserved branch |
   | Pull requests | Read and write | Find, create and update the review-only PR |
   | Metadata | Read (implicit) | Find the infrastructure default branch |

   Install the App on **only** `red-dot-camel/omnom-infrastructure` using *Only select repositories*.
   Do not grant Actions, Workflows, Administration, Secrets or Packages permissions. Contents
   permissions cannot be limited to a path; the script, reserved branch and owner review narrow the edit.
3. Generate an App private key. In **Kenny's** repository settings under *Secrets and variables → Actions*,
   set `KENNY_PROMOTION_APP_CLIENT_ID` to the client ID, not the installation ID, and
   `KENNY_PROMOTION_APP_PRIVATE_KEY` to the complete PEM key. Use the settings UI or
   `gh secret set KENNY_PROMOTION_APP_PRIVATE_KEY < /secure/path/app.pem`. Never put the key in Git or logs.
   Rotate and revoke keys through App settings. The token action requests only the two write permissions
   above for one repository and revokes the short-lived token when the job ends.
4. Reserve `promote/kenny-production` in the infrastructure repository. The PR targets its default
   branch. Where repository rules permit, restrict App pushes to the reserved branch. Never give it a
   default-branch bypass. Keep auto-merge disabled and require owner review of the current head.
5. On an owner-approved stable release, check the summary and infrastructure PR: one changed file,
   one image scalar, release version, source commit, exact published digest and release URL.
   Missing setup fails only promotion; the published image remains available.
   [Synthetic regression tests](../testing/verification.md#script-and-image-checks) need no live release.

### Retry and ordering safeguards

Publishing and promotion share one serialized workflow. Retries reuse the reserved branch and at most
one open PR, including when a push succeeded but PR creation failed. If infrastructure changed, retry
starts from the latest default branch and reapplies only the image scalar. A lease refuses concurrent
promotion-branch changes; a default-branch change detected before push requires another retry.

The script reads version labels for the current production and promotion images through authenticated
GHCR access, including the original digest-only v0.1.0 pin. It skips lower versions (numeric ordering,
so `0.10.0` follows `0.9.0`) and rejects equal versions with different digests. An already-deployed
digest is a no-op. A retry does not reopen a PR closed without merging for that release. A newer release
updates the same open PR. These safeguards do not cover manual pin edits, reopening old PRs or merging
an outdated head.
