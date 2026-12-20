# Kenny

Easy scanning for AirScan (eSCL) scanners: Kenny scans, enhances the pages, runs OCR, proposes metadata with Mistral and keeps the document with its texts and metadata once a person has reviewed and accepted it.

**Status:** early development (December 2026). Kenny scans over eSCL, enhances the pages, runs Tesseract and Mistral OCR, asks Mistral for a metadata proposal checked by OmNom's ported rules, and shows a review screen where every value can be edited. *Accept* ends the review: the job is done, records who accepted it, and keeps the PDF, both OCR texts and the reviewed values. Kenny no longer uploads to Paperless (decision 24 in [docs/design.md](docs/design.md)); the archive comes into Kenny later through a one-time import, and what the upload taught is in [docs/paperless-import-notes.md](docs/paperless-import-notes.md). Users sign in with their own Kenny accounts, which admins manage on *Settings → Accounts*. Page editing follows.

| Document | Contents |
| --- | --- |
| [docs/design.md](docs/design.md) | Design and the owner's decisions |
| [AGENTS.md](AGENTS.md) | Working rules and coding conventions, for people and coding agents |
| [docs/scan-app-handover.md](docs/scan-app-handover.md) | Background and rules carried over from OmNom Intelligence |

## Prerequisites

- .NET 10 SDK (the version is pinned in `global.json`)
- `tesseract` with the `deu` and `eng` language data, `ocrmypdf`, `ghostscript`
- Internet access on the first build: it downloads the Tailwind CSS CLI (pinned by SHA-256) into `src/Kenny.Web/obj/`
- Docker with Compose: for the development PostgreSQL, the database tests and building the container

On CachyOS/Arch:

```bash
sudo pacman -S tesseract tesseract-data-deu tesseract-data-eng ghostscript
uv tool install ocrmypdf
```

## Development database

Kenny keeps its jobs, its spending ledger and the settings changed in the UI in PostgreSQL with `pgvector` ([docs/design.md](docs/design.md), decision 23). For development, `deploy/dev/compose.yml` runs it in Docker, bound to `127.0.0.1:5433` so it does not clash with a PostgreSQL already on the workstation. The image is pinned by version and digest; the tests run the same image through Testcontainers. Kenny applies its migrations at start, so an empty database is all it needs; without a reachable database it logs why and does not start.

Create the password file once, without the password appearing on screen or in the shell history (works from fish too):

```bash
bash -c 'umask 077; mkdir -p ~/.config/kenny; read -rsp "PostgreSQL password for Kenny: " p; printf "%s" "$p" > ~/.config/kenny/postgres_password; echo'
```

The password is set when the database is first created; changing the file later needs a reset (below) or `ALTER USER` in `psql`.

```bash
docker compose -f deploy/dev/compose.yml up -d --wait                # start (waits for the health check)
docker compose -f deploy/dev/compose.yml down                        # stop, data kept
docker compose -f deploy/dev/compose.yml down -v                     # reset: deletes all data
docker compose -f deploy/dev/compose.yml exec postgres psql -U kenny # psql shell, no local psql needed
```

