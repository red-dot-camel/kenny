# Kenny

*Kenny – fetch that paper.* Easy scanning for AirScan (eSCL) scanners: Kenny scans, enhances the pages, runs OCR, proposes metadata with Mistral and keeps the document with its texts and metadata once a person has reviewed and accepted it. Kenny is growing into a document archive of its own that replaces Paperless-ngx after a one-time import.

**Status:** early development (22 December 2026). Kenny scans over eSCL or takes multiple PDFs, enhances pages, reuses usable PDF text layers or runs OCR, asks Mistral for a metadata proposal checked by OmNom's ported rules, and shows the same review inbox for every source. Reusable task chat goes through `Microsoft.Extensions.AI` with provider/task provenance and a shared concurrent daily budget; OCR remains separate. Each uploaded PDF gets an independent job and private immutable original; exact duplicate bytes are flagged without merging records. *Accept* files an independent archive document while keeping the job folder, and a repeatable maintenance command backfills older `Done` jobs. Filed documents have an independent viewer, revision-checked correction history and resumable maintenance sessions for ranked, evidence-backed suggestions. Archive search persists filters and selections for *Ask Kenny*, where strict document/page citations and local arithmetic make evidence gaps explicit. Hybrid retrieval, the maintenance and development-import workspaces, and local recovery rehearsal are implemented. The Paperless import defaults to exact mapping and also has an opt-in AI refresh that keeps imported tags and supported custom fields while regenerating core metadata. Kenny no longer uploads to Paperless (decision 24 in [docs/design.md](docs/design.md)). Users sign in with their own Kenny accounts, which admins manage on *Settings → Accounts*. Version 0.1.0 is deployed on the NAS through Doco-CD; see [deployment and operation](docs/deployment.md). The Paperless migration cutover remains separate.

