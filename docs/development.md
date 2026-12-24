# Kenny: development

Everything needed to build, run and test Kenny on the workstation. Development builds, runs and tests Kenny **locally** (owner, 2026-12-19); the Docker image is built locally only on request, and by GitHub Actions for deployment. The working rules and coding conventions are in [AGENTS.md](../AGENTS.md), the design and the owner's decisions in [design.md](design.md).

## Prerequisites

- .NET 10 SDK (the version is pinned in `global.json`)
- `tesseract` with the `deu` and `eng` language data, `ocrmypdf`, `ghostscript`, Poppler's `pdfinfo`, `pdftotext` and `pdftoppm`
- Docker with Compose: for the development PostgreSQL, the database tests and building the container
- Internet access on the first build: it downloads the Tailwind CSS CLI (pinned by SHA-256 in `src/Kenny.Web/Tailwind.targets`) into `src/Kenny.Web/obj/`

### VS Code dev container

For a repeatable workstation setup, open the repository in VS Code and choose **Dev Containers: Reopen in Container**. The definition in `.devcontainer/` provides the .NET 10 SDK, OCR tools, Docker CLI access for Testcontainers, PostgreSQL with pgvector and isolated Kenny data.

The dev container has its own disposable infrastructure:

- PostgreSQL data is kept in the `postgres-data` named volume.
- Job folders, archive blobs and sign-in keys are kept in the `kenny-jobs`, `kenny-archive` and `kenny-keys` named volumes.
- NuGet packages and .NET tools are kept in separate named volumes.
- The container creates a synthetic-only PostgreSQL password at `~/.config/kenny/postgres_password`; it is not written to the repository.
- Synthetic documents from `docs/assets/samples/` remain available in the workspace.

Kenny is forwarded at `http://localhost:5080`, the fake scanner at `http://localhost:5199`, and PostgreSQL at `127.0.0.1:5434`. Inside the container Kenny connects to `postgres:5432`. F5 and the database tasks use this existing service, not the workstation stack in `deploy/dev/compose.yml`: Docker outside the container cannot bind-mount the container's password file from its host. From a terminal in the container, use `psql -h postgres -U kenny -d kenny` if `psql` is installed, or `docker compose -p kenny-devcontainer -f .devcontainer/docker-compose.yml exec postgres psql -U kenny -d kenny`. Rebuild the container after changing `.devcontainer/`; reset its database and document volumes with:

```bash
docker compose -f .devcontainer/docker-compose.yml down -v
```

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
dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj
dotnet format --verify-no-changes      # must pass before a commit
```

`dotnet test` starts its own PostgreSQL container (Testcontainers) when the first test needs a database, so a run of tests that need none starts no container, and removes it afterwards; the development database is not touched. Without Docker, the database tests skip with a message and the rest run. Tests that need `ocrmypdf`, `tesseract` or Poppler skip likewise when a tool is missing.

**Rootless Docker.** On a workstation with rootless Docker there is no `/var/run/docker.sock`, and Testcontainers' resource reaper (Ryuk, keep it enabled) would bind-mount that path and fail with `invalid mount config for type "bind": bind source path does not exist`. Point both variables at the rootless socket, in your shell profile or the agent's environment, and check that the socket exists first:

```bash
export DOCKER_HOST=unix:///run/user/$(id -u)/docker.sock
export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/run/user/$(id -u)/docker.sock
test -S "/run/user/$(id -u)/docker.sock" && docker version --format '{{.Server.Version}}'
```

Release promotion has separate synthetic Python regression tests, also run by CI. Their pinned dependency and
local commands are in [deployment.md](deployment.md#production-promotion-setup); they need no GitHub App credentials
or live release, and Compose validation uses only the local CLI, not a NAS or running Docker service.

Run only what a change needs. While developing, run the tests of the area you touched (a namespace under `tests/Kenny.Tests`, or one class); the whole solution is not run per commit:

```bash
dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj -- --filter-namespace "Kenny.Tests.Jobs*"
dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj -- --filter-class Kenny.Tests.Tags.TagCatalogTests
```

Run the `Kenny.Tests.Data` namespace (Docker) only when you changed `Kenny.Core/Data`, a migration or a database query. For a broader check, run the reduced dev suite. It excludes the Docker-backed `Kenny.Tests.Data` namespace and the paid live Mistral test:

```bash
dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj -- \
  --filter-not-namespace Kenny.Tests.Data \
  --filter-not-class Kenny.Tests.Live.LiveMistralTests
