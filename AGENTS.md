# Kenny: instructions for coding agents and contributors

Kenny scans documents with AirScan (eSCL), enhances them, runs OCR, proposes metadata with Mistral and keeps them, with their texts and metadata, once a person has reviewed and accepted them. It no longer uploads to Paperless-ngx (decision 24); the Paperless archive comes in later through a one-time import. Read [docs/design.md](docs/design.md) before changing behaviour; it records the owner's decisions. [docs/scan-app-handover.md](docs/scan-app-handover.md) holds the background and the rules carried over from OmNom Intelligence (`~/git/omnom-intelligence`), whose `intelligence.sh` and `tests/test_offline.py` are the specification for the ported rules.

## Working rules

- **Ask before every commit, push, pull request and merge.** The owner approves in one line. The repository is on GitHub (`github.com/red-dot-camel/kenny`, remote `origin`): use `gh`. The owner's Forgejo (`git.home.arpa/uwe/kenny`) is the remote `local-backup`; push `main` there after each push to `origin`, and open no pull requests on it. Major development steps go issue → linked branch → pull request → merge, see [Git](#git).
- **Private data stays out.** No credentials, tokens, real documents, OCR text, model replies or the real `context.json` in Git, test fixtures, logs or the conversation. Only counts, IDs and field names may appear in chat. Never ask for a token; give commands that read it without echoing (`read -rs`). Test data is synthetic.
- **No paid requests without the owner's go-ahead.** Develop against the fake scanner and mocked Mistral and Paperless APIs. Standing go-ahead (2026-12-19): Mistral OCR and chat on test documents only, against the development Paperless, once the pipeline works against the mocks. Live Mistral requests may be used during development from the start, up to 5 USD per development day (`Mistral:DailyLimitUsd` in `appsettings.Development.json`, enforced by Kenny); raising it needs the owner.
- **Paperless:** the development instance `https://dev.paperless.home.arpa` first; production only with the owner's go-ahead.
- **The NAS:** the owner runs commands there in a short interactive SSH session (`admin-user@omnom`; `git` only in a login shell, `sudo` needs a terminal). Long tasks must run unattended. Commands for the owner print no secrets and are safe to repeat.
- **Language:** English throughout: code, comments, docs, commit messages and the UI. More UI languages come later, not now. Two exceptions, because the archive is German: document metadata (titles, summaries, document types, tags, custom field names) and the Mistral prompt and JSON schema keys, as in OmNom.
- Keep changes focused. Update `docs/design.md` and `README.md` when behaviour, configuration or deployment changes. Do not claim something works on the NAS or with a real scanner unless it was observed there.

## Development loop

Kenny builds, runs and is tested **locally**. The Docker image is built only on request and for deployment.

Prerequisites on the workstation: .NET 10 SDK (pinned in `global.json`), `tesseract` with the `deu` and `eng` data, `ocrmypdf`, `ghostscript`, and Docker with Compose, which runs the development PostgreSQL and the database tests. The first build downloads the Tailwind CSS CLI (pinned by SHA-256 in `src/Kenny.Web/Tailwind.targets`). The database password is read from `~/.config/kenny/postgres_password` (mode 600), which the owner creates; no `psql` is needed on the workstation.

| Task | Command |
| --- | --- |
| Build | `dotnet build` |
| Test (Microsoft Testing Platform, set in `global.json`) | `dotnet test` |
| Format check (must pass before a commit) | `dotnet format --verify-no-changes` |
| Start the development database (PostgreSQL with `pgvector`, `127.0.0.1:5433`) | `docker compose -f deploy/dev/compose.yml up -d --wait` |
| Stop it (data kept) | `docker compose -f deploy/dev/compose.yml down` |
| Reset it (deletes all data) | `docker compose -f deploy/dev/compose.yml down -v` |
| `psql` shell in it | `docker compose -f deploy/dev/compose.yml exec postgres psql -U kenny` |
| Run the fake scanner | `dotnet run --project tools/Kenny.FakeScanner` |
| Create the first account (nobody can sign in without one) | `dotnet run --project src/Kenny.Web -- accounts add <username> --admin` |
| Run Kenny with hot reload | `dotnet watch --project src/Kenny.Web` |
| Rebuild the CSS while editing markup | `dotnet msbuild src/Kenny.Web -t:TailwindWatch` |
| Debug in VS Code | F5: *Kenny*, or *Kenny + fake scanner* (`.vscode/launch.json`); both start the database first |
| Build the container (on request) | `docker build -t kenny:dev .` |
| Smoke-test the container's tools | `docker run --rm --entrypoint /app/smoke-test.sh kenny:dev` |
| Add a migration after a model change (no database needed; commit it with the change) | `dotnet tool restore && dotnet ef migrations add <Name> --project src/Kenny.Core --startup-project src/Kenny.Core --output-dir Data/Migrations` |