**Migrations.** After changing the model in `src/Kenny.Core/Data/KennyDb.cs` (or an entity), add a migration and commit it with the change; a test fails while the model has changes no migration covers:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Kenny.Core --startup-project src/Kenny.Core --output-dir Data/Migrations
```

Adding a migration needs no database. Kenny applies it at the next start.

**Tests and Docker.** `dotnet test` starts its own PostgreSQL container (Testcontainers) and removes it afterwards; the development database is not touched. Without Docker, the database tests skip with a message and the rest run.

## Build, test, run

```bash
dotnet build
dotnet test                            # Microsoft Testing Platform with xUnit v3
dotnet format --verify-no-changes      # must pass before a commit
```

Run the fake scanner and Kenny in two terminals:

```bash
dotnet run --project tools/Kenny.FakeScanner     # http://localhost:5199
dotnet watch --project src/Kenny.Web             # http://localhost:5080
```

Nobody can sign in until an account exists. Before the first run against a fresh database, create yours (see **Sign-in** below):

```bash
dotnet run --project src/Kenny.Web -- accounts add <username> --admin
```

Every build turns `src/Kenny.Web/Styles/app.css` into `wwwroot/app.css` with Tailwind. Hot reload does not, so when you add Tailwind classes under `dotnet watch`, run the CSS watcher in a third terminal:

```bash
dotnet msbuild src/Kenny.Web -t:TailwindWatch
```

### Debugging in VS Code

Open the folder in VS Code with the C# Dev Kit and press **F5**. Two entries in *Run and Debug*:

- **Kenny**: builds, starts Kenny with the debugger and opens http://localhost:5080. It shows the HP from `appsettings.Development.json`.
- **Kenny + fake scanner**: also starts the simulated scanner on port 5199 and adds it as a second scanner, with the debugger attached to both. Stopping one stops both.

Both entries start the development database first (the task *Start database*). VS Code remembers the entry chosen in the drop-down, so F5 starts it from then on. *Terminal → Run Task* offers `build`, `test`, `format check`, `watch kenny` (hot reload without the debugger), `Start database` and `Stop database`.

In development Kenny uses `src/Kenny.Web/appsettings.Development.json`: the HP at `192.168.178.152`, prototype mode (test documents only) and Tesseract for OCR. Job folders and the sign-in keys go to `src/Kenny.Web/data/` (ignored by Git); jobs, costs, accounts and the settings changed in the UI are in the development database. To start afresh, delete that folder and reset the database (`docker compose -f deploy/dev/compose.yml down -v`).

**Settings.** *Settings* in the header changes the general settings while Kenny runs (date format, Mistral limit, job retention, session length); admins also see *Accounts*. Saved values override `appsettings*.json` and environment variables; see [docs/design.md](docs/design.md#settings).

Development runs both OCR engines (`Ocr:Engine` `Compare`). Mistral OCR reads its key from `~/.config/kenny/mistral_key`; without the file Kenny uses Tesseract's text and says so on the job page. To create the file without the key appearing on screen or in the shell history (works from fish too):

```bash
bash -c 'umask 077; mkdir -p ~/.config/kenny; read -rsp "Mistral API key: " k; printf "%s" "$k" > ~/.config/kenny/mistral_key; echo'
```

The AI step reads the synthetic `examples/context.example.json` in development. To use the archive's vocabulary instead, copy OmNom's development context from the NAS. For now this is a snapshot: run the command again after the file changes on the NAS. It prints only the number of tag rules and is safe to repeat:

```bash
bash -c 'umask 077 && mkdir -p ~/.config/kenny && ssh admin-user@omnom "cat /var/services/homes/admin-user/omnom-dev/context.json" > ~/.config/kenny/context.json.tmp && python3 -I -c "import json,sys; c=json.load(open(sys.argv[1])); print(len(c[\"tagregeln\"]), \"tag rules\")" ~/.config/kenny/context.json.tmp && mv ~/.config/kenny/context.json.tmp ~/.config/kenny/context.json'
```

Then point Kenny at it in `src/Kenny.Web/appsettings.Local.json`, which Git ignores and only the Development environment reads:

```json
{ "Kenny": { "Context": { "File": "~/.config/kenny/context.json" } } }
```

Kenny refuses to start when the context file is missing or lacks a key, so copy it first. OmNom's `tools/tag_list.py` writes the vocabulary as a readable `tags.md` next to the file.

Kenny runs without Paperless. The later import reads the development Paperless `https://dev.paperless.home.arpa` with the token of its user `kenny`; to set that up ahead of it, create the user once: copy the script to the NAS (on the workstation),

```bash
ssh admin-user@omnom 'mkdir -p ~/kenny-dev && chmod 700 ~/kenny-dev && cat > ~/kenny-dev/kenny_user.py' < tools/paperless-dev/kenny_user.py
```