In development, [scanner setup](docs/design.md#scanners-and-capabilities) is available in settings; it is not yet in the deployed version.

## Documents

| Document | Contents |
| --- | --- |
| [docs/vision.md](docs/vision.md) | Product vision: Ingest, Research and Maintenance, connected by resumable jobs |
| [docs/development-plan.md](docs/development-plan.md) | Proposed six-stage development plan, with parallel workstreams, dependencies and acceptance checks |
| [docs/design.md](docs/design.md) | The design, the owner's decisions, the configuration table and the roadmap. Read it before changing behaviour |
| [docs/development.md](docs/development.md) | Developer set-up: prerequisites, private files, database, build, test, run, debugging, scanners, development Paperless |
| [docs/deployment.md](docs/deployment.md) | Container image, production Compose project, configuration, secrets, migrations, health, proxy, backup and operation |
| [docs/data-storage.md](docs/data-storage.md) | Storage stack, database schema, filesystem paths, container mounts and recovery boundary |
| [AGENTS.md](AGENTS.md) | Working rules and coding conventions, for people and coding agents |
| [docs/ui-plan.md](docs/ui-plan.md) | Plan for the screens, step by step |
| [docs/paperless-architecture-review.md](docs/paperless-architecture-review.md) | How Paperless-ngx is built and what Kenny does differently as an archive; the owner's decisions A1 to A8 |
| [docs/paperless-import-notes.md](docs/paperless-import-notes.md) | Paperless API lessons, source read coverage and offline import dry run |
| [docs/history/](docs/history/) | Completed handovers: the scan app from OmNom Intelligence, the move to PostgreSQL |
| [examples/context.example.json](examples/context.example.json) | The archive context, with synthetic data |

## Quick start

Prerequisites: .NET 10 SDK, `tesseract` (`deu`, `eng`), `ocrmypdf`, `ghostscript`, Poppler PDF tools, Docker with Compose. Details, the private files and everything else in [docs/development.md](docs/development.md).

```bash
docker compose -f deploy/dev/compose.yml up -d --wait              # development database
dotnet build && dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj -- --filter-not-namespace Kenny.Tests.Data
dotnet run --project src/Kenny.Web -- accounts add <username> --admin   # the first account
dotnet run --project tools/Kenny.FakeScanner                        # a simulated scanner, http://localhost:5199
dotnet watch --project src/Kenny.Web                                # Kenny, http://localhost:5080
```

Or open the folder in VS Code and press **F5** (*Kenny + fake scanner*).

## Configuration

All settings live under `Kenny` (the table is in [docs/design.md](docs/design.md#configuration)) and can be set in `appsettings*.json`, as environment variables (`Kenny__Ocr__Engine=Compare` or `Kenny__Logging__Level=Warning`) or on the command line; values saved on the settings pages override them. Secrets are only ever files whose paths are configured (`Kenny:Mistral:KeyFile`, `Kenny:Database:PasswordFile`, `Kenny:Paperless:TokenFile`). Kenny refuses to start with a configuration that breaks the owner's rules, for example Mistral OCR before retention is confirmed.

The real `context.json` is private and stays outside Git. Kenny imports it once into PostgreSQL and exports later settings changes atomically; [examples/context.example.json](examples/context.example.json) shows the format with synthetic data.

## Deployment on the NAS

Not done yet. The image (`docker build -t kenny:local .`) runs as a non-root user on port 8080, keeps its data in `/data` and needs PostgreSQL with `pg_trgm` and `vector`. The production Compose project, [deploy/docker-compose.yml](deploy/docker-compose.yml), and its configuration, migrations, health checks, reverse proxy, backup and operation are in [docs/deployment.md](docs/deployment.md). Publishing a GitHub release builds, tests and publishes the image to a private GHCR package ([how](docs/deployment.md#publishing-a-release)); none has been published yet.

In a running container, `docker exec -it kenny /app/kenny accounts add <username> --admin` creates the first account (`set-password` and `list` likewise); `archive backfill-done` safely files accepted jobs.

The local P4 rehearsal is implemented with [tools/recovery-rehearsal.sh](tools/recovery-rehearsal.sh) and [docs/development.md](docs/development.md#local-recovery-rehearsal). It restores synthetic database, job and archive data into an empty local environment; it does not exercise or certify a NAS restore.

Before cutover, the owner must separately rehearse one real NAS backup:

1. Stop writes while taking the database dump and copying the matching committed job folders and archive blob root into one private, dated backup set.
2. Restore that set into a separate empty PostgreSQL database and separate `/data` tree, never over the live service or its volumes.
3. Start a separate Kenny instance, open a representative draft and accepted history item, verify original and derivative SHA-256 values, and retrieve and search a representative document.
4. Treat any missing or mismatched file, row, draft, blob or read as a failed rehearsal. Keep Kenny and Paperless unchanged, record only counts and IDs, and do not continue to cutover.

That NAS step is owner-run and has not been performed by the local tooling or this change.

## Project layout

| Path | Contents |
| --- | --- |
| `src/Kenny.Web` | Blazor Web App (interactive server): pages, sign-in, endpoints, hosting. No business logic |
| `src/Kenny.Core` | Everything else, by folder and namespace: `Configuration`, `Data` (the EF Core context `KennyDb` and its migrations), `Documents` and `Archive` (archive read/write contracts and immutable blobs), `Research` (persisted workspaces and scoped cited answers), `Maintenance` (ranked suggestions and resumable review sessions), `Jobs`, `Escl`, `Imaging`, `Ocr`, `Ai`, `Rules` (ported from OmNom), `Tags` (tag definitions for AI tagging), `Paperless` (read-only coverage and resumable synthetic import), `Settings`, `Access` (accounts and sign-in) |
| `tools/Kenny.FakeScanner` | Simulated eSCL scanner for tests and local runs |
| `tools/Kenny.RecoveryRehearsal` | Synthetic database, job and archive restore verifier; used by `tools/recovery-rehearsal.sh` |
| `tools/image-test`, `tools/publish-image.sh` | Test the production image on Docker Engine 24.0.2 and publish it; used by GitHub Actions |
| `tools/omnom-parity` | Generates the parity fixtures from OmNom's own rule functions |
| `tools/paperless-dev` | Creates the `kenny` user in the development Paperless |
| `tests/Kenny.Tests` | All tests |
| `deploy/` | Production Compose project, its environment example and health check, the development database (`deploy/dev/compose.yml`) and the image smoke test |
| `.devcontainer/` | VS Code development container with .NET, OCR tools, PostgreSQL and isolated named storage |
| `docs/` | Documentation (above); `docs/context.example.json` is the format reference from the handover |
| `examples/` | Synthetic examples |

## Upgrade notes

**2026-12: SQLite to PostgreSQL.** Kenny no longer uses `kenny.db` and `settings.db`; nothing is carried over. After the upgrade Kenny starts with an empty PostgreSQL database: the job list is empty (delete the old job folders in `data/jobs` and the two `.db` files by hand), general settings fall back to the configuration files until they are saved again, and the private archive context is imported once from `context.json`. Later changes live in PostgreSQL and are exported back to the file. The settings `Jobs:Database` and `Settings:Database` are gone; `Kenny:Database:*` and a password file are new.

**2026-12: Kenny's own accounts.** The Paperless sign-in is gone (decision 25 in [docs/design.md](docs/design.md)). After the upgrade there are no accounts, so nobody can sign in until the first one exists: create it with `dotnet run --project src/Kenny.Web -- accounts add <username> --admin` (in a container: `docker exec -it kenny /app/kenny accounts add <username> --admin`), then add the others on *Settings → Accounts*. Existing sessions end and everyone signs in once more. The setting `Paperless:SignInGroup` is gone; a value saved for it on the settings page is ignored. The Paperless group `kenny-users` and the permissions `view_user` and `view_group` of the Paperless user `kenny` are no longer needed.

## Licence

See [LICENSE](LICENSE).