```

GitHub Actions runs only what the change needs. A pull request into `dev` gets the fast suite (everything except the Docker-backed `Kenny.Tests.Data` namespace and the live test); the database tests and the release-promotion tests run when the changed files can affect them; Markdown, `docs/` and `.vscode/` changes run nothing. The full test project and the production image build and test run only for the release pull request into `main` and again at publishing; see [deployment.md](deployment.md#github-actions). Pushes to `dev` and `main` run nothing: their pull requests were already tested.

### Logging

Development retains `Kenny:Logging:Level=Error` and its existing category and provider precedence: more specific settings in `appsettings.Development.json` can emit more verbose messages. Set `Kenny__Logging__Level` to `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` or `None`; invalid values stop startup. Production instead enforces this level as a minimum across every category and provider; its defaults and troubleshooting controls are in [deployment.md](deployment.md#logs).

In VS Code, use **Kenny (full logging)** to run at `Trace`; the regular **Kenny** profile uses the `Error` default and disables the Debug logging provider. The provider override keeps messages out of the debugger output window; other providers, such as the console, are unaffected.

Application logs describe job and account IDs, counts, states, durations, status codes and costs, without usernames, document text, PDF bytes, OCR output, AI replies or secrets. Diagnostic framework logs can nevertheless contain sensitive data; use synthetic documents and protect the logs.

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

All Kenny launch profiles start the development database first (the task *Start database*). VS Code remembers the entry chosen in the drop-down, so F5 starts it from then on. *Terminal → Run Task* offers `build`, `test`, `format check`, `watch kenny` (hot reload without the debugger), `Start database` and `Stop database`.

The database tasks call `bash tools/dev-database.sh start|stop`. With the dev container's `Kenny__Database__Host=postgres` and `Kenny__Database__Port=5432`, start waits for its existing PostgreSQL service without recreating it; stop stops only PostgreSQL, preserving the development container and all volumes. On a workstation they start or stop `deploy/dev/compose.yml`; start requires the password file described under [Database](#database). Database-task regression tests use a mocked Docker command and synthetic files only:

```bash
python3 -m unittest discover -s tests -p test_dev_database.py
```

### Filing issues with Issue Scribe

To report a bug or a wish, choose **Issue Scribe** in the agent drop-down of the chat (Copilot CLI: `/agent`) and **Copilot Fusion** (High) in the model picker, then describe it and attach screenshots if useful. The agent drafts the issue and creates it on GitHub only after you confirm; it does not fix anything. It needs a signed-in `gh`. An agent file cannot select Copilot Fusion itself, so choose it each time it is not already selected. The agent's rules are in [issue-scribe.agent.md](../.github/agents/issue-scribe.agent.md).

### Working on issues with Issue Fixer

Choose **Issue Fixer** in the agent drop-down of the chat. It suggests an order for the open issues, lets you choose, plans them and asks for your approval. Each issue is then fixed in its own worktree and branch, one after the other unless the plan shows that two are independent. It asks again before it publishes each finished issue to `dev`.

It plans, reviews and integrates on the strong model set in its file, so leave the model picker alone; the fix sessions it starts run on Copilot Fusion. That needs the Agents window or chat in VS Code with the Copilot harness, because only its nested sessions can run on Fusion; subagents cannot. It needs a signed-in `gh`. The agent's rules are in [issue-fixer.agent.md](../.github/agents/issue-fixer.agent.md).

## Development settings

In development Kenny uses `src/Kenny.Web/appsettings.Development.json`: the HP at `192.168.178.152`, prototype mode (test documents only), both OCR engines (`Ocr:Engine` `Compare`), the development database on `localhost:5433` and the development Paperless (`https://dev.paperless.home.arpa`, user `kenny`). Job folders, private content-addressed archive blobs and the sign-in keys go to `src/Kenny.Web/data/` (ignored by Git); jobs, costs, accounts and the settings changed in the UI are in the development database. To start afresh, delete that folder and reset the database (`down -v`). Use only synthetic PDFs in development and tests.