run it in the development Paperless (in an SSH session on the NAS; prints names and counts, writes the token to a private file; Django's shell may add a line of its own there, so the commands pick the token line),

```bash
( set -e; cd /volume1/docker/paperless-dev && [ "$PWD" = /volume1/docker/paperless-dev ]; umask 077
  sudo docker compose exec -T webserver python3 manage.py shell < ~/kenny-dev/kenny_user.py > ~/kenny-dev/token.json
  python3 -c 'import json,sys; t=[json.loads(l)["token"] for l in open(sys.argv[1]) if l.startswith("{")][-1]; print("token characters:", len(t))' ~/kenny-dev/token.json )
```

and fetch the token (on the workstation; prints only its length):

```bash
bash -c 'umask 077 && mkdir -p ~/.config/kenny && ssh admin-user@omnom "cat ~/kenny-dev/token.json" | python3 -I -c "import json,sys; sys.stdout.write([json.loads(l)[\"token\"] for l in sys.stdin if l.startswith(\"{\")][-1])" > ~/.config/kenny/paperless_token && wc -c < ~/.config/kenny/paperless_token'
```

All three are safe to repeat. The script grants the permissions the former upload needed (see [docs/paperless-import-notes.md](docs/paperless-import-notes.md)).

**Sign-in.** Kenny has its own accounts. Create the first one, an admin, with the development database running (it asks for the password twice, without echo; at least 12 characters):

```bash
dotnet run --project src/Kenny.Web -- accounts add <username> --admin --name "Your Name"
```

then sign in at `http://localhost:5080/sign-in`. Further accounts come from *Settings → Accounts*; everyone changes their own password under their name in the header. `accounts set-password <username>` resets a lost password and `accounts list` shows the accounts. Sessions last 30 days; the cookie keys live in `src/Kenny.Web/data/keys`, which Git ignores.

Paid Mistral requests stop for the day at 5 USD in development (`Mistral:DailyLimitUsd`; production: 2 USD); the home page shows today's total. A paid end-to-end check (one synthetic page, about 0.004 USD) runs only on request:

```bash
KENNY_LIVE_MISTRAL=1 dotnet test -- --filter-class Kenny.Tests.Live.LiveMistralTests
```

The fake scanner's behaviour is set under `FakeScanner` in its configuration, for example `dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:Platen=false` for a scanner without glass, `--FakeScanner:JamAfterPage=2` for a paper jam, `--FakeScanner:PagesInFeeder=0` for an empty feeder, `--FakeScanner:PageDelayMs=8000` for slow pages or `--FakeScanner:SettleMs=2000` for the HP's pause after each job.

To check a real scanner, add it for one run:

```bash
dotnet watch --project src/Kenny.Web -- --Kenny:Scanners:1:Name=HP --Kenny:Scanners:1:Url=http://<scanner-ip>
```

## Configuration

All settings live under `Kenny` (see the table in [docs/design.md](docs/design.md#configuration)) and can be set in `appsettings*.json`, as environment variables (`Kenny__Ocr__Engine=Compare`) or on the command line. Secrets are only ever files whose paths are configured (`Kenny:Paperless:TokenFile`, `Kenny:Mistral:KeyFile`, `Kenny:Database:PasswordFile`). The database is configured under `Kenny:Database` (`Host`, `Port`, `Name`, `User`, `PasswordFile`) and cannot be changed on the settings page. Kenny refuses to start with a configuration that breaks the owner's rules, for example Mistral OCR before retention is confirmed, or prototype mode against a Paperless that is not a test target.

The real `context.json` is private and stays outside Git; [examples/context.example.json](examples/context.example.json) shows the format with synthetic data.

## Container

Built on request only:

```bash
docker build -t kenny:dev .
docker run --rm --entrypoint /app/smoke-test.sh kenny:dev    # checks the OCR tools in the image
docker run --rm -p 127.0.0.1:8080:8080 kenny:dev             # http://localhost:8080/healthz
```

In a running container, `docker exec -it kenny /app/kenny accounts add <username> --admin` creates the first account (`set-password` and `list` as above).

The image is based on `mcr.microsoft.com/dotnet/aspnet:10.0` (Ubuntu 24.04), runs as a non-root user, listens on port 8080 and keeps its job folders and sign-in keys in `/data`; it needs a PostgreSQL (`Kenny__Database__*`) to start. The Dockerfile avoids BuildKit-only features, so it also builds with the Docker on the NAS.

## Deployment on the NAS

Not done yet. The plan is in [docs/design.md](docs/design.md#deployment-on-the-nas): a Compose project in `/volume1/docker/kenny` based on [deploy/docker-compose.yml](deploy/docker-compose.yml), with Kenny and its PostgreSQL (data in `./postgres`, password in `./postgres_password`, a nightly `pg_dump` into the backup), Kenny joined to the Paperless network, behind the DSM reverse proxy as `kenny.home.arpa` with a certificate from the existing mkcert CA. The exact commands will be added here, written so that they print no secrets, can be repeated safely and run unattended.

## Project layout

| Path | Contents |
| --- | --- |
| `src/Kenny.Web` | Blazor Web App (interactive server) |
| `src/Kenny.Core` | Configuration, the database (`Data/`, with its migrations), eSCL client, jobs, imaging, OCR, the AI step, the rules ported from OmNom, the read-only Paperless client, and the sign-in check |
| `tools/Kenny.FakeScanner` | Simulated eSCL scanner |
| `tools/omnom-parity` | Generates the parity fixtures from OmNom's own rule functions |
| `tests/Kenny.Tests` | Tests |
| `deploy/` | Compose template for the NAS, the development database (`deploy/dev/compose.yml`) and the container smoke test |
| `examples/` | Synthetic examples |

## Upgrade notes

**2026-12: SQLite to PostgreSQL.** Kenny no longer uses `kenny.db` and `settings.db`; nothing is carried over. After the upgrade Kenny starts with an empty PostgreSQL database: the job list is empty (delete the old job folders in `data/jobs` and the two `.db` files by hand), general settings fall back to the configuration files until they are saved again, and the archive context still comes from `context.json`. The settings `Jobs:Database` and `Settings:Database` are gone; `Kenny:Database:*` and a password file are new.

**2026-12: Kenny's own accounts.** The Paperless sign-in is gone (decision 25 in [docs/design.md](docs/design.md)). After the upgrade there are no accounts, so nobody can sign in until the first one exists: create it with `dotnet run --project src/Kenny.Web -- accounts add <username> --admin` (in a container: `docker exec -it kenny /app/kenny accounts add <username> --admin`), then add the others on *Settings → Accounts*. Existing sessions end and everyone signs in once more. The setting `Paperless:SignInGroup` is gone; a value saved for it on the settings page is ignored. The Paperless group `kenny-users` and the permissions `view_user` and `view_group` of the Paperless user `kenny` are no longer needed.

## Licence

See [LICENSE](LICENSE).
