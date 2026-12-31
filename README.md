# Kenny

*Kenny – fetch that paper*

**Product page:** <https://red-dot-camel.github.io/kenny/> (source in [`site/`](site/))

Kenny is a private, self-hosted document archive for your household. Scan the paper that arrives in
the post, drop in a PDF, check what Kenny understood, and find it again years later by typing a few words.
Your documents stay on your own NAS or server.

**Status:** operational alpha. The owner [confirmed version 0.2.0 on the NAS](docs/operations/nas.md)
on 23 December 2026; development has moved on since. The features below describe development, not a particular release.

## Who Kenny is for

Kenny is made for **single people, couples and families** who want their paperwork in order without
becoming archivists: insurance letters, tax papers, school notices, warranties, medical bills.

- **Single people:** one account, one inbox, one place for everything.
- **Couples and families:** each person has an account; the household shares one archive, and admins manage the accounts.
- **Not an enterprise system:** no teams, projects or approval chains. If you can run one Docker project, you can run Kenny.

### Philosophy

- **Workflow first.** Paper follows one path: *capture → read → review → archive → find*. Everything new waits in the same inbox until a person accepts it, so nothing is filed wrongly behind your back.
- **Easy.** Press scan, check, accept. Kenny proposes titles, correspondents, dates and tags; you correct only what is wrong.
- **You own it.** Originals are kept unchanged. The archive is yours independently of any AI provider and can be exported as one file at any time.
- **AI helps, people decide.** AI proposes and explains with page citations. If a provider is unreachable or the budget is used up, capture, review and search keep working.
- **Private by design.** No cloud account is needed to run Kenny. Only what an AI step needs leaves your network; you can switch AI off or point it at a local model.

## What Kenny does