`src/Kenny.Web/appsettings.Local.json` is ignored by Git and read only in the Development environment, after `appsettings.Development.json`; environment variables and the command line still win. It is the place for workstation-specific values such as the archive context below.

*Settings* in the header changes the general settings while Kenny runs (date format, Mistral limit, job retention, session length) and the database-backed archive context; admins also see *Accounts*. General values override `appsettings*.json` and environment variables; archive-context saves update the provider and export `context.json` ([design.md](design.md#settings)). The complete settings table is in [design.md](design.md#configuration).

Archive originals and derivatives use `Kenny:Archive:Folder` (`data/archive` in development). This folder is distinct from job folders, private to the Kenny process and ignored by Git. The P3 Paperless importer is exercised only through synthetic in-process sources in `PaperlessImportTests`; it does not need a Paperless token, makes no Paperless request and makes no Mistral request.

### Mistral

```bash
bash -c 'umask 077; mkdir -p ~/.config/kenny; read -rsp "Mistral API key: " k; printf "%s" "$k" > ~/.config/kenny/mistral_key; echo'
```

Paid Mistral requests stop for the day at 5 USD in development (`Mistral:DailyLimitUsd`; production: 2 USD; decisions 16 and 20); the home page shows today's total. Live requests are allowed on test documents only. Paid checks run only on request: one synthetic page end to end (about 0.004 USD), and the [default tags](design.md#tags) on synthetic household letters in English and German (about 0.45 USD). A third check embeds three synthetic documents with the embedding warmer, compares hybrid with classic search and asks Kenny one cited question (a fraction of a cent for embeddings plus one chat request). Repeat the second one after changing a default tag; `KENNY_LIVE_REPORT=<file>` writes its result per letter:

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

On the first start against an empty database, Kenny refuses to start when the context file is missing or lacks a key, so copy it first. After that it no longer rereads external changes. Tags do not come from the file: the archive starts with the default household tags in the language of its first administrator, and *Settings → Tags* imports the rules in `tagregeln` on request ([design.md](design.md#tags)). *Settings → Archive context* edits the stored JSON, synchronizes the custom-field vocabulary and atomically exports the same OmNom-compatible JSON to the configured file. The parent directory must be writable; a read-only or single-file Docker bind mount is refused explicitly and no database change is committed. A workstation save changes only `~/.config/kenny/context.json`; it does not send the file back to the NAS.

### Sign-in

Kenny has its own accounts (decision 25). Create the first one, an admin, with the development database running (it asks for the password twice, without echo; at least 12 characters):

```bash
dotnet run --project src/Kenny.Web -- accounts add <username> --admin --name "Your Name" --language de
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

To check a real scanner, add it under *Settings → Scanners*, or configure it for one run:

```bash
dotnet watch --project src/Kenny.Web -- --Kenny:Scanners:1:Name=HP --Kenny:Scanners:1:Url=http://<scanner-ip>
```

Once scanner settings have been saved, the database list overrides the configured list; see
[scanner settings](design.md#scanners-and-capabilities).

## Development Paperless

Kenny runs without Paperless. The development import reads `https://dev.paperless.home.arpa` (OmNom's development instance, a copy of the production archive; see OmNom's `docs/dev-instance.md`). The existing `kenny` user does not have access to every document, so its token alone cannot establish complete coverage. To set up that user, copy the script to the NAS (on the workstation):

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

### Import the development archive

The import needs **both** a complete, independent Paperless export and API access to the same archive. The export
establishes what should exist; a Paperless API token alone cannot prove this, because its document list only contains
what that account can see. The `kenny` token created above lacks access to the existing archive.

These steps use the development instance only. Keep the archive unchanged from the start of the export until the
import finishes. An export contains private documents and metadata and can also contain credentials: never list its
filenames or share its contents, and keep it outside Git. The exporter integration has been tested with synthetic
data, but has not yet been observed against the real development exporter.

#### 1. Prepare an API token on the workstation

Sign in to `https://dev.paperless.home.arpa` with a development account that can view **every document** and all
correspondents, document types, tags, storage paths and custom fields. A development superuser is an option if no
fully authorised read-only account exists. Paperless tokens have all permissions of their account: a superuser token
can also write, although Kenny's import sends only reads. Do not use a production token.

In the Paperless user menu, open **My Profile** and copy **API Auth Token**. If the account has no token, create one
there. Do not regenerate an existing token used by another integration: regeneration invalidates it. On the
workstation, run this block and paste the token only at the hidden terminal prompt, never into chat or a command line:

```bash
bash <<'BASH'
set -eu
umask 077
mkdir -p "$HOME/.config/kenny"
file="$HOME/.config/kenny/paperless_import_token"
if [ -e "$file" ] || [ -L "$file" ]; then
    echo "Import token file already exists; leaving it unchanged."
    exit 1
fi
IFS= read -r -s -p "Paste the development Paperless API token: " token < /dev/tty
printf '\n'
if [ -z "$token" ]; then
    echo "No token entered."
    exit 1
fi
(set -C; printf '%s' "$token" > "$file")
unset token
echo "Private import token file created."
BASH
```

The file is separate from the existing `paperless_token` and is created with mode 600. If it already exists, the
block leaves it untouched; use the existing file only if it holds the intended development token.

#### 2. Start a complete export on the NAS

Open an interactive terminal with `ssh -t admin-user@omnom`, then run the following there. The development
Paperless container exports to a new private directory on its existing export mount. The export runs unattended
inside the container; you can close the SSH session after it starts. Output is suppressed because it can contain
document filenames. The command refuses to overwrite an existing export or status marker.

```bash
( set -eu
  cd /volume1/docker/paperless-dev
  [ "$PWD" = /volume1/docker/paperless-dev ]
  if [ -e export/kenny-import ] || [ -e export/kenny-import.done ] || [ -e export/kenny-import.failed ]; then
      echo "An export or status marker already exists; nothing changed."
      exit 1
  fi
  umask 077
  mkdir -m 700 export/kenny-import
  sudo docker compose exec -d -T --user "$(id -u):$(id -g)" webserver sh -c '
    umask 077
    if document_exporter ../export/kenny-import --no-progress-bar >/dev/null 2>&1; then
        : > ../export/kenny-import.done
    else
        : > ../export/kenny-import.failed
    fi'
  echo "Development export started."
)
```

The exporter uses its default single `manifest.json` and includes originals; do not add split-manifest, data-only or
ZIP options. To check its state later, reconnect to the NAS and run:

```bash
( set -eu
  cd /volume1/docker/paperless-dev
  [ "$PWD" = /volume1/docker/paperless-dev ]
  if [ -f export/kenny-import.done ]; then
      echo "Export finished."
  elif [ -f export/kenny-import.failed ]; then
      echo "Export failed; inspect the NAS locally without sharing private data."
  else
      echo "Export is still running or was interrupted."
  fi
)
```

Wait for **Export finished**. If the start command refuses an existing path, it has changed nothing: use the
completed export if appropriate, or move the old export and its marker to another private location before starting
again. Do not replace an export while Kenny is using it.

#### 3. Copy the export to the workstation

After the export finishes, run this on the workstation. It copies over SSH without printing filenames, stages the
copy in a private directory and publishes it only after the transfer and manifest check succeed. It does not
overwrite an existing `paperless-export` directory.

```bash
bash <<'BASH'
set -euo pipefail
umask 077
config="$HOME/.config/kenny"
destination="$config/paperless-export"
mkdir -p "$config"
if [ -e "$destination" ] || [ -L "$destination" ]; then
    echo "The destination already exists; leaving it unchanged."
    exit 1
fi
stage=$(mktemp -d "$config/.paperless-export.XXXXXXXX")
if ! ssh admin-user@omnom \
    'test -f /volume1/docker/paperless-dev/export/kenny-import.done && tar -C /volume1/docker/paperless-dev/export/kenny-import -cf - . 2>/dev/null' \
    | tar --no-same-owner --no-same-permissions -xf - -C "$stage" 2>/dev/null; then
    echo "Copy failed; the incomplete private staging directory is $stage."
    exit 1
fi
if [ ! -s "$stage/manifest.json" ]; then
    echo "Manifest missing; the incomplete private staging directory is $stage."
    exit 1
fi
mv -T -n "$stage" "$destination"
if [ -d "$stage" ]; then
    echo "Destination appeared during the copy; staging remains at $stage."
    exit 1
fi
echo "Private export copied."
BASH
```

To use a different absolute directory, merge the following into the existing `Kenny` section of the Git-ignored
`src/Kenny.Web/appsettings.Local.json`; replace the example path and keep any other settings already there:

```json
{
  "Kenny": {
    "DevSupport": {
      "PaperlessExportFolder": "/absolute/path/to/private-export"
    }
  }
}
```

Keep the complete export, including files Kenny does not map.

#### 4. Run and check the import

Stop an already running Kenny and start it from the repository root on the workstation with the separate import
token file:

```bash
env Kenny__Paperless__TokenFile="$HOME/.config/kenny/paperless_import_token" dotnet watch --project src/Kenny.Web
```

Sign in to Kenny as an administrator, open **Settings → Development**, select **Import
documents**, and use **Refresh status**. Kenny first compares the export with the development API; a missing
permission or mismatch stops filing. An unavailable export means the configured directory, `manifest.json` or an
original cannot be read. The page shows mapping issues without source values.

Leave **Rerun Kenny OCR and replace metadata with AI** off for an exact migration. Select it only for the explicitly
separate AI-refresh rehearsal. That mode supports PDF, JPEG and PNG originals, runs Kenny's configured OCR, and
automatically applies only locally valid title, summary, date, correspondent and document-type proposals. Imported
tags and supported custom fields stay exactly as mapped; the tag model is not called. It can make paid OCR and chat
requests for every document and run for hours. The normal development daily spending limit remains in force.

The import belongs to the signed-in Kenny administrator. After a failure or restart, use the same account and the
same policy and unchanged export and select **Import documents** again; completed checkpoints are not duplicated.
After the daily limit pauses an AI-refresh run, start it again on a later day with the same checkbox state. A
different export or policy is rejected once this import is prepared. Import behavior and limitations are in
[design.md](design.md#development-paperless).

#### Reset development documents

In **Settings → Development**, an administrator can type `DELETE DOCUMENTS` and select **Delete all data except
accounts**. Wait for active work to finish and stop other Kenny processes or external tools using the same database or
storage. The irreversible wipe includes production data; Kenny stays running and shows a confirmation. It does not
delete external exports or backups. If it fails, do not add data until the cause is fixed and a retry succeeds. A pending
reset is also retried on startup. See
[design.md](design.md#development-document-reset) for the full scope and safeguards.

## Parity fixtures

The rules ported from OmNom are checked against fixtures generated from OmNom's own functions (needs `~/git/omnom-intelligence`):

```bash
python3 -I tools/omnom-parity/generate.py
```

Add a case to `tests/Kenny.Tests/Rules/Parity/cases.json` for every rule change, regenerate, and commit `expected.json` with it.

## Container

Built locally on request only; GitHub Actions builds it only for release pull requests into `main` and for published releases:

```bash
docker build -t kenny:local .
docker run --rm --entrypoint /app/smoke-test.sh kenny:local    # checks Blazor's script and the OCR tools in the image
```

The [full image test](deployment.md#testing-the-image) runs it on Docker Engine 24.0.2 with the production Compose project.

The image needs a PostgreSQL to start, so run it with the production Compose project: see [deployment.md](deployment.md), which also describes the image, its configuration and the migration step. To try it locally, set `KENNY_DIR` to a scratch folder with synthetic data.
