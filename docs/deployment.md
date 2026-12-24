# Deployment and operation

Kenny runs on the Synology DS918+ as one Compose project, [deploy/docker-compose.yml](../deploy/docker-compose.yml),
behind the DSM reverse proxy. Delivery (decision 27 in [design.md](design.md)): GitHub Actions tests Kenny and
[publishes the image of a release](#publishing-a-release) to GitHub Container Registry (GHCR). Doco-CD on the NAS polls
the private repository `red-dot-camel/omnom-infrastructure` every five minutes and deploys the image digest that is
committed there. GitHub never connects to the NAS.

**Verified:** workstation image tests on linux/amd64, Docker Engine 24.0.2 with Compose 2.20.1 and 5.8.1.
The owner confirmed Kenny v0.1.0 deployed on OmNomServer through Doco-CD on 2026-12-22: private GHCR pulls,
persistent PostgreSQL storage, EF Core migrations, both health endpoints, DNS, TLS and the reverse proxy work.
Doco-CD v0.143.0 embeds Compose 5.8.1 and runs against Engine 24.0.2 (API 1.43) on the NAS.
This does not verify a NAS restore rehearsal or the Paperless migration cutover.

## The image

```bash
docker build -t kenny:local .
docker run --rm --entrypoint /app/smoke-test.sh kenny:local   # Blazor script and OCR tools
```

- Multi-stage on the official .NET 10 Ubuntu 24.04 images, `linux/amd64` only. The runtime adds `ocrmypdf`,
  Tesseract (`deu`, `eng`), Ghostscript and Poppler. It builds with the classic builder too.
- Runs as the non-root user 1654 on port 8080. Data is under `/data`, the archive context under `/config`.
- `.dockerignore` is an allowlist: local data, settings and secrets never enter the build context.
- `HEALTHCHECK` asks `/readyz` with bash, so the image needs no `curl`.

### Testing the image

[tools/image-test/run.sh](../tools/image-test/run.sh) is the full test that CI and publishing run. It starts Docker
Engine 24.0.2 with Compose 5.8.1 (the version in Doco-CD v0.143.0) in a container, lets it pull the image by digest
from a local registry, and checks there:

- **Manifest:** a single `linux/amd64` manifest with gzip layers, not an index with attestations or other platforms.
- **Metadata:** version, revision and source labels, the non-root user, and no credential variables.
- **Contents, in every layer:** only known kinds of files in `/app`, an empty `/data`, and no local settings, context,
  tokens or secrets. CI first plants synthetic private files in the checkout, so a gap in `.dockerignore` fails the test.
- **Behaviour:** the smoke test above, then the production Compose project with synthetic data: migrations, health,
  pages and a clean stop.

Deploy with Compose 2.20 or later; Doco-CD v0.143.0 contains 5.8.1. Compose 2.19.1, which the `docker:24.0.2` image contains, sometimes starts `kenny`
without its second network: the container is healthy, but its port is not published, and a restart does not help.

To run it locally, with `skopeo`, `jq` and Docker's containerd image store (the default for new installations since
Docker 29):

```bash
docker build -t kenny:local --label org.opencontainers.image.version=local \
  --label org.opencontainers.image.revision="$(git rev-parse HEAD)" .
docker save kenny:local -o /tmp/kenny.tar
tools/image-test/run.sh /tmp/kenny.tar local "$(git rev-parse HEAD)"
```

## GitHub Actions

| Workflow | Runs on | Does |
| --- | --- | --- |
| [ci.yml](../.github/workflows/ci.yml) | Pull requests; not for changes only in Markdown, `docs/` or `.vscode/` | Calls `build.yml`: the full run for pull requests into `main`, the fast run otherwise; publishes nothing |
| [publish.yml](../.github/workflows/publish.yml) | A published GitHub release | Checks tag and commit, calls `build.yml`, publishes the tested image, then proposes stable releases in an infrastructure PR |
| [build.yml](../.github/workflows/build.yml) | Called by the two above | Fast run: build and the tests the changed files need (the Docker database tests, OCR tools and promotion tests only when affected). Full run (release pull request, publishing): all tests except the paid live one, image build and image test |