- **Capture:** scans from the glass or feeder of a network scanner, takes several PDFs at once, or picks up files from a watched folder. Every PDF becomes a job of its own with an unchanged original; exact duplicates are flagged, never merged. Scanners are set up on *Settings → Scanners*. Two scanner backends exist: direct eSCL (AirScan/Mopria) and **SANE** (`sane-airscan`), the latter for devices that are picky about eSCL.
- **Watched folder:** an optional shared folder on the NAS ([Compose add-on](deploy/compose.intake.yml)) turns PDFs dropped there, for example by a scanner's "scan to SMB", into review jobs for a chosen account.
- **Read:** enhances the pages and runs OCR, or reuses the text layer of a PDF when it is usable. An AI model (Mistral today) proposes the metadata, and local rules check it. A shared daily budget limits the cost.
- **Correspondents:** one clean list of senders. Rename, merge duplicates (aliases and merge chains are handled consistently) and get a clear message when a name is already taken.
- **Tag:** decides tags by rules the household writes on *Settings → Tags*. Each tag is filled in, only suggested or left to people. Rules can be tried before saving, and a rule that is often wrong is demoted to suggestions.
- **Review:** drafts are saved, so a review can continue on another device.
- **Archive:** *Accept* files the document in Kenny's own archive, with a viewer and a correction history.
- **Search fast:** typing searches without Enter, with filters (correspondent, type, tags, dates, amounts), typo tolerance and ranked results with the matching passage. The search data is derived inside PostgreSQL, kept current automatically and can be rebuilt with one command ([details](docs/deployment.md#search-data)). *Ask Kenny* answers questions about selected documents, cites document and page, does the arithmetic locally and says when evidence is missing.
- **Private or shared:** each document is visible to the household by default, or private to its owner. Deleting moves a document to a trash first; only an administrator can remove it for good.
- **Maintenance:** ranked suggestions for improving the archive, in sessions that can be interrupted and resumed.
- **One-file backup and move:** exports everything (documents, metadata, history) into one documented ZIP file and restores it into a new Kenny, also years later ([export and import](docs/portable-archive.md)). Keep a copy of that file somewhere safe.

The web interface is in English and German. Users sign in with Kenny accounts, which admins manage on *Settings → Accounts*.

## Set up Kenny on a NAS or Docker server

Kenny runs as a small [Docker Compose project](deploy/docker-compose.yml) of three containers: the
**app**, a **PostgreSQL** database (only the app can reach it) and a one-shot **migrate** step that
prepares the database. Everything lives in one folder you can back up.

**You need:** a NAS or server with Docker Engine 24 and Compose 2.20 or later (`linux/amd64`), about 2 GB
of free memory, a scanner on the same network (optional, PDF upload works without), an HTTPS reverse proxy
(for the installable app and secure sign-in), and optionally a [Mistral](https://mistral.ai) API key for the AI steps (**request Zero Data Retention for it, see below**).

| Platform | How |
| --- | --- |
| **Synology** (DSM 7, *Container Manager*) | The tested platform (DS918+). Enable SSH, run the commands below as root. Use *Control Panel → Login Portal → Reverse Proxy* for HTTPS. |
| **QNAP** (*Container Station*) | The same Compose project works in Container Station or over SSH. Use a folder like `/share/Container/kenny` as `KENNY_DIR`. Not yet tested by the owner; reports welcome. |
| **Any Linux server** | Install Docker, use a folder such as `/srv/kenny`, and put Caddy, Traefik or nginx in front for HTTPS. |

**1. Prepare the folder** (Synology path shown; change `K` for QNAP or a server):

```bash
K=/volume1/docker/kenny
mkdir -p $K/data $K/context $K/postgres $K/secrets
(umask 077; openssl rand -hex 32 | tr -d '\n' > $K/secrets/postgres_password)
(umask 077; : > $K/secrets/mistral_key)   # new installations only; the UI can store the key
chown -R 1654:1654 $K/data $K/context $K/secrets
chown 999:999 $K/postgres
chmod 700 $K/data $K/context $K/secrets $K/postgres && chmod 400 $K/secrets/*
```

**2. Get the Compose files** from the [`deploy/`](deploy/) folder, copy `deploy/.env.example` to `.env`
and set at least `KENNY_IMAGE` (a [published release](docs/operations/releases.md), pinned by digest),
`KENNY_DIR`, `KENNY_ALLOWED_HOSTS` (your Kenny host name), `TZ` and, if you have one, `KENNY_SCANNER_URL`.
For a **new archive**, set `COMPOSE_FILE=docker-compose.yml:compose.fresh.yml` in that instance's `.env`.
The [fresh-install overlay](deploy/compose.fresh.yml) defaults to **No AI**, and the mounted Mistral key file can
remain empty. Keep the same `.env` for later starts and upgrades. To add the watched folder, append
`:compose.intake.yml` to the file list. Do not add the fresh overlay to an existing installation or restore destination.

**3. Start and create the first account:**

```bash
docker compose up -d --wait
docker exec -it kenny /app/kenny accounts add yourname --admin --language en
```

**4. Point your reverse proxy** at `127.0.0.1:8020` and open Kenny in the browser. Add the scanner on
*Settings → Scanners* if you did not set it in `.env`. [Install Kenny as an app](#install-kenny-as-an-app) on your phone or computer.

> [!IMPORTANT]
> **Request Zero Data Retention (ZDR) from Mistral before you scan real documents.** Kenny sends page text and images to Mistral,
> and ZDR is not on by default. See below.

**Get a Mistral API key (optional).** Mistral reads your pages and proposes titles, correspondents and tags.
Create an account at [console.mistral.ai](https://console.mistral.ai), add billing (usage is paid per request, so set a
modest budget there too), open *API keys* and create a key. Over your trusted HTTPS connection, sign in
to Kenny as an administrator and use *Privacy & AI Center → Guided setup → Mistral* to save or replace the key.
Existing [deployment key files](docs/operations/nas.md#storage-and-secrets) still work. Kenny has its own daily cost cap
(default 2 USD, adjustable under *Privacy & AI Center → AI usage & limits*). Keep **No AI** for local OCR and
manual review. Document text and, if remote OCR is enabled, page images go to Mistral, so
request **Zero Data Retention (ZDR)**: Mistral then does not store your requests and replies after processing. ZDR is not a switch in Kenny
or a checkbox at sign-up. It is an agreement on your Mistral organisation, which you request from Mistral (see their
[privacy and data-retention documentation](https://help.mistral.ai) and contact their support or sales team from the console,
naming your organisation and the API products you use). Ask explicitly whether it covers **OCR** as well as chat completions and
embeddings, because the scope can differ per product. Until it is confirmed, treat scanned pages as shared with a third-party processor
and use [no-AI mode](#ai-providers-local-models-and-no-ai-mode) or a local model for sensitive documents.

**The first account.** Nobody can sign in until an account exists. Step 3 creates it: replace `yourname`, use `--language de`
for a German interface, and type the password at the prompt (it is never echoed or stored in the command history).
Add more family members later as an administrator on *Settings → Accounts*. If an administrator password is lost,
see [account recovery](docs/security/access-and-data.md#administration).

Kenny listens on loopback only, because it trusts the proxy's forwarded headers; do not publish the port to the internet.
Full details, upgrades, rollback, health checks and restore: [NAS runbook](docs/operations/nas.md) and
[deployment](docs/deployment.md). Back up before every upgrade.

### Install Kenny as an app

On a supported browser, choose **Install Kenny** in the app. Kenny appears in the desktop application
launcher or mobile home screen and opens in standalone mode. If the browser does not expose a native
prompt, use its install-app menu; on iOS or iPadOS, use Safari's Share → **Add to Home Screen**.
Installation is optional and Kenny remains a normal server-rendered browser application.

PWA installation requires HTTPS and a certificate trusted by the device. For the private
`kenny.home.arpa` deployment, trust the NAS/private certificate chain on each device. Plain HTTP is
supported for development on `localhost`, but does not enable installation from another host.

The installed app is not an offline archive. It needs the Kenny server for sign-in, documents,
uploads, scanning, search and editing. If the server is unreachable, Kenny shows a branded page that
asks the user to reconnect; the service worker stores only that public page and PWA icons, never
private document or account responses. New application code is fetched from the network and workers
update without reloading active work.

Installation details and platform-dependent browser menus differ:

| Platform | Expected path | Validation needed |
| --- | --- | --- |
| Windows / Linux | Chrome or Edge: **Install Kenny** / install-site-as-app action | Real OS launcher and standalone check per device |
| macOS | Supported Chrome, Edge or Safari installation action; Safari menu names vary by release | Real Dock/launcher and trusted-certificate check |
| Android | Chrome or Edge native install prompt | Real home-screen and standalone check |
| iOS / iPadOS | Safari Share → **Add to Home Screen** | Real home-screen check; no programmatic prompt |

**Still open:** Kenny reads Paperless-ngx for a one-time migration; it does not upload to it.
A real development-export rehearsal and an owner-run NAS restore are still needed before
[cutover](docs/development-plan.md#4-maintenance-bring-the-paperless-archive-home).

## AI providers, local models and no-AI mode

AI is optional. Administrators can choose **Mistral**, **Local model**, or **No AI** and set a Mistral API key under
[*Privacy & AI Center*](docs/design.md#settings). Until a mode is saved there, chat tasks
(metadata proposals, tagging, *Ask Kenny*) use `Kenny:Ai:Provider` (environment variable
`Kenny__Ai__Provider`, [configuration](docs/design.md#configuration)):

| Provider | What it is |
| --- | --- |
| `Mistral` (default) | Hosted. Also used for embeddings and optional remote OCR. Supply the key in Settings or a configured secret file; the daily budget caps estimated cost. |
| `Local` | OpenAI-compatible chat on a trusted local server. In Settings, enter its private or loopback IP URL ending in `/v1/` and its model ID. Kenny does not use cloud embeddings or a hosted chat fallback in this mode. |
| `OpenAiCompatible` | OpenAI itself, or **a local model** served by Ollama, llama.cpp, LM Studio or vLLM. Set `Kenny:Ai:Url` to its `/v1/` base and `Kenny:Ai:Model`; loopback and `.local` addresses need no key. Capability flags let you switch off request fields a local server rejects. Experimental, untested. |
| `None` | **No AI**. No key required and no new remote AI requests. Scans still go through local OCR into manual review, and full-text search works. |

Document OCR is a separate setting (`Kenny:Ocr:Provider`): local Tesseract by default in production, or Mistral OCR. Use **Local model** with
Tesseract to keep both OCR and chat on your own hardware. Speed and quality depend on your model.

**Still to come** ([vision](docs/vision.md)): supported Lumo integration, followed by Azure, OpenAI and Anthropic settings.
Per-task provider selection, local embeddings and a local OCR model remain future work. Whatever the provider, every result stays a proposal that a person
reviews, with citations, recorded provider and model, and cost limits.

## Documents

| Task | Start here |
| --- | --- |
| Understand the application | [Architecture and data flow](docs/architecture/overview.md), [owner decisions](docs/architecture/decisions/owner-decisions.md), [behaviour and configuration](docs/design.md) |
| Run and verify a change | [Workstation and dev container](docs/development.md), [tests and rehearsals](docs/testing/verification.md) |
| Know what Kenny owes its users | [Trust Contract](docs/engineering/trust-contract.md) and the current [assessment](docs/engineering/trust-assessment.md) |
| Contribute | [Agent instructions and coding conventions](AGENTS.md), [working agreements](docs/engineering/working-agreements.md), [definition of done](docs/engineering/definition-of-done.md) |
| Explore AI-assisted engineering | [Incremental HVE adoption](docs/engineering/hve-adoption.md) |
| Check access or data handling | [Accounts, archive visibility, provider requests and diagnostics](docs/security/access-and-data.md) |
| Move to another Kenny or read an export | [Export, restore, archive format and compatibility](docs/portable-archive.md) |
| Ship and operate | [Image and schema](docs/deployment.md), [CI and releases](docs/operations/releases.md), [NAS runbook](docs/operations/nas.md) |
| Understand product direction | [Vision](docs/vision.md), [roadmap and acceptance checks](docs/development-plan.md), [UI plan](docs/ui-plan.md) |
| Trace migration history | [Paperless import contracts](docs/paperless-import-notes.md), [architecture comparison](docs/history/paperless-architecture-review.md) and [earlier handovers](docs/history/) |

## Quick start

1. Install the [.NET 10, OCR, PDF and Docker prerequisites](docs/development.md#prerequisites)
   or open the [VS Code dev container](docs/development.md#vs-code-dev-container).
2. On the workstation, create the [database password file and start PostgreSQL](docs/development.md#database).
   The dev container has its own service.
3. Create the [first administrator](docs/development.md#sign-in) once.
4. [Build and run with the fake scanner](docs/development.md#build-test-run), or use **F5**
   with [Kenny + fake scanner](docs/development.md#vs-code). Sign in at `http://localhost:5080`.
   Use synthetic documents. No Mistral key or Paperless account is needed.

## Configuration

See the [configuration table](docs/design.md#configuration) and [saved settings](docs/design.md#settings)
for precedence. Configure secret file paths, not values. The [development context](examples/context.example.json)
is synthetic. Keep the real context outside Git.

## Releases and operations

The quick guide is [above](#set-up-kenny-on-a-nas-or-docker-server). For the owner's own GitOps pipeline:

[Publishing a release](docs/operations/releases.md#publishing-a-release) runs the single main-push
build, publishes the tested image privately to GHCR and creates the release. A stable release proposes
its digest in an infrastructure PR. Doco-CD
deploys after the owner merges that PR. See [first installation](docs/operations/nas.md#first-installation)
for the account and backfill commands. [Back up before upgrading](docs/operations/nas.md#upgrades-and-rollback).
The [local restore check](docs/testing/verification.md#local-recovery-rehearsal) uses synthetic data;
it does not replace the [NAS restore rehearsal](docs/operations/nas.md#restore-rehearsal-before-cutover).

## Project layout

| Path | Contents |
| --- | --- |
| `src/Kenny.Web` | Blazor Web App (interactive server): pages, sign-in, endpoints, hosting. No business logic |
| `src/Kenny.Core` | Domain services and workers by namespace: capture and jobs, OCR, AI, metadata rules, tags, archive storage, research, maintenance, read-only Paperless import, settings and accounts, portable export and import (`Transfer`). `Data` holds `KennyDb` and migrations; `Backup` is a package foundation, not an application backup workflow |
| `tools/Kenny.FakeScanner` | Simulated eSCL scanner for tests and local runs |
| `tools/Kenny.RecoveryRehearsal` | Synthetic database, job and archive restore verifier; used by `tools/recovery-rehearsal.sh` |
| `tools/image-test`, `tools/publish-image.sh` | Test the production image on Docker Engine 24.0.2 and publish it; used by GitHub Actions |
| `tools/stability-probe` | Playwright check that pages keep their prerendered content when the interactive circuit starts; see [Build, test, run](docs/development.md#build-test-run) |
| `tools/check-workflows.sh` | Lints the GitHub Actions workflows with a pinned actionlint container |
| `tools/promote-release.py` | Proposes a release for production in the infrastructure repository; used by GitHub Actions |
| `tools/dev-database.sh` | Starts and stops the development database; used by the VS Code tasks |
| `tools/paperless-dev` | Creates the `kenny` user in the development Paperless |
| `tests/Kenny.Tests` | The .NET tests |
| `tests/test_*.py` | Tests of the release promotion and development database scripts |
| `deploy/` | Production Compose project with its environment example and optional Paperless network, the container's `kenny` command and health check, the development database (`deploy/dev/compose.yml`) and the image smoke test |
| `.github/` | GitHub Actions workflows and Copilot guidance |
| `.devcontainer/` | VS Code development container with .NET, OCR tools, PostgreSQL and isolated named storage |
| `docs/` | Documentation (above); `docs/context.example.json` is the format reference from the handover |
| `examples/` | Synthetic examples |

## Upgrade notes

Both changes predate the first release, 0.1.0; they matter only for a development installation from before then.

**2026-12: SQLite to PostgreSQL.** The pre-release switch did not import `kenny.db` or
`settings.db`. It started with an empty job list, configuration defaults and a one-time context
import. Cleanup of obsolete SQLite files and job folders was manual, not a step for subsequent
upgrades. `Kenny:Database:*` and a password file replaced `Jobs:Database` and `Settings:Database`.

**2026-12: Kenny's own accounts.** The Paperless sign-in is gone ([decision 25](docs/architecture/decisions/owner-decisions.md)). Nobody can sign in until the first account exists; create it as in the [quick start](#quick-start). The setting `Paperless:SignInGroup` is gone and a saved value is ignored. The Paperless group `kenny-users` and the permissions `view_user` and `view_group` of the Paperless user `kenny` are no longer needed.

## Licence

MIT; see [LICENSE](LICENSE).
