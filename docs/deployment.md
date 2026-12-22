# Deployment and operation

Kenny runs on the Synology DS918+ as one Compose project, [deploy/docker-compose.yml](../deploy/docker-compose.yml),
behind the DSM reverse proxy. The planned delivery (decision 27 in [design.md](design.md)) is GitHub Actions for CI,
images in GitHub Container Registry (GHCR) and Doco-CD pulling and deploying them. **Not implemented yet:** the image
publishing workflow and the Doco-CD configuration. Until then images are built locally.

**Verified** on a workstation (linux/amd64), also against Docker Engine 24.0.2 with Compose 2.20.1. **Not verified:**
anything on the NAS itself (its 4.4 kernel, shared-folder ACLs, the DSM proxy) and Doco-CD against Engine 24.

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
| `KENNY_IMAGE` | required | Image to run. Pin a version or digest, not a moving tag |
| `KENNY_DIR` | `/volume1/docker/kenny` | Absolute host folder for data and secrets |
| `KENNY_BIND_ADDRESS` / `KENNY_PORT` | `127.0.0.1` / `8020` | Where the reverse proxy reaches Kenny |
| `KENNY_ALLOWED_HOSTS` | `*` | Host names Kenny answers to, `;`-separated. Include `localhost` for the health check |
| `TZ` | `Europe/Berlin` | Local time: displayed times and the daily Mistral limit |
| `KENNY_LOG_LEVEL` | `Information` | `Kenny__Logging__Level` |
| `KENNY_SCANNER_NAME` / `KENNY_SCANNER_URL` | the HP at `192.168.178.152` | The eSCL scanner |
| `KENNY_UID` / `KENNY_GID` | `1654` | User of `kenny` and `migrate`; must own `data/`, `context/` and the secret files |
| `KENNY_MEMORY_LIMIT` / `KENNY_POSTGRES_MEMORY_LIMIT` | `2g` / `1g` | Memory limits |

All other app settings are in [design.md](design.md#configuration) and can be added to the `environment` of the
`kenny` service; values saved on the settings pages override them. No CPU limit is set.

## Storage and secrets

Everything persistent is under `KENNY_DIR`. Compose creates none of it: a missing folder or file stops the
deployment instead of creating a root-owned one.

| Path | Contents | Owner, mode |
| --- | --- | --- |
| `data/` | Job folders, immutable archive blobs, sign-in keys (`/data`) | 1654, 700 |
| `context/context.json` | The private archive context; the folder is writable for atomic exports (`/config`) | 1654, 700 |
| `postgres/` | The database | set by PostgreSQL |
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
docker exec -it kenny /app/kenny accounts add <username> --admin
```

Kenny needs `context.json` only for the first start, which imports it into the database.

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
- Secrets and `context.json` are created on the NAS as above; Git holds none of them.
- Doco-CD must talk to Docker API 1.43 (Engine 24.0.2). This is untested.