`appsettings.Development.json` points Kenny at the development database (`localhost:5433`), the HP and the development Paperless `https://dev.paperless.home.arpa` with the token of its user `kenny` (the *Kenny + fake scanner* launch adds the fake scanner), with `Ocr:Engine` `Compare` (Tesseract and Mistral OCR). Local secrets (Mistral key, Paperless token, database password) live in files outside the repository, such as `~/.config/kenny/mistral_key`; settings name the file, never the secret.

## Project layout

| Path | Contents |
| --- | --- |
| `src/Kenny.Web` | Blazor Web App (interactive server): pages, sign-in, endpoints, hosting. No business logic |
| `src/Kenny.Core` | Everything else, by folder and namespace: `Configuration`, `Data` (the EF Core context `KennyDb` and its migrations), `Jobs`, `Escl`, `Imaging`, `Ocr`, `Ai`, `Rules`, `Paperless`, `Access` (sign-in) |
| `tools/Kenny.FakeScanner` | Simulated eSCL scanner for tests and local runs |
| `tests/Kenny.Tests` | All tests |
| `examples/` | Synthetic examples, such as `context.example.json` |
| `deploy/` | Compose file and deployment templates for the NAS |

A new project needs a reason; prefer a folder in `Kenny.Core`.

## C# conventions

The `.editorconfig` and the analyzers enforce formatting and most style; `dotnet format` fixes it. Beyond that:

**Build**
- Nullable reference types on, warnings are errors, .NET analyzers at `recommended`. Do not suppress a warning without a comment that says why. The null-forgiving `!` only with such a comment.
- Package versions are central in `Directory.Packages.props`. Add a package only when the BCL or an existing package cannot do the job, and say why in the commit message.

**Code**
- File-scoped namespaces matching the folder; one public type per file, file named after it.
- Classes `sealed` unless designed for inheritance. `record` for immutable data. Primary constructors for dependency injection are fine.
- `async` all the way, `CancellationToken` as the last parameter and passed on. Never `.Result`, `.Wait()` or `async void` (Blazor event handlers aside).
- HTTP through typed clients from `IHttpClientFactory`; never `new HttpClient()`. Timeouts and retries are explicit per client, following the design.
- Configuration through the options pattern (`KennyOptions`), validated at start-up; Kenny refuses to start with an invalid configuration rather than failing later.
- Time through `TimeProvider`, randomness (retry jitter) through an injectable source, so tests are deterministic.
- External tools (`ocrmypdf`, `tesseract`) through one process wrapper that uses `ProcessStartInfo.ArgumentList` (never a shell string), a timeout and cancellation, and captures stderr without logging document content.
- Files: job folders with mode 700; write by temp file and rename, so a crash never leaves a half-written file.
- Database: PostgreSQL through `IDbContextFactory<KennyDb>`. The schema changes only through a committed migration, never `EnsureCreated`. Store times from `TimeProvider.GetUtcNow()` (Npgsql accepts only offset zero for `timestamptz`).
- Exceptions for unexpected failures only; expected outcomes (scanner busy, feeder empty, task failed) are results the job runner handles. Never swallow an exception silently.
- Comments explain why, not what. Public types and non-obvious members get a short XML summary.

**Logging**
- `ILogger` with message templates and named placeholders, no string interpolation in log calls.
- Log job IDs, user names, counts, durations, status codes, tokens and costs. Never document content, OCR text, quotations, model replies, reasoning, passwords, tokens or keys.