- Only GitHub-hosted runners. The built-in `GITHUB_TOKEN` reads Kenny; only the publishing job has `packages: write`.
  The separate promotion job has `packages: read` for immutable image metadata and uses a short-lived,
  infrastructure-only GitHub App token to write its dedicated branch and PR; see [setup](#production-promotion-setup).
- Actions are pinned to full commit SHAs, with the version in a comment. To update one, take the SHA of the new release
  tag from the action's own repository: `gh api repos/actions/checkout/commits/<tag> --jq .sha`.
- CI reuses the layer cache that `main` writes. Release images are built without a cache, with current packages.

## Publishing a release

Kenny publishes only when the owner publishes a GitHub release. Its tag is a semantic version such as `v0.1.0` or
`v0.2.0-rc.1`, on a commit that is on `main`; anything else fails before the build.

1. Merge the release pull request from `dev` into `main` and wait for CI on `main` to pass.
2. Publish the release:

   ```bash
   gh release create v0.1.0 --target main --title "Kenny 0.1.0" --generate-notes
   sleep 10    # until the run exists
   gh run watch "$(gh run list --workflow publish.yml --limit 1 --json databaseId --jq '.[0].databaseId')"
   ```

3. Check the image digest and the production promotion PR linked in the run summary.
   The job runs only after publication and private-package verification succeed.
4. Review the infrastructure PR, [back up](#backup-and-restore), then approve and merge it yourself when ready.
   Doco-CD deploys only after the infrastructure default branch changes. Kenny's workflow never merges the PR
   and never connects to OmNomServer.

Pre-releases still build and publish as before, but never receive an automatic production promotion PR.
Both GitHub's pre-release flag and a semantic-version suffix exclude them.

The image is tagged with the version (`0.1.0`) and the commit (`sha-<full SHA>`); there is no `latest`. A version is
never overwritten: a second image under the same version is refused, so fix a bad release with a new version. The commit
tag moves if the same commit is released again. Only the digest is immutable; deploy by digest.

If publishing itself fails, use *Re-run failed jobs* within a day: it publishes the image that was tested. Later, or
with *Re-run all jobs*, the image is built again and gets a new digest, which cannot replace an existing version.
If only promotion fails, use *Re-run failed jobs*: it reuses the successful publishing job's exact digest without
rebuilding or resolving a mutable image tag.

**Docker Engine 24.0.2:** the image is built once, tested on Engine 24.0.2 and copied to GHCR byte for byte. The digest
in the summary is therefore the one the old engine pulled and ran. To check the published manifest again:

```bash
skopeo inspect --raw docker://ghcr.io/red-dot-camel/kenny@sha256:<digest> | jq '{mediaType, layers: [.layers[].mediaType]}'
```

It must show `application/vnd.oci.image.manifest.v1+json` and only `…tar+gzip` layers. This needs a sign-in to GHCR.

### Checking that the package is private

A new package is private, but its visibility is separate from the repository's and is not inherited. The publishing
workflow fails if the image can be pulled without signing in; by then it is already published. To check it yourself:

```bash
curl -s -o /dev/null -w '%{http_code}\n' 'https://ghcr.io/token?service=ghcr.io&scope=repository:red-dot-camel/kenny:pull'
```

`401` or `403` means that anonymous access is refused; `200` means the package is public. The package page
(GitHub → profile → *Packages* → `kenny`) must show *Private*, and *Package settings* must list only the repository
`kenny` and the intended accounts. With the scope `read:packages` (`gh auth refresh -s read:packages`):

```bash
gh api user/packages/container/kenny --jq .visibility    # private
```

The NAS needs its own credential to pull a private image: a classic personal access token with only `read:packages`,
kept with Doco-CD's configuration on the NAS and never in Git or GitHub Actions.

### Production promotion setup

The promotion job runs [tools/promote-release.py](../tools/promote-release.py). It changes only the single shared
Kenny image scalar in `red-dot-camel/omnom-infrastructure`'s `kenny/compose.yml`, including both the app and migrator
through their existing YAML anchor. It does not serialize the YAML: comments, anchors, database pins, secret
references, application settings, quoting and line endings outside that scalar stay byte-for-byte unchanged.
An ambiguous, unpinned or unshared image fails closed. Python's pinned PyYAML dependency provides the scalar's
source positions; Docker Compose validates the resulting configuration before any push, using
`config --no-env-resolution --quiet`. This checks the model without reading NAS secret or service env files,
pulling images, running containers or printing resolved private configuration.

1. Register a dedicated GitHub App owned by `red-dot-camel`. Disable webhooks; no callback, webhook secret,
   organization permissions or account permissions are needed.
2. Grant only these **repository permissions**:

   | Permission | Access | Reason |
   | --- | --- | --- |
   | Contents | Read and write | Read Compose and update the reserved promotion branch |
   | Pull requests | Read and write | Find, create and update the review-only PR |
   | Metadata | Read (implicit) | Find the infrastructure default branch |

   Install the App on **only** `red-dot-camel/omnom-infrastructure` using *Only select repositories*.
   Do not grant Actions, Workflows, Administration, Secrets or Packages permissions. GitHub App contents
   permissions cannot be limited to a path; the script, reserved branch and owner review enforce the narrower edit.
3. Generate an App private key. In **Kenny's** repository settings, under *Secrets and variables → Actions*,
   create these repository secrets (never put the private key in infrastructure Git or logs):

   | Secret | Value |
   | --- | --- |
   | `KENNY_PROMOTION_APP_CLIENT_ID` | The App's client ID, not its installation ID |
   | `KENNY_PROMOTION_APP_PRIVATE_KEY` | The complete PEM private key |

   Use the GitHub settings UI, or `gh secret set KENNY_PROMOTION_APP_PRIVATE_KEY < /secure/path/app.pem`.
   Rotate and revoke keys through the App settings when needed. The token action requests only the two write
   permissions above for the one repository and revokes its short-lived installation token when the job ends.
   Neither a broad PAT nor the NAS's private-GHCR credential belongs in this workflow.
4. Reserve `promote/kenny-production` in the infrastructure repository for this automation. The PR targets that
   repository's default branch. Allow the App to push only to its reserved branch where repository rules permit;
   never give it a bypass for the production/default branch. Keep auto-merge disabled for these PRs and require
   owner review of the current head before merging, especially when a newer release updates an open PR.
5. After this workflow is merged into a release commit, an owner-approved stable release exercises the integration.
   Check its summary and infrastructure PR: one changed file, one changed image scalar, release version, source
   commit, exact published digest and release URL. Do not merge until the production backup and review are complete.
   Missing setup fails only the promotion job; the published image remains available. No live release, deployment
   or installation-token request is needed for the synthetic local regression tests:

   ```bash
   python3 -m venv /tmp/kenny-promotion-tools
   /tmp/kenny-promotion-tools/bin/pip install -r tools/release-promotion-requirements.txt
   /tmp/kenny-promotion-tools/bin/python -m unittest discover -s tests -p test_release_promotion.py
   ```

**Retry and ordering safeguards:** publishing and promotion share the existing serialized release workflow.
The reserved branch and at most one open PR are reused, so retries do not duplicate PRs. If a push succeeds but
PR creation fails, retry resumes from that branch. When infrastructure configuration changes, retry starts from
the latest default branch and reapplies only the image scalar; a lease refuses concurrent promotion-branch changes,
and a changed default branch detected before push requires another retry.

Production's current immutable image and the existing promotion branch are inspected through authenticated GHCR
access for their version labels, including the original digest-only v0.1.0 pin. A lower semantic version is skipped
(numeric ordering, so `0.10.0` follows `0.9.0`); equal versions with different digests fail. An already-deployed
digest is a no-op, and a PR closed without merging is not reopened for that release on retry. A newer release
updates the same open PR, rather than leaving an older competing PR. The workflow never changes the deployment
branch or intentionally rolls back production. An owner editing pins, reopening old PRs or merging outdated heads
manually is outside these safeguards; always review the current production pin and PR head before approval.

## Services

| Service | Role |
| --- | --- |
| `postgres` | The pinned `pgvector/pgvector` PostgreSQL 19 image with `pg_trgm` and `vector`. No published port; only on the internal network |
| `migrate` | Runs `database migrate` once and exits; see [Database migrations](#database-migrations) |
| `kenny` | The app, published on `127.0.0.1:8020` |

`kenny` and `migrate` run without Linux capabilities and with `no-new-privileges`. `init` reaps the OCR
subprocesses. The `postgres` entry point starts as root to own its data folder, then runs the server as `postgres`.

[deploy/compose.paperless.yml](../deploy/compose.paperless.yml) optionally joins the Paperless network for the later
one-time import; production does not need it.

## Configuration

Deployment settings are environment variables for Compose: copy [deploy/.env.example](../deploy/.env.example) to
`.env` beside the Compose file, or set them in the deployment tool.

| Variable | Default | Meaning |
| --- | --- | --- |
| `KENNY_IMAGE` | required | Image to run, pinned by digest: `ghcr.io/red-dot-camel/kenny:<version>@sha256:…` |
| `KENNY_DIR` | `/volume1/docker/kenny` | Absolute host folder for data and secrets |
| `KENNY_BIND_ADDRESS` / `KENNY_PORT` | `127.0.0.1` / `8020` | Where the reverse proxy reaches Kenny |
| `KENNY_ALLOWED_HOSTS` | `*` | Host names Kenny answers to, `;`-separated. Include `localhost` for the health check |
| `TZ` | `Europe/Berlin` | Local time: displayed times and the daily Mistral limit |
| `KENNY_LOG_LEVEL` | `Information` | `Kenny__Logging__Level` |
| `KENNY_SCANNER_NAME` / `KENNY_SCANNER_URL` | the HP at `192.168.178.152` | Initial eSCL scanner; the saved scanner list takes precedence |
| `KENNY_UID` / `KENNY_GID` | `1654` | User of `kenny` and `migrate`; must own `data/`, `context/` and the secret files |
| `KENNY_MEMORY_LIMIT` / `KENNY_POSTGRES_MEMORY_LIMIT` | `2g` / `1g` | Memory limits |

All other app settings are in [design.md](design.md#configuration) and can be added to the `environment` of the
`kenny` service; values saved on the settings pages override them. No CPU limit is set.
After signing in, use *Settings → Scanners* to add a reachable scanner by IP address without editing Compose;
see [scanner settings](design.md#scanners-and-capabilities).

## Storage and secrets

Everything persistent is under `KENNY_DIR`. Compose creates none of it: a missing folder or file stops the
deployment instead of creating a root-owned one.

| Path | Contents | Owner, mode |
| --- | --- | --- |
| `data/` | Job folders, immutable archive blobs, sign-in keys (`/data`) | 1654, 700 |
| `context/context.json` | The private archive context; the folder is writable for atomic exports (`/config`) | 1654, 700 |
| `postgres/` | The database bind directory | UID:GID 999:999, 700 |
| `secrets/postgres_password` | Database password | 1654, 400 |
| `secrets/mistral_key` | Mistral API key; an empty file turns the AI off | 1654, 400 |

Secrets are mounted as files under `/run/secrets`; they are never environment variables, Compose values or Git
content. PostgreSQL reads the password only when it initialises an empty database: to change it later, run
`\password kenny` in `psql` first, then replace the file and recreate the containers.

## First installation

On the NAS, in a root shell (`sudo -i`). Safe to repeat; prints no secret.

```bash
K=/volume1/docker/kenny
mkdir -p $K/data $K/context $K/postgres $K/secrets
[ -s $K/secrets/postgres_password ] || (umask 077; openssl rand -hex 32 | tr -d '\n' > $K/secrets/postgres_password)
[ -e $K/secrets/mistral_key ] || (umask 077; : > $K/secrets/mistral_key)
# Then copy the private context.json to $K/context/.
chown -R 1654:1654 $K/data $K/context $K/secrets
chmod 700 $K/data $K/context $K/secrets
chmod 400 $K/secrets/*
chown 999:999 $K/postgres
chmod 700 $K/postgres
```

To store the Mistral key without echoing it:

```bash
(read -rs KEY; umask 077; printf '%s' "$KEY" > $K/secrets/mistral_key.new)
chown 1654:1654 $K/secrets/mistral_key.new && chmod 400 $K/secrets/mistral_key.new
mv $K/secrets/mistral_key.new $K/secrets/mistral_key
```

DSM shared folders carry ACLs that can grant access beyond these modes; keep the Kenny folder private.

Then, in the folder with the Compose file and `.env`:

```bash
docker compose up -d --wait
docker exec -it kenny dotnet /app/Kenny.Web.dll accounts add username --admin --language de
```

Kenny needs `context.json` only for the first start, which imports it into the database.
Replace `username` with the intended administrator account name. The command prompts for the password without
echoing it; never put passwords in arguments. The PostgreSQL bind directory must be owned by `999:999` with mode
`700` before deployment; this was required by the NAS installation. Do not use Kenny's UID 1654 for that directory
or rely on a newly created root-owned bind directory being repaired by Doco-CD.

### ASP.NET Core Data Protection keys

Kenny persists the sign-in/antiforgery key ring in `SignIn:KeyFolder` (production `/data/keys`, under the persistent
`data/` bind mount), with application name `kenny`. Keep that directory across container replacement and include it
in the private recovery set. Losing it invalidates existing cookies and protected tokens; do not delete old keys
as routine deployment cleanup. The app UID:GID `1654:1654` must own it, with directory mode `700` and no broader
DSM ACL access. Key files and backups are secrets: restrict access to the app and trusted administrators.

Persistence is **not** encryption at rest. The current file-system key repository does not configure an XML key
encryptor; the ASP.NET Core warning about keys being persisted unencrypted is therefore expected, not evidence
that persistence failed. Protect the NAS volume and backups with access controls and encryption at rest appropriate
to the threat model. If application-level key encryption is required, first add and configure a supported
Data Protection key encryptor (for example an X.509 certificate) and a separately protected, recoverable decryption
key; mounting a certificate alone does not enable it. Test restore with those keys before relying on that setup.

## Reverse proxy and HTTPS

TLS ends at the DSM reverse proxy: `https://kenny.home.arpa` to `http://localhost:8020`, with its own certificate.

- Add the WebSocket headers (*Custom Header → Create → WebSocket*); Blazor Server needs them.
- The proxy must send `X-Forwarded-Proto: https` and `X-Forwarded-For`, so cookies are marked `Secure` and sign-in
  throttling sees the client's address. Add them as custom headers if DSM does not, and check that the
  `kenny.session` cookie is `Secure`.
- Kenny trusts forwarded headers from whoever can reach its port. Keep the port on loopback; if the proxy is on
  another host, bind to an address only that host can reach.
- Large PDF uploads may exceed a proxy's body size limit.

## Database migrations

The schema changes only through committed EF Core migrations, built into the image. In production they are a step of
their own:

1. `migrate` waits for PostgreSQL, applies the pending migrations and exits. It refuses a database that is newer
   than the image.
2. `kenny` starts only after `migrate` succeeded. It has `Kenny__Database__MigrateOnStartup=false`, so it also
   refuses to start against a database with pending or unknown migrations.

Development keeps the default `true`: Kenny migrates when it starts.

```bash
docker compose run --rm migrate database status    # applied and pending migrations; exit 1 if not current
docker compose logs migrate                        # what the last deployment did
```

**Upgrade:** [back up](#backup-and-restore), set the new `KENNY_IMAGE`, run `docker compose up -d --wait`. The old
`kenny` may still be running while `migrate` runs.

**A failed upgrade** leaves `kenny` stopped: Compose has already replaced its container and does not start it. Read
the `migrate` log, then fix the cause and deploy again, or restore the backup and pin the previous image.

**Rollback:** there are no down migrations. If the newer image added a migration, the older one refuses to start;
restore the backup taken before the upgrade, then deploy the older image.

## Health and shutdown

| Endpoint | Answers 200 when | Sign-in |
| --- | --- | --- |
| `/healthz` | The process serves requests (liveness) | none |
| `/readyz` | Also PostgreSQL answers and the job, archive and key folders are writable; else 503 | none |

The container is `healthy` when `/readyz` answers 200. Docker does not restart an unhealthy container by itself.
Both `/healthz` and `/readyz` were validated through the NAS deployment of v0.1.0.

On `docker stop`, Kenny cancels running scans and OCR, records them and exits; .NET allows 30 seconds and Compose
waits 40. Interrupted processing resumes at the next start; an interrupted scan keeps its pages.

## Logs

`docker compose logs kenny`. The Compose `json-file` driver rotates each container's logs at 10 MB and retains at
most three files, including the current file; retention is size-based, not time-based. Docker manages these files on
the host. Restrict access to them and to log exports.

Production defaults to `Information` and above. `KENNY_LOG_LEVEL` sets the global minimum; category settings can
only make it stricter. Framework request and HTTP-client logging default to `Warning`; EF Core categories default
to `None`, so failed commands and other potentially sensitive EF exceptions are not logged. EF sensitive-data logging is explicitly
disabled. Kenny avoids logging usernames, document contents, OCR results, prompts and credentials, but framework,
database-server and diagnostic logs can still include sensitive information; handle all logs as private.

For troubleshooting, temporarily set `KENNY_LOG_LEVEL=Debug` and `KENNY_CATEGORY_LOG_LEVEL=Debug` in the deployment
environment and recreate the Kenny container. To opt in to EF SQL statements as well, set
`KENNY_EF_COMMAND_LOG_LEVEL=Information` (or `Debug`); for other EF diagnostics set `KENNY_EF_LOG_LEVEL=Debug`.
The global minimum still applies. SQL and exceptions themselves can contain
literal values even with sensitive-data logging disabled. Use synthetic data, protect and review any logs before
sharing, then restore `KENNY_LOG_LEVEL=Information`, `KENNY_CATEGORY_LOG_LEVEL=Information` and
`KENNY_EF_LOG_LEVEL=None`, `KENNY_EF_COMMAND_LOG_LEVEL=None` and recreate the container. `Warning` framework category overrides in Compose
remain in effect unless explicitly changed there. See [design.md](design.md#privacy-and-logging).

## Backup and restore

The database, `data/` and `context/` are one recovery set ([design.md](design.md#deployment-on-the-nas)). For a
consistent set, stop Kenny while copying:

```bash
K=/volume1/docker/kenny; B=/volume1/backup/kenny/$(date +%F)
mkdir -p $B && chmod 700 $B
docker stop kenny
docker exec kenny-postgres pg_dump -U kenny -Fc kenny > $B/kenny.dump
tar -C $K -czf $B/files.tar.gz data context
docker start kenny
```

To restore, into an empty `postgres/` folder and empty `data/` and `context/`, with `secrets/` in place (keep a
copy of it apart from these backups): start only the database
(`docker compose up -d --wait postgres`), load the dump
(`docker exec -i kenny-postgres pg_restore -U kenny -d kenny < $B/kenny.dump`), unpack the files with
`tar -C $K -xpzf $B/files.tar.gz`, then `docker compose up -d --wait` with the matching image. Rehearse this in a
separate folder and project before relying on it.

## Notes for Doco-CD

- Doco-CD runs Compose from its own Git checkout, so every host path is absolute through `KENNY_DIR`.
- Doco-CD v0.143.0 uses its own Compose 5.8.1, not the one installed on the NAS. After updating Doco-CD, set the same
  version in [tools/image-test/run.sh](../tools/image-test/run.sh).
- Secrets and `context.json` are created on the NAS as above; Git holds none of them.
- Pin `KENNY_IMAGE` to an approved digest, `ghcr.io/red-dot-camel/kenny:<version>@sha256:…`. A new release changes
  nothing on the NAS until that line changes. Back up first; see [Database migrations](#database-migrations).
