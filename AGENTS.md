# Kenny: instructions for coding agents and contributors

Kenny scans documents with AirScan (eSCL), enhances them, runs OCR, proposes metadata with Mistral and keeps them, with their texts and metadata, once a person has reviewed and accepted them. It no longer uploads to Paperless-ngx (decision 24); the Paperless archive comes in later through a one-time import. Read [docs/design.md](docs/design.md) before changing behaviour; it records the owner's decisions. The background and the rules carried over from OmNom Intelligence (`~/git/omnom-intelligence`) are in [docs/history/scan-app-handover.md](docs/history/scan-app-handover.md); OmNom's `intelligence.sh` and `tests/test_offline.py` are the specification for the ported rules. [docs/development.md](docs/development.md) has the developer set-up.

## Working rules

- **Git approval:** work off `dev` does not require owner approval for commits, pushes, feature/fix/docs pull requests or merges into `dev`. Pull requests and merges into `main` require owner action. The repository is on GitHub (`github.com/red-dot-camel/kenny`, remote `origin`): use `gh`. The owner's Forgejo (`git.home.arpa/uwe/kenny`) is the remote `local-backup`; push `main` there after each merge from `origin/main`, and open no pull requests on it. Major development steps go issue → linked branch → pull request → merge, see [Git](#git).
- **Private data stays out.** No credentials, tokens, real documents, OCR text, model replies or the real `context.json` in Git, test fixtures, logs or the conversation. Only counts, IDs and field names may appear in chat. Never ask for a token; give commands that read it without echoing (`read -rs`). Test data is synthetic.
- **No paid requests without the owner's go-ahead.** Develop against the fake scanner and mocked Mistral and Paperless APIs. Standing go-ahead (2026-12-19): Mistral OCR and chat on test documents only, against the development Paperless, once the pipeline works against the mocks. Live Mistral requests may be used during development from the start, up to 5 USD per development day (`Mistral:DailyLimitUsd` in `appsettings.Development.json`, enforced by Kenny); raising it needs the owner.
- **Paperless:** the development instance `https://dev.paperless.home.arpa` first; production only with the owner's go-ahead.
- **The NAS:** the owner runs commands there in a short interactive SSH session (`admin-user@omnom`; `git` only in a login shell, `sudo` needs a terminal). Long tasks must run unattended. Commands for the owner print no secrets and are safe to repeat.
- **Language:** English throughout code, comments, docs and commit messages. The web UI is localized in English and German through the `.resx` catalogs in `src/Kenny.Web/Resources`; archive metadata (titles, summaries, document types, tags, custom field names) and the Mistral prompt and JSON schema keys remain German, as in OmNom.
- Keep changes focused. Update `docs/design.md` when behaviour or configuration changes, `docs/development.md` when the developer set-up changes, and `README.md` when status, deployment or layout change; each fact lives in one document, the others link to it. Do not claim something works on the NAS or with a real scanner unless it was observed there.

## Development loop and layout

Kenny builds, runs and is tested **locally**; the Docker image is built locally only on request. GitHub Actions builds and tests the image; only a GitHub release publishes it, and publishing one needs the owner's approval ([docs/deployment.md](docs/deployment.md#publishing-a-release)). Every command, the private files in `~/.config/kenny/`, the development database, VS Code debugging, the fake scanner and the development Paperless are described once, in [docs/development.md](docs/development.md); the project layout is in the [README](README.md#project-layout). The essentials:

```bash
docker compose -f deploy/dev/compose.yml up -d --wait   # development database
dotnet build && dotnet test --project tests/Kenny.Tests/Kenny.Tests.csproj -- --filter-namespace "Kenny.Tests.Jobs*"   # only the area you changed
dotnet watch --project src/Kenny.Web                    # with the fake scanner: dotnet run --project tools/Kenny.FakeScanner
```

A new project needs a reason; prefer a folder in `Kenny.Core`, named after its namespace. `Kenny.Web` holds no business logic.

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
- Log job and account IDs, counts, durations, status codes, token counts and costs. Never user names, document content, OCR text, quotations, prompts, model replies, reasoning, passwords, tokens or keys.

**Blazor**
- Components are thin: they show state and call services in `Kenny.Core`. Long work runs in the job runner, never in a component or on the circuit.
- Put user-visible web text, accessibility labels and dynamic copy in the `Messages` resource catalogs, not inline in markup or JavaScript. Keep UI text out of `Kenny.Core`: services return codes or enums that `Kenny.Web` turns into localized messages.
- Layouts are designed for the PC first (decision 4). A phone is the exception: narrow screens must stay usable, with stacked sections, but get no separate design work.
- Styling with Tailwind utility classes in the markup, using the theme in `src/Kenny.Web/Styles/app.css` (`lagoon`, `cream`, `ink`, `coral`, `lilac`, `sage`, `honey`, `brick`); no new scoped `.razor.css`. Repeated pieces use the component classes there (`btn`, `card`, `input`, `alert`, `badge`). A class name built at runtime (`badge status-@x`) is invisible to Tailwind and needs an explicit rule in that file. Text keeps 4.5:1 contrast.
- The app's name in UI text and docs is *Kenny*; lowercase `kenny` only for technical names (the Paperless user, the `kenny` command in the container, the hostname, paths, the cookie). Kenny the dog is a boy: he/him, and lines like "Good boy!" are welcome. The tagline is *Kenny – fetch that paper*, without an exclamation mark.