**Blazor**
- Components are thin: they show state and call services in `Kenny.Core`. Long work runs in the job runner, never in a component or on the circuit.
- UI text is plain English in the markup; no localisation layer until more languages are planned. Keep UI text out of `Kenny.Core`: services return codes or enums that the UI turns into messages, so a later localisation touches only `Kenny.Web`.
- Layouts are designed for the PC first (decision 4). A phone is the exception: narrow screens must stay usable, with stacked sections, but get no separate design work.
- Styling with Tailwind utility classes in the markup, using the theme in `src/Kenny.Web/Styles/app.css` (`lagoon`, `cream`, `ink`, `coral`, `sage`, `honey`, `brick`); no new scoped `.razor.css`. Repeated pieces use the component classes there (`btn`, `card`, `input`, `alert`, `badge`). A class name built at runtime (`badge status-@x`) is invisible to Tailwind and needs an explicit rule in that file. Text keeps 4.5:1 contrast.
- The app's name in UI text and docs is *Kenny*; lowercase `kenny` only for technical names (the Paperless user, the `kenny` command in the container, the hostname, paths, the cookie). Kenny the dog is a boy: he/him, and lines like "Good boy!" are welcome. The tagline is *Kenny – fetch that paper*, without an exclamation mark.

**Domain**
- C# identifiers are English. German JSON keys of the Mistral schema (`titel`, `kurz`, `felder`, …) are mapped with `[JsonPropertyName]`.
- The ported OmNom rules keep their behaviour; deviations are deliberate, documented in `docs/design.md` and covered by parity tests.
- Owner-specific names never appear in code; they belong in `context.json`.

## Tests

- xUnit v3. Test names describe behaviour: `Accept_is_refused_for_a_job_that_is_not_in_review_or_has_no_draft`.
- Unit tests do not touch the network or real services: the fake scanner (in-process), WireMock.Net for Mistral, the in-process fake Paperless (`tests/Kenny.Tests/Paperless/FakePaperless.cs`), temporary folders for jobs. Database tests use the PostgreSQL that Testcontainers starts for the test run (`tests/Kenny.Tests/Data/PostgresFixture.cs`), each in a database of its own; they skip with a clear message when Docker is missing.
- Tests that need `ocrmypdf` or `tesseract` skip with a clear message when the tool is missing; the container smoke test covers them in the image.
- Every bug fix comes with a test that fails without it.
- Synthetic data only. Parity fixtures for the OmNom rules are generated from OmNom's functions: `python3 -I tools/omnom-parity/generate.py` (needs `~/git/omnom-intelligence`). Add a case to `tests/Kenny.Tests/Rules/Parity/cases.json` for every rule change, regenerate, and commit `expected.json` with it.

## Git

Every major development step (a feature, a redesign, a migration, a non-trivial fix) follows the same path: issue → linked branch → pull request → merge. Each step waits for the owner's approval as described above.

1. **Issue first.** `gh issue create` with a short imperative title, the problem, the intended change and a checklist of acceptance criteria. One deliverable per issue. Private data stays out of issues as it does everywhere else.
2. **Branch linked to the issue.** `gh issue develop <n> --base main --name <type>/<n>-<slug> --checkout`, where `<type>` is `feature`, `fix` or `docs` and the slug is a few lowercase words, such as `feature/42-review-side-by-side`. This creates the branch on GitHub, links it to the issue and checks it out locally; start from an up-to-date `main` (`git pull --ff-only origin main`). Do not switch branches while uncommitted work would be lost.
3. **Work on the branch** in small commits. Commit messages: an English subject in the imperative, at most 72 characters, a blank line, then what and why. Before asking to commit: `dotnet build` without warnings, `dotnet test` green, `dotnet format --verify-no-changes` clean, docs updated, and the diff reviewed for private data.
4. **Pull request.** `gh pr create --base main --fill` with a body that summarises what and why, lists what was verified (tests, fake scanner, development Paperless) and ends with `Closes #<n>` so the merge closes the issue. Address review comments on the same branch.
5. **Merge** with `gh pr merge <pr> --merge --delete-branch`, then `git checkout main && git pull --ff-only origin main && git push local-backup main` so the Forgejo backup follows.

Tiny fixes (a typo, a broken link) may skip the issue and go straight to a branch and pull request; anything that changes behaviour, configuration or deployment does not.
