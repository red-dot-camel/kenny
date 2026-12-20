# Kenny: development

Everything needed to build, run and test Kenny on the workstation. Kenny is built, run and tested **locally** (owner, 2026-12-19); the Docker image is built only on request and for deployment. The working rules and coding conventions are in [AGENTS.md](../AGENTS.md), the design and the owner's decisions in [design.md](design.md).

## Prerequisites

- .NET 10 SDK (the version is pinned in `global.json`)
- `tesseract` with the `deu` and `eng` language data, `ocrmypdf`, `ghostscript`, Poppler's `pdfinfo`, `pdftotext` and `pdftoppm`
- Docker with Compose: for the development PostgreSQL, the database tests and building the container
- Internet access on the first build: it downloads the Tailwind CSS CLI (pinned by SHA-256 in `src/Kenny.Web/Tailwind.targets`) into `src/Kenny.Web/obj/`

On CachyOS/Arch:

```bash
sudo pacman -S tesseract tesseract-data-deu tesseract-data-eng ghostscript poppler
uv tool install ocrmypdf
```

No `psql` is needed on the workstation; use `docker compose exec` (below).

## Private files

Secrets and private data are never in the repository, configuration files or the conversation. The non-secret file paths are configured; the files live in `~/.config/kenny/` with mode 600. The archive context is additionally stored in PostgreSQL as the private `archive-context` settings section. Each command below creates a file without the value appearing on screen or in the shell history (they work from fish too).