**Domain**
- C# identifiers are English. German JSON keys of the Mistral schema (`titel`, `kurz`, `felder`, …) are mapped with `[JsonPropertyName]`.
- The ported OmNom rules keep their behaviour; deviations are deliberate, documented in `docs/design.md` and covered by parity tests.
- Owner-specific names never appear in code; they belong in `context.json`.

## Tests

- xUnit v3. Test names describe behaviour: `Accept_is_refused_for_a_job_that_is_not_in_review_or_has_no_draft`.
- Unit tests do not touch the network or real services: the fake scanner (in-process), WireMock.Net for Mistral, the in-process fake Paperless (`tests/Kenny.Tests/Paperless/FakePaperless.cs`), temporary folders for jobs. Database tests use the PostgreSQL that Testcontainers starts for the test run (`tests/Kenny.Tests/Data/PostgresFixture.cs`), each in a database of its own; they skip with a clear message when Docker is missing.
- Run only the tests a change needs, at every stage: locally the changed area, in CI the fast suite on feature pull requests, and the full suite plus the image test only on the release pull request into `main` and at publishing ([docs/development.md](docs/development.md#build-test-run)).
- With rootless Docker (the workstation), database tests need `DOCKER_HOST=unix:///run/user/$(id -u)/docker.sock` and `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/run/user/$(id -u)/docker.sock` in the environment; keep Ryuk enabled. Without them Testcontainers mounts the missing `/var/run/docker.sock` into Ryuk and every database test fails with `invalid mount config for type "bind"` (see [docs/development.md](docs/development.md#build-test-run)).
- Tests that need `ocrmypdf` or `tesseract` skip with a clear message when the tool is missing; the container smoke test covers them in the image.
- Every bug fix comes with a test that fails without it.
- Synthetic data only. Parity fixtures for the OmNom rules are generated from OmNom's functions ([docs/development.md](docs/development.md#parity-fixtures)). Add a case to `tests/Kenny.Tests/Rules/Parity/cases.json` for every rule change, regenerate, and commit `expected.json` with it.

## Git

Every major development step (a feature, a redesign, a migration, a non-trivial fix) follows the same path: issue → linked branch → pull request → merge. Work from `dev` is autonomous; it waits for no owner approval. Pull requests into `main` and merges into `main` are owner-controlled releases. GitHub does not enforce this: branch protection is not available for this private repository on its current plan. Never push to `main` directly, force-push it or delete it. Keep the privacy, paid-request, production and verification rules in force.

1. **Issue first.** `gh issue create` with a short imperative title, the problem, the intended change and a checklist of acceptance criteria. One deliverable per issue. Private data stays out of issues as it does everywhere else.
2. **Branch linked to the issue.** `gh issue develop <n> --base dev --name <type>/<n>-<slug> --checkout`, where `<type>` is `feature`, `fix` or `docs` and the slug is a few lowercase words, such as `feature/42-review-side-by-side`. This creates the branch on GitHub, links it to the issue and checks it out locally. Start from an up-to-date `dev` (`git pull --ff-only origin dev`). Do not switch branches while uncommitted work would be lost.
3. **Work on the branch** in small commits. Commit messages: an English subject in the imperative, at most 72 characters, a blank line, then what and why. Before asking to commit: `dotnet build` without warnings, the tests of the changed area green (not the whole suite; the Docker-backed `Kenny.Tests.Data` namespace only when you touched the database, a migration or a query), `dotnet format --verify-no-changes` clean, docs updated, and the diff reviewed for private data.
4. **Pull request.** `gh pr create --base dev --fill` with a body that summarises what and why, lists what was verified (tests, fake scanner, development Paperless) and ends with `Closes #<n>` so the merge closes the issue. Address review comments on the same branch.
5. **Merge** with `gh pr merge <pr> --merge --delete-branch`, then `git switch dev && git pull --ff-only origin dev`.

`dev` is the integration branch: completed features, fixes and documentation are merged into `dev`; `main` is the release branch and is not a feature integration branch. For a release, open a pull request from `dev` to `main`, verify the combined result and merge it with owner approval, always with a merge commit: `gh pr merge <pr> --merge`, without `--delete-branch`. Never squash or rebase a release: `main` then loses its link to `dev`, and the next release conflicts with changes it already contains. After merging a release into `main`, run `git switch main && git pull --ff-only origin main && git push local-backup main` so the Forgejo backup follows.

For parallel agent work:

- Give every agent one linked issue, branch and isolated worktree. A child is complete when it reports its PR after the branch is verified, committed and pushed; do not send another "finish" or "recover" turn after that point.
- Monitor active children by session state while they work, then by the linked PR. Send follow-ups only while a child is running or explicitly waiting for input.
- Merging with `--delete-branch` removes the linked worktree after the PR is complete. A child turn that fails against that removed worktree is a cleanup artefact, not an implementation failure.
- After a merge, verify the PR commit and main, then archive the completed child chat. Archive redundant stale-error chats too, once the corresponding PR and main are verified.

Tiny fixes (a typo, a broken link) may skip the issue and go straight to a branch and pull request; anything that changes behaviour, configuration or deployment does not.
