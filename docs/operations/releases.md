# CI, releases and production promotion

## GitHub Actions

| Workflow | Runs on | Does |
| --- | --- | --- |
| [ci.yml](../../.github/workflows/ci.yml) | Pull requests into `dev` or `main` | Chooses the validation for `dev` PRs and calls `build.yml`; `main` PRs use a merge gate. Both end in one gate check and publish nothing. |
| [release.yml](../../.github/workflows/release.yml) | Manual dispatch on `main` after the owner merge | Verifies the exact `main` commit, a stated recovery point and `VERSION`, then builds, publishes and promotes. It never merges or pushes. |
| [build.yml](../../.github/workflows/build.yml) | Called by `ci.yml` or `release.yml`; manual on `dev` | Builds once, formats without restore and tests without rebuilding through `tools/test.sh` ([test profiles](../testing/verification.md#test-profiles)). `full` includes workflow lint, Python tests and the [production image tests](../deployment.md#testing-the-image). |
| [runner-smoke-test.yml](../../.github/workflows/runner-smoke-test.yml) | Manual on `dev` | Runner diagnosis: isolated cold restore, disposable Docker/PostgreSQL and synthetic OCR probes. Not an application gate. |

### Pull request gates

Feature branch pushes run nothing; validate locally while developing, and CI runs once the pull request exists.
Both build jobs run on the self-hosted `omnombuild` runner, one at a time, and newer pushes cancel superseded PR runs.

| Trigger / change | Before #244 | Now |
| --- | --- | --- |
| Push to feature branch | No push build | Unchanged. Updates to an open PR run PR CI once; newer runs cancel older ones for that PR. |
| Push to `dev` (merged PR) | No push build | `Build and test` runs the **Essential** profile, format and build on the merged commit; no image. The PR already ran what its change needed, so the same commit is not run through Full again. |
| `dev` PR, repository prose or agent instructions | Skip build for any `.md` | `docs`: no application/image job. Only known non-runtime documentation qualifies. |
| `dev` PR, About page/date presentation | Whole solution suite | `display`: build, format, xUnit display and bUnit regressions. No Docker or OCR. |
| `dev` PR, shipped help Markdown | Incorrectly skipped as prose | `help`: build, format, catalog and web/DB help regressions. No image or OCR. |
| `dev` PR, localized catalogs or mixed display/help edits | Whole solution suite | `ui-copy`: localization, help, display and AI settings/usage tests together, including German/English resources and request culture. |
| `dev` PR, known application logic or a presentation change mixed with it | Full .NET, Python and workflow lint | `solution`: build, format, the **Essential** profile and the extended tests of the touched areas (`tools/test.sh essential --also <areas>`, areas from `python3 tools/ci_scope.py --namespaces`); the **Full** profile when a change maps to no namespace (shared test helpers, `Documents`). |
| `dev` PR, schema/shared build inputs, containers, workflow/tool edits or unknown impact | Image only for a matched path; otherwise solution only | `full`: the **Full** profile plus Python, workflow lint and production image compatibility, migration and private-file checks. Shared infrastructure gets the broadest validation here. |
| `main` PR / `main` push | Merge gate / one full release build plus retained image | The PR gate validates the full classified change without rebuilding. The exact merge commit is built, tested with the **Full** profile and retained once by the release run from `main`. A failing test stops the image, publication and promotion; no Essential run can stand in for it. |
| Manual `Build and test` on `dev` | Full | **Full** by default (`gh workflow run build.yml --ref dev`), or Essential with `-f profile=essential`. Never release-eligible. |
| Stable or pre-release publication | Publish the tested main artifact | The push-to-main release run creates the release and promotes stable releases. Manual retries reuse the exact artifact and never rebuild or retest. |
| Manual runner smoke / schedule | Manual only / none | Unchanged. No automatic retry or nightly repetition. |

The [selector](../../tools/ci_scope.py) uses both sides of renames in the tested merge diff. Add a narrow
case only with an identified test boundary. An empty or unreadable diff gets full validation; a failed
classifier, untrusted fork, missing mandatory test result or missing mandatory image fails the gate.
Only the explicitly classified documentation skip counts as success without tests. The stable check
names are `Dev gate` and `Release gate`; require only the corresponding gate if enabling protection.
At the #244 audit neither branch had required checks. Release publication is independently gated even
without a branch rule. The image job cannot start until the solution job reports success.

**Cost baseline.** In [a dev PR](https://github.com/red-dot-camel/kenny/actions/runs/52012789870)
CI took 7m55s: build 56s, format 75s, .NET tests 308s. In the [release PR](https://github.com/red-dot-camel/kenny/actions/runs/52017437941)
CI took 13m56s, including image build 171s and image validation 163s. The
[main run](https://github.com/red-dot-camel/kenny/actions/runs/52019064408) took 14m46s (64s to retain
the tested image). On the workstation the no-build display/help/combined UI selections took
2.6s/18.2s/20.6s (8/24/51 tests), versus 5m03s for all 898 mandatory cases. Holding
build/format constant, estimate **about five minutes saved per display PR**; not a runner benchmark
or a project-wide percentage. Shipped help deliberately gains checks rather than saving time.
Most recent features crossed high-risk boundaries. No equivalent substitute was found for the database
template tests, OCR pipeline, portable archive round trip or Engine 24 image rehearsal. Browser install
checks are manual. Keep a single runner slot (smoke run: 4 CPUs, 7.7 GiB); reuse tier-separated NuGet
packages, not PR binaries or image layers in release builds. The historical `trial.yml` has no workflow
file on either integration branch and is not a current gate.

**GitHub AI review.** Kenny is personal-account owned. The review-only `Copilot review for default
branch` ruleset was disabled in #244; do not re-enable it. There is no repository review workflow,
CODEOWNERS assignment, required AI approval or review webhook. The historical dynamic Copilot workflow
is not itself an automatic trigger. Do not disable unrelated Copilot features. When auditing, check
**Settings → Rules → Rulesets**, **Branches**, **Webhooks**, and **Settings → Integrations → GitHub Apps**.
For an installed reviewer, configure its Kenny-specific automatic review, update and retry settings
off (or remove Kenny from that review integration). Account installations are not exhaustively
enumerated by the repository API. Each contributor must also check **profile → Copilot settings →
Code review → Automatic Copilot code review** is off; personal settings are independent of rulesets.

Intentionally deferred until the runner is profiled, as scheduled or on-demand workflows: dependency vulnerability
audit (restore already audits and fails on advisories), large synthetic document batches and extended OCR,
browser regression (there is no automated browser suite yet), performance and search benchmarks, and live-API tests
(never in CI).

### Runner trust

`omnombuild` is trusted infrastructure: Docker access is administrative control of the runner VM, and pull request
code from this repository runs as the same account that builds `main`. Workflows therefore skip forks, avoid
`pull_request_target`, keep separate NuGet caches for PR and `main` builds and remove job leftovers on every run.
YAML cannot enforce the rest, because a pull request can edit the workflow. In the repository settings, require approval
for workflow runs from forks and outside collaborators, keep approval for Copilot-agent workflow runs, and limit the
runner group to this repository. Untrusted code needs a separate runner or VM.

The built-in `GITHUB_TOKEN` reads Kenny; only the publishing
job has `packages: write`. Promotion uses `packages: read` and a short-lived infrastructure-only
GitHub App token. Actions are pinned to full commit SHAs with a version comment. To update a pin,
take the SHA from the action's repository: `gh api repos/actions/checkout/commits/<tag> --jq .sha`.
Release images are built without a layer cache, with current packages.

## Publishing a release

First check that no [release blocker](../engineering/trust-contract.md#applying-the-contract) is open for what you are about to release.
For releases under [decision 34](../architecture/decisions/owner-decisions.md), the owner creates and merges the
`dev` to `main` PR and establishes the required recovery point before dispatching a release for `main`. Do not use
or re-enable an automatic `dev` to `main` merge.

[release.yml](../../.github/workflows/release.yml) only runs on `main`. It refuses a dispatch from any other branch,
without a stated recovery point, when `main` has moved since the dispatch, when `VERSION` is not a semantic version
or when `v<version>` already exists. Preview the next version, derived from the commits since the latest stable tag,
and set it in `VERSION` on `dev` before opening the release PR:

```bash
git fetch origin --tags && python3 tools/release-version.py --revision origin/dev
```

A `BREAKING CHANGE` or `type!:` commit proposes a major bump, `feat:` a minor bump and anything else a patch;
without commits there is no bump. Confirm a breaking or pre-release version with the owner. Start from a clean
working tree with `dev` pushed.

[VERSION](../../VERSION) holds the version without `v`, such as `0.4.1` or `0.5.0-rc.1`; a `dev` change sets it before the release PR.
The build bakes it into the image and the GitHub release tag matches it with a leading `v`.
Publication cannot substitute an image from another commit or version.
**Release** calls *Build and test* once; `build.yml` has no push trigger of its own.
Do not use a separate release orchestration workflow or a workflow dispatch to create a publishable image.

1. Set `VERSION` on `dev` through a PR, confirm `dev` is green and create a PR from `dev` to `main`.
2. Establish the required backup or recovery point, and merge the PR personally on GitHub.
3. Dispatch **Release** on `main` (`gh workflow run release.yml --ref main -f recovery_point='<backup name and time>'`)
   while `main` is still at the merge commit. The recovery point is required and recorded in the run summary. The
   optional `version` input must equal `VERSION`; it only double-checks a breaking release or pre-release.
4. The run builds that exact commit once (tests, image, Docker Engine 24.0.2 image tests), copies the tested
   OCI artifact byte for byte to GHCR, checks the package is private, creates `v<version>` at the merge SHA and,
   for stable releases, opens and squash-merges the infrastructure PR.
5. Doco-CD deploys only after the owner approves the infrastructure change. Kenny's workflow never connects to the NAS.

The image is tagged with the version (`0.1.0`) and commit (`sha-<full SHA>`); there is no `latest`.
The publisher refuses to overwrite a version. Fix a bad release with a new version. Only the digest is immutable.

If publishing or promotion fails, use *Re-run failed jobs* on the **Release** run while the tested artifact
(kept 7 days) is available; this neither rebuilds nor retests. If the artifact expired, rerun the release from the merge
commit, producing a fresh digest only for a genuinely unpublished version. A rebuild never replaces
an already-published version.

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

### Retired release merge deploy key

The workflow no longer merges or pushes, so the `KENNY_RELEASE_DEPLOY_KEY` secret is unused. Revoke the deploy key
in the repository settings and delete the secret.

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
   | Pull requests | Read and write | Find, create, update and squash-merge the promotion PR |
   | Metadata | Read (implicit) | Find the infrastructure default branch |

   Install the App on **only** `red-dot-camel/omnom-infrastructure` using *Only select repositories*.
   Do not grant Actions, Workflows, Administration, Secrets or Packages permissions. Contents
   permissions cannot be limited to a path; the script and reserved branch narrow the edit.
3. Generate an App private key. In **Kenny's** repository settings under *Secrets and variables → Actions*,
   set `KENNY_PROMOTION_APP_CLIENT_ID` to the client ID, not the installation ID, and
   `KENNY_PROMOTION_APP_PRIVATE_KEY` to the complete PEM key. Use the settings UI or
   `gh secret set KENNY_PROMOTION_APP_PRIVATE_KEY < /secure/path/app.pem`. Never put the key in Git or logs.
   Rotate and revoke keys through App settings. The token action requests only the two write permissions
   above for one repository and revokes the short-lived token when the job ends.
4. Reserve `promote/kenny-production` in the infrastructure repository. The PR targets its default
   branch. Where repository rules permit, restrict App pushes to the reserved branch. Never give it a
   default-branch bypass. The infrastructure default branch must allow the App to merge without a required review.
5. After a stable release, check the summary and the merged infrastructure PR: one changed file,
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