| File | Used for | Create |
| --- | --- | --- |
| `postgres_password` | The development database (`Kenny:Database:PasswordFile`) | see [Database](#database) |
| `mistral_key` | Mistral OCR and chat (`Kenny:Mistral:KeyFile`). Without it Kenny uses Tesseract's text and says so on the job page | see [Mistral](#mistral) |
| `context.json` | The one-time import source and export target for the archive vocabulary (`Kenny:Context:File`) | see [Archive context](#archive-context) |
| `paperless_token` | The development Paperless (`Kenny:Paperless:TokenFile`), for the later import; Kenny starts without it | see [Development Paperless](#development-paperless) |

## Database

Kenny keeps its jobs, its spending ledger, its accounts and the settings changed in the UI in PostgreSQL with `pgvector` ([design.md](design.md), decision 23). For development, `deploy/dev/compose.yml` runs it in Docker, bound to `127.0.0.1:5433` so it does not clash with a PostgreSQL already on the workstation. The image is pinned by version and digest; the tests run the same image through Testcontainers. Kenny applies its migrations at start, so an empty database is all it needs; without a reachable database it logs why and does not start.

Create the password file once:

```bash
bash -c 'umask 077; mkdir -p ~/.config/kenny; read -rsp "PostgreSQL password for Kenny: " p; printf "%s" "$p" > ~/.config/kenny/postgres_password; echo'
```

The password is set when the database is first created; changing the file later needs a reset (below) or `ALTER USER` in `psql`.

```bash
docker compose -f deploy/dev/compose.yml up -d --wait                # start (waits for the health check)
docker compose -f deploy/dev/compose.yml down                        # stop, data kept
docker compose -f deploy/dev/compose.yml down -v                     # reset: deletes all data
docker compose -f deploy/dev/compose.yml exec postgres psql -U kenny # psql shell
```

**Migrations.** After changing the model in `src/Kenny.Core/Data/KennyDb.cs` (or an entity), add a migration and commit it with the change; a test fails while the model has changes no migration covers. Adding a migration needs no database; Kenny applies it at the next start.

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Kenny.Core --startup-project src/Kenny.Core --output-dir Data/Migrations
```

To undo every settings change made in the UI, run `delete from settings;` in the `psql` shell and restart Kenny; the configuration files apply again.

### Classic search benchmark

Measure the [R1 search contract](design.md#classic-archive-search) against a disposable local PostgreSQL database on the pinned development image. Do not seed it with private archive material.

1. Use a fixed seed and report the generator revision and seed. Start with 10,000 documents of 1–8 synthetic pages, approximately half German and half English, with title, summary, date, labels and typed fields. Mix private and household-visible documents across at least two accounts, vary page text length and term frequency, and include a second engine on some pages. Repeat at a size representative of the intended archive. Run `ANALYZE` after seeding.
2. Define fixed requests with known visible results: rare and common stems in both languages, an interior substring, a one-edit typo, combined tag/date/numeric filters, and a filter-only date sort. Include a no-hit and a private-only term. Check IDs, order and page citations before timing. Use the first 25 hits and the same caller and request list on each run.
3. In a Release build, time `DocumentSearch.SearchAsync` from the server with `Stopwatch`, including the database round trip, sorting and passage materialization but excluding UI and container startup. Warm up each request 20 times, then collect at least 100 samples per request, cycling through the same list with one search in flight. Repeat while a separate worker commits batches of synthetic documents and page text; report the batch size and write rate. Keep the expected result set stable by having the worker use different terms and filter values.
4. Record CPU, memory, PostgreSQL version and locale, document/page/text-row counts, table and index sizes, and median and p95 per request for both runs. Compare typical queries against the roadmap's 200 ms server-side target. Diagnose slow cases with `EXPLAIN (ANALYZE, BUFFERS)` on the parameterized SQL with normal planner settings in the synthetic database. The integration test verifies that the search operators can use the GIN indexes, not that the planner must choose them on a tiny dataset or that production meets the latency target.

## Build, test, run

```bash
dotnet build
dotnet test                            # Microsoft Testing Platform with xUnit v3
dotnet format --verify-no-changes      # must pass before a commit
```

`dotnet test` starts its own PostgreSQL container (Testcontainers) and removes it afterwards; the development database is not touched. Without Docker, the database tests skip with a message and the rest run. Tests that need `ocrmypdf`, `tesseract` or Poppler skip likewise when a tool is missing.

### Logging

Development logging is trace-heavy for Kenny's own namespaces and debug-heavy for ASP.NET routing, hosting diagnostics, HTTP clients and EF Core database commands. Normal builds use debug for Kenny and EF Core, information for framework hosting and HTTP handling. Logs describe jobs, users, counts, states, durations, status codes and costs; they do not contain document text, PDF bytes, OCR output, AI replies or secrets.

After `dotnet build`, open `tests/Kenny.Tests/Web/Fixtures/pdf-intake.html` in a browser to run the synthetic PDF selection and upload fixture. It reports `PASS` or a failure on the page; it is separate from `dotnet test` and makes no network requests.

### Local recovery rehearsal

Run the complete P4 recovery rehearsal with:

```bash
tools/recovery-rehearsal.sh
```

It builds `tools/Kenny.RecoveryRehearsal` and starts two short-lived PostgreSQL containers from the exact `pgvector/pgvector` image pinned in `deploy/dev/compose.yml`. A synthetic source database and data folder contain a review draft, accepted job history and an archive document with original and derivative blobs. The script dumps the source database, archives the jobs and archive files, removes the source container, then restores everything into a fresh database and an empty folder.

Verification is explicit and fails with a non-zero exit when expected files, job rows, the draft, history, document access, search results or archive hashes are missing or different. The xUnit cases also inject missing job material, a missing database job and a damaged archive blob. No scanner, OCR provider, Paperless or private data is involved, and the script removes its temporary containers and data.

The tool can also seed or verify a synthetic set for diagnosis:

```bash
KENNY_RECOVERY_CONNECTION='Host=127.0.0.1;Port=5433;Database=kenny;Username=kenny;Password=...' \
  dotnet run --project tools/Kenny.RecoveryRehearsal -- seed /absolute/clean/data-folder
KENNY_RECOVERY_CONNECTION='Host=127.0.0.1;Port=5433;Database=restored;Username=kenny;Password=...' \
  dotnet run --project tools/Kenny.RecoveryRehearsal -- verify /absolute/restored/data-folder
```

These commands take a synthetic local connection only. The password is not logged by the tool. For a real database, keep using a password file and run the separate owner-operated NAS rehearsal described in the [NAS deployment notes](../README.md#deployment-on-the-nas); never point the local seeding command at live data.

Run the fake scanner and Kenny in two terminals:

```bash
dotnet run --project tools/Kenny.FakeScanner     # http://localhost:5199
dotnet watch --project src/Kenny.Web             # http://localhost:5080
```

### Backfill accepted jobs

After the database migrations and a Kenny account exist, file all accepted `Done` jobs into the independent archive:

```bash
dotnet run --project src/Kenny.Web -- archive backfill-done
```

The command prints JSON only with job/document IDs, outcomes, issue codes and artifact or field names. It uses `Archive:Folder` (development: `src/Kenny.Web/data/archive`), never changes job folders and is safe to repeat after interruption: already filed source keys report `AlreadyFiled`. The exit code is 1 when at least one job is skipped for required material; fix the reported gap and rerun. Missing per-page OCR or derivative mappings remain explicit report issues, and flattened OCR text is never attached to a page without an exact source-page reference.

Nobody can sign in until an account exists; see [Sign-in](#sign-in).

Every build turns `src/Kenny.Web/Styles/app.css` into `wwwroot/app.css` with Tailwind. Hot reload does not, so when you add Tailwind classes under `dotnet watch`, run the CSS watcher in a third terminal:

```bash
dotnet msbuild src/Kenny.Web -t:TailwindWatch
```

### VS Code

Open the folder with the C# Dev Kit and press **F5**. Two entries in *Run and Debug* (`.vscode/launch.json`):

- **Kenny**: builds, starts Kenny with the debugger and opens http://localhost:5080. It shows the HP from `appsettings.Development.json`.
- **Kenny + fake scanner**: also starts the simulated scanner on port 5199 and adds it as a second scanner, with the debugger attached to both. Stopping one stops both.

Both entries start the development database first (the task *Start database*). VS Code remembers the entry chosen in the drop-down, so F5 starts it from then on. *Terminal → Run Task* offers `build`, `test`, `format check`, `watch kenny` (hot reload without the debugger), `Start database` and `Stop database`.

## Development settings

In development Kenny uses `src/Kenny.Web/appsettings.Development.json`: the HP at `192.168.178.152`, prototype mode (test documents only), both OCR engines (`Ocr:Engine` `Compare`), the development database on `localhost:5433` and the development Paperless (`https://dev.paperless.home.arpa`, user `kenny`). Job folders, private content-addressed archive blobs and the sign-in keys go to `src/Kenny.Web/data/` (ignored by Git); jobs, costs, accounts and the settings changed in the UI are in the development database. To start afresh, delete that folder and reset the database (`down -v`). Use only synthetic PDFs in development and tests.

`src/Kenny.Web/appsettings.Local.json` is ignored by Git and read only in the Development environment, after `appsettings.Development.json`; environment variables and the command line still win. It is the place for workstation-specific values such as the archive context below.

*Settings* in the header changes the general settings while Kenny runs (date format, Mistral limit, job retention, session length) and the database-backed archive context; admins also see *Accounts*. General values override `appsettings*.json` and environment variables; archive-context saves update the provider and export `context.json` ([design.md](design.md#settings)). The complete settings table is in [design.md](design.md#configuration).

Archive originals and derivatives use `Kenny:Archive:Folder` (`data/archive` in development). This folder is distinct from job folders, private to the Kenny process and ignored by Git. The P3 Paperless importer is exercised only through synthetic in-process sources in `PaperlessImportTests`; it does not need a Paperless token, makes no Paperless request and makes no Mistral request.

### Mistral

```bash
bash -c 'umask 077; mkdir -p ~/.config/kenny; read -rsp "Mistral API key: " k; printf "%s" "$k" > ~/.config/kenny/mistral_key; echo'
```

Paid Mistral requests stop for the day at 5 USD in development (`Mistral:DailyLimitUsd`; production: 2 USD; decisions 16 and 20); the home page shows today's total. Live requests are allowed on test documents only. A paid end-to-end check (one synthetic page, about 0.004 USD) runs only on request:

```bash
KENNY_LIVE_MISTRAL=1 dotnet test -- --filter-class Kenny.Tests.Live.LiveMistralTests
```

### Archive context

The AI step first reads the synthetic `examples/context.example.json` in development and imports it into the development database. PostgreSQL is then the source of truth. To use OmNom's development vocabulary instead, copy the private context before the first start against a new database. This is a local snapshot (a deliberate, temporary exception to "no second copy", see [design.md](design.md#configuration)); later edits to the file alone are ignored until a deliberate database reset. The command prints only the number of tag rules and is safe to repeat:

```bash
bash -c 'umask 077 && mkdir -p ~/.config/kenny && ssh admin-user@omnom "cat /var/services/homes/admin-user/omnom-dev/context.json" > ~/.config/kenny/context.json.tmp && python3 -I -c "import json,sys; c=json.load(open(sys.argv[1])); print(len(c[\"tagregeln\"]), \"tag rules\")" ~/.config/kenny/context.json.tmp && mv ~/.config/kenny/context.json.tmp ~/.config/kenny/context.json'
```

Then point Kenny at it in `src/Kenny.Web/appsettings.Local.json`:

```json
{ "Kenny": { "Context": { "File": "~/.config/kenny/context.json" } } }
```

On the first start against an empty database, Kenny refuses to start when the context file is missing or lacks a key, so copy it first. After that it no longer rereads external changes. *Settings → Archive context* edits the stored JSON, synchronizes the tag and custom-field vocabulary and atomically exports the same OmNom-compatible JSON to the configured file. The parent directory must be writable; a read-only or single-file Docker bind mount is refused explicitly and no database change is committed. A workstation save changes only `~/.config/kenny/context.json`; it does not send the file back to the NAS.

### Sign-in

Kenny has its own accounts (decision 25). Create the first one, an admin, with the development database running (it asks for the password twice, without echo; at least 12 characters):

```bash
dotnet run --project src/Kenny.Web -- accounts add <username> --admin --name "Your Name"
```

then sign in at `http://localhost:5080/sign-in`. Further accounts come from *Settings → Accounts*; everyone changes their own password under their name in the header. `accounts set-password <username>` resets a lost password and `accounts list` shows the accounts. Sessions last 30 days; the cookie keys live in `src/Kenny.Web/data/keys`.

## Scanners

The fake scanner's behaviour is set under `FakeScanner` in its configuration, for example:

```bash
dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:Platen=false      # no glass
dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:JamAfterPage=2    # paper jam
dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:PagesInFeeder=0   # empty feeder
dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:PageDelayMs=8000  # slow pages
dotnet run --project tools/Kenny.FakeScanner -- --FakeScanner:SettleMs=2000     # the HP's pause after each job
```

To check a real scanner, add it for one run:

```bash
dotnet watch --project src/Kenny.Web -- --Kenny:Scanners:1:Name=HP --Kenny:Scanners:1:Url=http://<scanner-ip>
```

## Development Paperless

Kenny runs without Paperless. The later import reads the development Paperless `https://dev.paperless.home.arpa` (OmNom's development instance, a copy of the production archive; see OmNom's `docs/dev-instance.md`) with the token of its user `kenny`. To set that up ahead of it, create the user once. Copy the script to the NAS (on the workstation):

```bash
ssh admin-user@omnom 'mkdir -p ~/kenny-dev && chmod 700 ~/kenny-dev && cat > ~/kenny-dev/kenny_user.py' < tools/paperless-dev/kenny_user.py
```

Run it in the development Paperless (in an SSH session on the NAS; it prints names and counts and writes the token to a private file; Django's shell may add a line of its own there, so the commands pick the token line):

```bash
( set -e; cd /volume1/docker/paperless-dev && [ "$PWD" = /volume1/docker/paperless-dev ]; umask 077
  sudo docker compose exec -T webserver python3 manage.py shell < ~/kenny-dev/kenny_user.py > ~/kenny-dev/token.json
  python3 -c 'import json,sys; t=[json.loads(l)["token"] for l in open(sys.argv[1]) if l.startswith("{")][-1]; print("token characters:", len(t))' ~/kenny-dev/token.json )
```

Fetch the token (on the workstation; prints only its length):

```bash
bash -c 'umask 077 && mkdir -p ~/.config/kenny && ssh admin-user@omnom "cat ~/kenny-dev/token.json" | python3 -I -c "import json,sys; sys.stdout.write([json.loads(l)[\"token\"] for l in sys.stdin if l.startswith(\"{\")][-1])" > ~/.config/kenny/paperless_token && wc -c < ~/.config/kenny/paperless_token'
```

All three are safe to repeat. The script refuses to run anywhere but the development instance and grants the permissions the former upload needed (see [paperless-import-notes.md](paperless-import-notes.md)).

## Parity fixtures

The rules ported from OmNom are checked against fixtures generated from OmNom's own functions (needs `~/git/omnom-intelligence`):

```bash
python3 -I tools/omnom-parity/generate.py
```

Add a case to `tests/Kenny.Tests/Rules/Parity/cases.json` for every rule change, regenerate, and commit `expected.json` with it.

## Container

Built on request only:

```bash
docker build -t kenny:dev .
docker run --rm --entrypoint /app/smoke-test.sh kenny:dev    # checks the OCR tools in the image
docker run --rm -p 127.0.0.1:8080:8080 kenny:dev             # http://localhost:8080/healthz
```

The image is based on `mcr.microsoft.com/dotnet/aspnet:10.0` (Ubuntu 24.04), runs as a non-root user, listens on port 8080 and keeps jobs, archive blobs and sign-in keys in `/data`; it needs a PostgreSQL (`Kenny__Database__*`) to start. The Dockerfile avoids BuildKit-only features, so it also builds with the Docker on the NAS. Deployment is described in the [README](../README.md#deployment-on-the-nas) and [design.md](design.md#deployment-on-the-nas).
