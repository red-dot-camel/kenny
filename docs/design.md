# Kenny: design

Status: living document. Written on 2026-12-19 as the draft the owner approved, and kept current with every change in behaviour or configuration since; the decisions table records what changed and when. Developer set-up is in [development.md](development.md), the plan for the screens in [ui-plan.md](ui-plan.md).

Kenny is a web app that scans documents with AirScan (eSCL), enhances them, runs OCR, proposes metadata with Mistral, lets a person review the proposal and keeps the accepted document with its texts and metadata. Kenny no longer uploads to Paperless-ngx (decision 24); the Paperless archive comes into Kenny later through a one-time import. The decisions and lessons carried over from OmNom Intelligence are in [history/scan-app-handover.md](history/scan-app-handover.md).

## Owner decisions (2026-12-19)

| # | Question | Decision |
| --- | --- | --- |
| 1 | Repository | `kenny` on GitHub, `github.com/red-dot-camel/kenny` (moved 2026-12-20); the Forgejo repository `git.home.arpa/uwe/kenny` stays as the backup remote `local-backup` |
| 2 | Review screen | Every document is reviewed before it is accepted (changed on 2026-12-20 from before upload, decision 24) |
| 3 | UI language | English and German web interfaces; the language is an account preference; pages before sign-in follow the browser language, otherwise English. Document metadata and the German OmNom/Mistral contract stay German (changed on 2026-12-21 from English only; browser language before sign-in since 2026-12-23) |
| 4 | Devices | PC first; a phone is the exception and gets a usable, simpler layout. No PWA for now (changed on 2026-12-19 from phone and PC as a PWA) |
| 5 | Access | Kenny's own accounts (decision 25). Until 2026-12-20: sign-in with the user's own Paperless credentials |
| 5 | Document owner | None: uploaded documents have no owner, so every Paperless user sees them. Void since 2026-12-20: Kenny uploads nothing (decision 24) |
| 6 | Paperless API user | A new dedicated user, `kenny` |
| 7 | AI passes | One pass with `reasoning_effort: "high"` and the complete OCR text. Tags will get a request of their own (decision 28) |
| 8 | OCR | Mistral OCR by default (see the gate in [OCR](#ocr)) |
| 9 | Scanners | Generic eSCL, capabilities read at runtime. HP checked on 2026-12-19 (see [Scanners and capabilities](#scanners-and-capabilities)); no replacement chosen yet |
| 10 | Scan storage | Kept: an accepted job keeps its PDF, both OCR texts and the reviewed values until the archive takes them over; retention never deletes it (changed on 2026-12-20 from deleted after the upload, decision 24). Amended on 2026-12-23 (decision 29): the administrator's garbage collection removes an accepted job, its row and its whole folder, once every document linked to it is permanently removed |
| 11 | Presets | A4, 300 dpi, colour. Glass page by page, one-sided feeder and two-sided feeder (expanded on 2026-12-20) |
| 12 | Reviewer | Recorded in the job: who accepted it and when (`ReviewedBy`, `Reviewed`) (changed on 2026-12-20 from the uploader in the job log, decision 24) |
| 13 | Paperless full text | Dropped on 2026-12-20 with the upload (decision 24): both OCR texts are kept with the job. It was a choice per job between Mistral's text as the document's `content` and Paperless's Tesseract text layer; see [paperless-import-notes.md](paperless-import-notes.md) |
| 14 | Sign-in group | Only members of one Paperless group may sign in. Void since 2026-12-20: Kenny's own accounts decide who may sign in (decision 25) |
| 15 | Page by page | From the glass (platen) |
| 16 | Limits | 2 USD of estimated Mistral cost per day; only abandoned empty jobs expire after 14 days by default (I1, #19) |
| 17 | Hostname | `kenny.home.arpa` |
| 18 | OCR in the prototype | Both engines on every job, to compare them, with test documents only while the owner checks retention for Mistral OCR. The tie to the development Paperless (`Paperless:TestTargets`) went with the upload on 2026-12-20 |
| 19 | HP presets | The HP supports glass page by page and a one-sided feeder; two-sided feeder scanning needs a duplex scanner (changed on 2026-12-20) |
| 20 | Live Mistral during development | Real Mistral requests during development, not only mocks, up to 5 USD per development day (`Mistral:DailyLimitUsd` in the development settings; production keeps decision 16). Still test documents only, until retention for OCR is confirmed |
| 21 | Name and look | The app is *Kenny* (capital K), after a friend's fluffy dog. His portrait is the logo. The tagline *Kenny – fetch that paper* remains on sign-in but is omitted from the main navigation and home page. The UI uses Tailwind CSS with a palette that complements the portrait |
| 22 | Settings in the UI | Settings pages for general settings, scanners and presets, and the archive context. Changes are stored in Kenny's database and override the configuration files; every user who may sign in may change them. The archive context moves into the database and is exported to `context.json` after every change, for OmNom. The safety gates of decision 18 and all secrets stay in the files |
| 23 | Database (2026-12-20) | PostgreSQL with `pgvector` is Kenny's only database, following decision A2 of [paperless-architecture-review.md](paperless-architecture-review.md); the two SQLite files are gone. One context (`KennyDb`), one schema, one migration history; names in `snake_case`. The schema changes only through EF Core migrations, applied at start, so no data is dropped on a schema change. Existing SQLite data is not carried over |
| 24 | No Paperless upload (2026-12-20) | Kenny uploads nothing to Paperless and there is no parallel upload to Kenny and Paperless; this reverses A1 of [paperless-architecture-review.md](paperless-architecture-review.md). A job ends with *Accept* in the review: it becomes `Done`, records the reviewer and keeps its folder. The review works without Paperless (no Paperless catalog, no full-text choice); `Paperless:TestTargets` and the marker settings are gone. Kenny keeps the read side of its Paperless client for the later import and the sign-in. What the upload taught is in [paperless-import-notes.md](paperless-import-notes.md) |
| 25 | Own accounts (2026-12-20) | Kenny has its own accounts in place of the Paperless sign-in (decisions 5 and 14), with no fallback to Paperless. Admins manage accounts on *Settings → Accounts*; everyone changes their own name and password. The first account, and a lost admin password, come from a command in the container (`kenny accounts …`), so nobody on the network can claim an empty Kenny. Brought forward from roadmap item 7 of [history/archive-foundation-handover.md](history/archive-foundation-handover.md) |
| 26 | Shared AI capabilities (2026-12-20) | Mistral is first; reusable task chat goes through `Microsoft.Extensions.AI.IChatClient`, while OCR stays separate. Every logical task records its source, provider, model, prompt and check versions, safe per-value decisions and cost. Missing or local providers leave local OCR and manual review usable. OCR and chat share one concurrent daily budget |
| 27 | Deployment (2026-12-22) | Production on the NAS uses GitHub Actions for CI, GitHub Container Registry for images and Doco-CD for pull-based Compose deployments. Kenny runs as a non-root container; a one-shot migration step precedes it (see [Deployment on the NAS](#deployment-on-the-nas)). Only a published GitHub release publishes an image, privately. After successful publication and private-package verification, stable releases propose that exact digest in an infrastructure PR using a repository-scoped GitHub App; promotion never merges, downgrades or connects to the NAS. Only the owner's approved merge deploys it. Setup and retry safeguards are in [deployment.md](deployment.md#production-promotion-setup) |
| 28 | AI tagging (2026-12-22) | Tags are Kenny's own: each has a rule, the subjects it covers, a reach and a mode, edited on *Settings → Tags* (see [Tags](#tags)). A new or wiped archive starts with general household tags in English or German (2026-12-23); OmNom's `tagregeln` is imported only on request and is no longer kept in step, which changes decision 22 for tags. Kenny proposes tax tags; `Bezahlt` and `ToDo` stay manual, which changes the ported OmNom rule. Tags will be decided in an AI request of their own after the metadata request, which changes decision 7 for tags and is not built yet (#142). Every document is still reviewed (decision 2) |
| 29 | Trash and garbage collection (2026-12-23) | The owner of a document can move it to a trash and restore it; nobody else can, an administrator included. Only an administrator removes the trash permanently, for every account at once, with a typed confirmation on *Settings → Garbage collection* while Kenny holds its exclusive lock. A removed document's source key is never filed again. See [Trash and garbage collection](#trash-and-garbage-collection) |
| 30 | Paperless AI refresh (2026-12-24) | The one-time Paperless import still defaults to exact mapping. Its separate opt-in AI mode reruns Kenny OCR and the metadata request, automatically files only locally valid title, summary, date, correspondent and document type proposals, and keeps imported tags and supported custom fields exactly. This import-only automatic filing is an explicit exception to interactive review in decision 2. It uses the shared spending limit, pauses at the daily limit and never runs the separate tag request. Scanned bytes and complete Paperless source metadata remain unchanged |

## Architecture

```mermaid
flowchart LR
    U["Browser<br/>(PC; phone as exception)"] <-->|"Blazor Server<br/>SignalR over HTTPS"| W["kenny container"]
    W -->|"eSCL over HTTP"| S["Scanner<br/>(HP 3102fdw, …)"]
    W -->|"OCR (separate capability)"| MO["Mistral OCR<br/>/v1/ocr"]
    W -->|"IChatClient task chat"| MC["Mistral chat completions"]
    W -.->|"Read only, for the later import<br/>http://webserver:8000"| P["Paperless-ngx"]
    W --- V[("Volume: jobs,<br/>data protection keys")]
    W <-->|"Npgsql"| DB[("PostgreSQL + pgvector<br/>jobs, archive, costs, settings")]
    C["context.json<br/>(private, writable directory mount)"] <-->|"one-time import<br/>atomic export"| W
```

One ASP.NET Core process in one Docker container on the NAS:

- **Blazor Web App** with interactive server rendering. The UI is a view onto jobs and never runs them itself.
- **Job runner:** a hosted background service that runs each job through its states. A closed browser tab, a sleeping PC or a phone that locks its screen drops the SignalR circuit, so all work runs on the server and the UI reconnects to the job's current state. One job runs its CPU-heavy steps (enhancement, local OCR) at a time; others wait in a queue. Each scanner runs one scan at a time.
- **Job store:** PostgreSQL (its own container) for job state and metadata, the spending ledger, the settings changed in the UI and the accounts, in one EF Core context `KennyDb` (`src/Kenny.Core/Data`), plus one private folder per job on the Docker volume for page images, the PDF, the OCR text and the AI result. Before anything reads the database, Kenny waits up to 30 seconds for it, applies the migrations in `Data/Migrations` and refuses to start, with a log message that says why, when the settings are incomplete, the password file is missing, the server does not answer or refuses, or a migration fails. A change to a job locks its row from read to save (`SELECT … FOR UPDATE`), so concurrent changes to one job (the scan loop, a cancel, processing) never overwrite each other.

### Technology

| Concern | Choice | Reason |
| --- | --- | --- |
| Runtime | .NET 10 (LTS), ASP.NET Core, Blazor Web App (interactive server) | The owner's expertise. Server rendering keeps API keys and document data off the device |
| Language | English and German `.resx` web resources | Decision 3. Account culture is carried in the sign-in session; archive metadata and the OmNom/Mistral contract stay German |
| Image processing | Magick.NET | Deskew, trim, level and blank detection in one managed package; OpenCvSharp brings heavier native dependencies for no gain here |
| Local OCR and PDF | `ocrmypdf` with Tesseract (`deu`, `eng`) as command-line tools in the image | Produces PDF/A with a text layer; also the OCR fallback |
| HTTP | `HttpClient` via `IHttpClientFactory`, typed clients for eSCL, Mistral and Paperless | Testable against fakes |
| Styling | Tailwind CSS v4 through its standalone CLI, run by MSBuild before each build | Decision 21. No Node in the build: the CLI is one binary, pinned by version and SHA-256 |
| Persistence | PostgreSQL 19 with `pgvector` and `pg_trgm` through EF Core and Npgsql, `snake_case` names (`EFCore.NamingConventions`), EF Core migrations | Decision 23 (A2): one store for records, full text and embeddings; times as `timestamptz` in UTC, settings as `jsonb`, enums as text |
| Tests | xUnit v3, WireMock.Net for Mistral, an in-process fake Paperless and fake eSCL scanner, bUnit for components | See [Tests](#tests) |

### Localization

The web UI is resource-backed in English and German (`Kenny.Web/Resources/Messages.resx` and `Messages.de.resx`). Razor markup, generated component labels, page titles, accessibility text and browser-generated status text use that catalog; English is the neutral fallback. Every account stores its UI language in `accounts`, and the authentication cookie carries it into request localization and interactive-server rendering. Pages before sign-in, including sign-in itself, follow the browser's `Accept-Language` header (`de-DE` and `de-AT` count as German) and use English when it names no supported language. After sign-in the account language always wins over the browser. Changing the account language renews the cookie and reloads the page, while account validation observes a change from another device on the next request.

Culture is used for display-only dates, month names, decimal separators and USD presentation. ISO draft values, database values, query parameters and external/API representations stay invariant. User-authored and stored archive metadata remains unchanged and German archive vocabulary, OmNom JSON keys, Mistral prompts and command-line output are not translated.

The three default scanner preset labels are localized wherever shown. A preset with a custom label or ID keeps its configured label unchanged.

## Job lifecycle

```mermaid
stateDiagram-v2
    [*] --> Scanning
    Scanning --> Scanning: next page (manual mode)
    Scanning --> Processing: Done or complete feeder batch
    Scanning --> Cancelled
    Processing --> Review: enhance, OCR, AI done
    Processing --> Failed
    Review --> Processing: pages changed / re-analyse
    Review --> Done: user accepts
    Review --> Cancelled: user discards
    Failed --> Processing: process again
    Failed --> Cancelled: discard
    Done --> [*]
```

Every step records its result before the next one starts, so a container restart resumes a job where it stopped.

**Implemented so far: scanning.** A job's row (table `jobs`) holds its ID, user, scanner, preset, mode, state, page count, whether a scan is running, and why the last scan ended early. The page images live in the job folder as `page-001.jpg`, … (mode 700, written by temporary file and rename); the files are the record of which pages exist. A scan runs in the background on the server, so a closed tab does not stop it; the job page follows it live. If Kenny restarts during a scan, the job stays open with the pages received so far and the note *interrupted*. *Done* on a platen or partial capture, or the end of a successful feeder batch, moves the job to `Processing`, even if it has to wait in the processing queue.

**Continuous capture.** Opening a capture remembers the configured scanner and preset on the signed-in account, including across devices and after job expiry. Home waits for scanner probes and the saved selection before showing its action cards, and offers that pair again when the current scanner probe says it is supported. A slow or unreachable scanner can therefore delay the entire home page, including upload, until the probe finishes or times out. Page counts follow committed files, and previews are independent of enhancement. The scanner lock is released before processing is queued: *Capture saved* acknowledges the stored originals and *Scan next document* starts a new job with the same pair while OCR or analysis can still be running. An empty, busy, jammed or interrupted capture does not auto-finish; recover it in place or explicitly finish the pages already saved.

**Implemented so far: processing.** One job at a time runs enhancement, `ocrmypdf`, Mistral OCR and the AI step; the job page shows the step. Each step writes its result to the job folder (`enhanced/page-001.jpg`, `pages.json`, `document.pdf`, `ocr-tesseract.txt`, `ocr-tesseract-pages.json`, `ocr-mistral.txt`, `ocr-mistral-pages.json`, `ai-reply.json`) and is skipped when it exists, so a restart resumes processing. `pages.json` identifies every ordered source page and maps it to its enhanced preview and 1-based PDF/OCR page; a page left out as blank has no OCR page. The two engine JSON files keep page text and source references without replacing the combined text files used by the AI and local checks. A job then waits in `Review` (see [Review screen](#review-screen)). The checks run again each time the page loads, so a change to the database-backed archive context applies at once. A failure (`ocrmypdf` missing or failing, a page format Kenny cannot read) puts the job in `Failed` with *Process again* and *Discard*. The schema changes only through EF Core migrations (decision 23).

**Implemented so far: PDF intake.** The home page accepts multiple PDFs. Every accepted file gets its own persisted job and result; an invalid file, unreadable PDF or tool error is reported for that file without rolling back siblings. Kenny validates the PDF and page count, renders private page previews and keeps the exact upload in `Archive:Folder/originals/<sha256>` before the job is queued. The job row keeps the source filename, digest and an `ExactDuplicate` flag. Equal bytes reuse the immutable blob and flag later jobs, but never merge their records. Each PDF's `pages.json` maps page order to `original.pdf` and its 1-based source page; rendered previews are derivatives. A usable embedded text layer is stored as per-page and combined `embedded` text and feeds the AI without cloud OCR. Otherwise the rendered pages follow the normal Tesseract/`ocrmypdf` fallback and Mistral policy. All outcomes use the existing processing queue and review inbox, and retries preserve the intake originals and prepared page manifest. Upload limits are configurable; the defaults are 25 files per request, 100 MiB per file and 500 pages per PDF.

**Retention.** At startup and every six hours, Kenny expires abandoned empty jobs untouched for `Jobs:RetentionDays`. A committed source page (including a scanner PDF) or saved `review.json` protects the whole job, regardless of the database page count or a jam, interruption or processing failure. Processing products alone do not mark a job as captured. Active scans and processing are not expired; startup treats scan flags left by a previous process as interrupted. `Done` jobs never expire; the [garbage collection](#trash-and-garbage-collection) can remove one only when it removes all linked documents in the same run. Startup removes leftover `.tmp-*` files before resuming work; periodic cleanup removes them from idle jobs past the retention interval, including retained jobs, without touching committed files. Explicit *Discard* still deletes the whole unaccepted job folder.

**Implemented so far: accept.** *Accept* validates the current saved revision and files one independent archive document under source key `scan`, the job ID and part 1. Kenny records the reviewed values, reviewer and acceptance time, page-linked OCR text and proposal evidence, the exact source pages, previews and archive PDF. The `DocumentWriter` commit comes before the job moves to `Done`; its document ID is kept in the job row and the completion screen. A storage or database failure leaves the job in `Review`, with its draft and source material intact, so the same acceptance can be retried. D3's source-key replay then returns the first filing without changing it or creating a duplicate. The row and the archive record both keep reviewer/time independently of the filing time, and the job folder is retained. The repeatable Done-job backfill applies the same filing contract to older accepted jobs without removing or rewriting their folders. The migration `RemovePaperlessUpload` dropped the upload's columns and returned jobs that were uploading, finishing or had failed in the upload to `Review`.

For PDF intake, acceptance files the retained `original.pdf` once, linking every source page to its position in that PDF, and keeps embedded page text alongside any OCR text. Rendered page images are previews, never substitutes for a missing original; restoring the original allows the same saved review to be accepted again.

**Implemented so far: job inbox.** The main navigation is *Home*, *Inbox*, *Research* and *History*. The account menu holds account settings, application settings, usage and costs, maintenance and sign-out. The Inbox badge counts ready reviews and jobs needing attention, not processing. Inbox views group all unfinished work, ready reviews, scanning and processing, and work needing attention; History shows accepted jobs. The inbox offers *Review next document* when a review is ready, opening the oldest one so a second browser or device can resume without searching the list. Failed processing and interrupted scans stay in attention with their reason; cancelled jobs are not listed. Old inbox links remain usable. The shared inbox reads the persisted job rows, so it follows restarted work and does not depend on a browser session.

**Home.** The *How can Kenny help?* page gives Scan, Upload and Research equal card space, stacking them on narrow screens. Scan offers the signed-in account's last supported scanner and preset, or automatically selects the only supported pair; its one-click action stays visible, and the user can choose another scanner or preset in *Scan options*, which also explains unavailable presets. The selected scanner's status is shown, with feeder state only for a feeder preset. Upload accepts multiple PDFs by dropping or choosing files; *Add to inbox* appears when files are selected, along with *About your PDFs*. Each result remains independent, and failed files stay selected. If an upload cannot be confirmed, Kenny asks the user to check the inbox before retrying. Research links directly to the archive search, and remains in the main navigation. A conditional inbox activity strip appears below the cards while work is pending. The Inbox badge and views refresh when a job changes. The strip shows ready, scanning, processing and attention counts together; it reports an AI limit only when a job records one. Daily estimated costs and the limit are available in *Settings → Usage & costs*.

## Archive blob storage

The archive store (D1 in the [development plan](development-plan.md#2-archive-open-a-document-without-its-job)) is independent of jobs and the database. Its caller supplies the configured `Archive:Folder`, a dedicated local root outside the web root and job folders, under a trusted parent and owned by Kenny's service account. Only one Kenny process may write to a root. On Unix the store creates directories with mode 700 and files with mode 600, and refuses archive directories with group or other permissions. On Windows the root must inherit a private ACL. The store has no public blob route: archive file requests first resolve the document and asset through the authenticated `DocumentReader`. PDF intake and acceptance publish verified originals before their independent archive records exist.

- Exact source bytes go to `originals/<sha256>`; generated PDFs, images and other derivatives go to `derivatives/<sha256>`, using the derivative's own digest. Keys are lowercase SHA-256 with no extension or source filename. Even identical original and derivative bytes are stored separately.
- The store streams into a private `.tmp-*` file in the destination directory, hashes the input, flushes the file and verifies its SHA-256 before renaming it into place. Publication checks for an existing blob under a process-wide lock, so concurrent writers in Kenny never replace one. Reuse requires an exact byte match. A mismatch fails without replacing the stored file, and reads verify SHA-256 before returning a read-only stream.
- An error or cancellation before publication does not publish a file. A process killed during a write may leave private `.tmp-*` files; retries ignore them, and they may be removed when no writer is running. An interruption after publication may leave an unreferenced complete blob, which a retry can reuse. This prevents partial publication on process interruption; it is not a power-loss or filesystem backup guarantee.
- The digest identifies bytes, not a document or a permission. Distinct documents can refer to the same original without merging. The [archive document model](#archive-document-model) owns those references and access checks.
- Research thumbnails are disposable, private files in `thumbnails-v1/<preview-sha256>`, separate from archive derivatives. Their source preview is verified before resizing, and each cached thumbnail carries an integrity check bound to that source digest. A missing thumbnail is regenerated; a corrupt one fails explicitly rather than being served. The cache uses the same private directory and file permissions and temporary-file publication as the archive. It may be removed and rebuilt without changing the database or source assets. A thumbnail read verifies the cached thumbnail, not its source preview again.
- Blobs are deleted only by the administrator's [garbage collection](#trash-and-garbage-collection), and only those it recorded for a permanently removed document. A digest is kept while any document asset of its namespace or any job's uploaded original (`jobs.original_sha256`) refers to it; a derivative's cached thumbnail goes with the derivative. Kenny never sweeps the root for unreferenced blobs: after a restore of an older database, unreferenced files may well be newer originals.

## Archive document model

D2 publishes a PostgreSQL model and an internal application read contract in `Kenny.Core/Documents`. `DocumentReader.GetAsync` takes a stable document ID and the authenticated `SignedInUser` and returns a detached `DocumentDetails` or `null`. Missing, inaccessible and trashed documents are indistinguishable. A current, enabled account can read its own documents and those marked household-visible. Documents default to private, and the account-admin role does not bypass that boundary. The reader rechecks the account's security stamp and reads the document and its collections in one database snapshot. The archive page, its preview images and its file downloads repeat this policy; a digest or asset ID does not grant access.

- **Identity and provenance.** Document and page IDs are UUIDs independent of file names, content hashes and page order. A unique source key is the source namespace, item ID and 1-based part (for example `scan`, the capture job ID, and part 2). A later import can use a separate namespace for each source collection. The many-to-many job links are separate: a capture can yield several documents and later jobs can work on any of them. Deleting a job removes only its job links, not the source key or archive records.
- **Pages and assets.** Pages have a 1-based document order and a separate 1-based source number from the I6 manifest. Original files, archive PDFs and previews are separate references to archive bytes by SHA-256 and media type, never paths into a job folder. Each file can map its own 1-based positions to stable page IDs in the same document. For an omitted blank, the original and preview can still map to that page while the archive PDF does not. Text is stored once per page and engine (Tesseract, Mistral or embedded); an absent result is distinct from an empty one.
- **Metadata.** A document has a title, summary and optional document date, correspondent and type, with shared vocabulary for correspondents, types, tags and custom field definitions. Each field value matches its definition and is stored in a native text, date, integer, decimal, boolean or money column shape (money is decimal plus a three-letter currency code). Missing fields have no value row. D6 synchronizes the fixed document types and custom fields with this vocabulary, and tags carry Kenny's own definitions ([Tags](#tags)); removing a tag or field that a document still uses, or changing such a field's type, is refused. Review acceptance additionally retains the reviewer, acceptance time and the proposal checks with their target, proposed value, quotation, evidence grade, value grade and reason. This is audit evidence, separate from the validated values in the document.

The initial review provenance is copied with a filing: the reviewer's Kenny username and the acceptance time. Later filing sources may leave it null. The source key, job links and immutable asset hashes remain separate from that provenance.

The read contract returns metadata, text and asset references, not bytes or filesystem paths. The asset kind distinguishes the original and derivative namespaces in the [archive blob store](#archive-blob-storage).

## Retry-safe archive filing

`DocumentWriter` (D3) is the shared application service for acceptance, with backfill and import as later consumers. The caller supplies the configured blob store, resolved vocabulary IDs, validated metadata, source and page mappings, and streams positioned at the bytes to file. The writer does not own those streams. A new filing needs at least one original. The filing time is recorded in UTC independently of document date or the time of review; existing records without a known filing time are left unchanged.

- The idempotency key is exactly the source namespace, item ID and 1-based part. The first committed filing wins. A replay returns its document ID without reading the supplied streams, changing its metadata or adding links. Even with identical bytes, a different source key creates its own document and page IDs. The PostgreSQL source-key index arbitrates concurrent attempts; other write errors remain failures.
- The writer publishes and verifies every original and derivative through the blob store before committing the document, pages, texts, asset mappings, metadata and job links in one PostgreSQL transaction. A reader cannot see an uncommitted filing. An interrupted or failed write cannot leave a partial document or expose a reference to an unpublished original.
- A source key that the [garbage collection](#trash-and-garbage-collection) removed has a permanent tombstone. Filing it again is refused with `DocumentSourcePermanentlyDeletedException`; review acceptance reports a filing failure. The same bytes under a new source key, such as a new upload, file normally.
- Retry with the same key and fresh streams if the first attempt consumed them. An interruption before commit may leave unreferenced complete blobs, which the retry can reuse. A lost response after commit does not require opening the inputs again. The writer never deletes blobs on rollback, since other documents or in-flight writes may refer to them. Unreferenced blobs are never swept; only the garbage collection deletes blobs, under the exclusive lock. External deletion, storage corruption and power-loss recovery are not part of this guarantee.

Human acceptance and the Paperless importer are wired to this service. Backfill remains a separate consumer. It adds no document endpoint: the completed job shows the filed document ID, while D8 will provide viewing and correction later.

## Done-job backfill

The `kenny archive backfill-done` command scans every `Done` row and asks `DocumentWriter` to file exactly `scan/<job-id>/1`. The command runs as a local maintenance process after migrations; it does not add an authenticated endpoint. The archive root is `Archive:Folder`, separate from `Jobs:Folder`, and uses the same immutable blob store and database transaction as future acceptance.

- Each committed source page is an original asset. `pages.json` maps previews and the archive PDF to those pages, including omitted blank pages where the manifest has an exact source reference. The Tesseract and Mistral page JSON files are copied independently by engine. Flattened text files are never assigned to invented page citations; a missing or invalid page mapping is reported instead.
- `review.json` supplies the reviewed title, summary, date, labels, tags and custom values. Missing vocabulary is created by exact reviewed name; an existing custom field must have a compatible native kind. The Done row supplies the owner, reviewer, acceptance time and job link, which the document retains independently. A missing owner, review, original, page identity or reviewed value skips that job rather than filing a partial interpretation.
- A source key wins idempotently. A rerun reports `AlreadyFiled` and does not open the job's streams through the writer; an interrupted first attempt leaves no visible document, and the next run reuses verified blobs. No backfill operation deletes or rewrites a job folder. A trashed document still owns its source key, so its job reports `AlreadyFiled`; a source key the garbage collection removed reports `PermanentlyDeleted` and is not filed again.
- The JSON report contains only job and document IDs, outcome enums, issue codes and field or artifact names. Missing optional text or derivatives do not block an otherwise exact filing, but required gaps produce `Skipped` and make the command exit with 1. Cancellation and unexpected storage/database failures remain failures, so they can be retried rather than being reported as completed with a success-shaped fallback.

The [Paperless dry run](paperless-import-notes.md#offline-mapping-and-dry-run-p2) projects an independent export onto these source keys and metadata types and reports gaps without filing anything.

## Local recovery rehearsal

P4 has a repeatable local rehearsal in `tools/recovery-rehearsal.sh`. It uses only synthetic data and the pinned development PostgreSQL image. The command first seeds a matching database, one job in review, one accepted history job and one independently readable archive document. It takes a custom-format database dump and a tar backup of the job folders, the private archive blobs and the synthetic recovery manifest, then starts a second, empty PostgreSQL container and restores all three stores into a clean folder and database.

The verifier checks every manifest file's SHA-256, reads the saved review draft, reconstructs the inbox and accepted history, reads the document through `DocumentReader` under the restored account, rechecks every archive blob through `ArchiveBlobStore`, and finds the document through `DocumentSearch`. A missing manifest, job file, database row or archive blob and a file, reference or blob hash mismatch fail the command with a non-zero exit. The rehearsal has no network access to Paperless, Mistral or a scanner, and its temporary containers and folders are removed at exit.

This is a local development check, not proof of an NAS or production restore. Before cutover, the owner must separately restore a matching real backup into a separate NAS Compose project and run the verification checklist in [the NAS deployment notes](../README.md#deployment-on-the-nas). Do not overwrite the live database or `/data`, and do not retire the Paperless fallback until that rehearsal and its owner sign-off succeed.
## Archive document view and correction

D8 opens `/archive/{document-id}` independently of a source job. The preview reuses the review page viewer, and the correction form reuses the review metadata fields. The visible document's page previews, OCR texts and original/PDF links resolve only after the archive access predicate has passed. A value is linked to the source page when that exact entered value occurs in an available page text; imports or processors that have no useful mapping simply show no link. *File info* groups the source references, imported content and correction history.

`DocumentEditor` is the only metadata mutation path. The browser submits the revision it opened, while the service rechecks the account and document under a serializable PostgreSQL transaction. A stale revision returns a conflict rather than overwriting another browser. Validation resolves existing vocabulary or adds a newly entered correspondent, type or tag, and writes custom fields in their definition's native type.

*Save changes* (also <kbd>Ctrl</kbd>+<kbd>S</kbd> or <kbd>⌘</kbd>+<kbd>S</kbd>) changes metadata only and is enabled only for actual edits. *Discard* restores the loaded values; leaving with unsaved edits asks for confirmation. A new `document_corrections` row stores the monotonically increasing revision, account and display name, UTC time, and complete before/after metadata snapshots as `jsonb`. The page shows that history. Assets, page text, page mappings, source keys and job links are never part of the correction update; originals remain immutable in the blob store and are read through their exact SHA-256. If the values are unchanged, there is no history row. Deleting is the separate [trash](#trash-and-garbage-collection), and no correction deletes a job or its folder.

## Classic archive search

R1 adds `DocumentSearch.SearchAsync`, an application contract in `Kenny.Core/Documents`, not a web endpoint or research screen. It queries only archive documents, with the same account, security stamp and owner/household predicate as `DocumentReader`. Permissions and metadata are checked in the same database statement as the search. The response contains only visible hits (no global counts) and at most one passage per hit. Jobs, drafts, external services and embeddings are not involved.

- **Text:** title and summary form one source; each engine's text on each page is another. PostgreSQL indexes each source in both German and English. Plain search terms must match within one source in either configuration; they do not span pages or engines. Case-insensitive literal substrings with at least three consecutive letters/digits and fuzzy single words of at least four letters/digits are additional match paths on the same sources, using `pg_trgm` GIN indexes. Fuzzy search uses PostgreSQL's default strict word-similarity threshold (0.5). A blank query browses by filters alone.
- **Filters:** correspondent, type, every selected tag, and inclusive document-date and custom numeric ranges are combined with AND. Filter by field ID; missing values do not match. Integer bounds retain bigint precision, decimals stay decimal, and money ranges require a specific currency, with no conversion. Labels and custom fields are structured filters, not part of the text index.
- **Order and passages:** relevance sorts stemmed full-text matches above literal substrings, then fuzzy matches, using the best source score rather than counting duplicate engines. Equal-scoring sources prefer title/summary, then page order and engine name. Date sorts put undated documents last; title sorts use the database collation. All sorts break ties by document ID, with offset paging (25 by default, at most 100 per request); an intervening edit can move a result between requests. Highlights are plain-text spans, not HTML, with a stable page ID and current page number for page matches. Render all spans as text. PostgreSQL chooses the full-text fragment; literal and fuzzy fragments center on the substring or best matching word.
- **Updates and rebuilds:** the EF migration installs `pg_trgm`, stored generated vectors, GIN and filter indexes, and the passage function. Existing rows are indexed by the migration; PostgreSQL maintains the generated values and indexes in the same transaction as a write or delete, including bulk imports and corrections. There is no search queue, backfill command or derived table to reconcile. To rebuild the physical search indexes with unchanged dictionaries, use `REINDEX TABLE CONCURRENTLY documents` and `REINDEX TABLE CONCURRENTLY document_page_texts` as separate database maintenance statements outside a transaction. A future dictionary or indexed-text change must regenerate the vectors in a migration; reindexing alone does not change stored vectors.

See [the synthetic benchmark method](development.md#classic-search-benchmark) for measuring the research latency target.

## Resumable research workspace

R2 adds `/research` on top of the archive-only R1 query. One `research_workspaces` row per account stores the complete search request, grouping choice, grid/list preference and ordered selected document IDs as `jsonb` in PostgreSQL. Search and selection saves replace that account's state atomically, so signing in from another browser resumes the same filters, view and selection. The state is independent of cookies, browser storage and scan jobs; accounts and access still come from the current signed-in session.

Results use the same current-account, enabled-account, security-stamp and owner/household predicate as `DocumentSearch` and D8. Review jobs and unaccepted drafts are never queried, by default or by an optional flag. The compact explorer offers searchable correspondent and match-all tag controls, date presets or a custom inclusive range, removable filter chips and a sticky search toolbar. Choosing a filter immediately updates and saves the results without submitting any pending search text; Search or Enter applies that text. Invalid custom date ranges remain unsaved until corrected. Grid cards and list rows show document metadata and tags; Space previews a focused document, Escape closes the preview and Ctrl+K focuses search. Results default to no grouping; optional document type or document month groups can be collapsed. Older workspaces grouped by correspondent revert to no grouping. A selection may include documents from other result pages and remains present when filters change. IDs that are no longer visible are removed when the workspace is refreshed; export and download refuse to silently continue if the saved selection changes after that refresh.

Grid cards use lazily loaded JPEG thumbnails bounded by 240 × 320 pixels, not full-size previews. The selected preview remains the one with the lowest asset ID; documents without a preview show a placeholder. Each thumbnail request checks the current account and document access with an asset-only database query and responds `private, no-store`. A bounded background worker warms existing previews at startup and new previews after filing; a periodic sweep retries missed work. A request can generate a missing thumbnail without waiting for the sweep, and concurrent generation is limited. The full archive preview and original routes retain their existing content and cache policy.

The page has three actions, all generated from the persisted selection rather than a caller-supplied ID list:

- **Export selection** returns versioned JSON with exactly the selected visible archive records, metadata, typed fields, stable page/text references and asset hashes. It contains the available page text but no private filesystem paths, and the response is private and non-cacheable.
- **Download originals** returns one non-cacheable ZIP containing every original asset for exactly those selected documents. A selected document without an original is an explicit failure rather than a partial archive.
- **Delete…** opens a dialog that names the number of selected documents and moves them to the [trash](#trash-and-garbage-collection), or cancels. It offers no permanent deletion. If the move is refused, the dialog closes, the selection refreshes, and the page explains why. To try again, reopen the dialog and confirm the current selection.

Export and download add no permanent tags and change no document metadata. The generated files stay outside the archive and are not retained by Kenny after the response.

## Trash and garbage collection

Decision 29. Deleting a document is two steps: its owner moves it to a trash, and an administrator later removes the trash permanently.

**Trash.** A document with `trashed_at` set is in the trash. `DocumentReader.VisibleTo` excludes it, so search, Research, the document page and its files, export, download, tags, maintenance and Ask Kenny all treat it as missing. Paths that query `documents` directly decide deliberately: the thumbnail warmer skips trashed documents; `TagStore` still counts them as using a tag, so an assigned tag cannot be removed while it is still used by a trashed document; source-key lookups still find them, so acceptance, backfill and import do not file them again.

- Only the owner can trash or restore a document. A selection that contains a household document of someone else is refused as a whole; an administrator gets no exception. The Research dialog moves exactly the persisted selection in one transaction, checks each document's revision and the saved selection, and clears the selection; anything changed since it was shown refuses the whole request and changes nothing. A stale or disabled account changes nothing.
- *Trash* in the header lists the signed-in account's own trashed documents and restores selected ones in the same all-or-nothing way, without changing their metadata revision. The list refreshes after a restore attempt, and the result remains visible even if the trash is empty. The page offers no permanent deletion and says that an administrator can remove the trash.
- A finished job whose archived document is not visible to the viewer shows a generic unavailable message instead of the document ID, without distinguishing another account's private document from a trashed or permanently removed one.
- A pending maintenance suggestion that names a trashed document cannot be previewed; the only decision available is *Skip*.

**Garbage collection.** *Settings → Garbage collection* is for administrators only; the route checks the role, and the service checks again against the current account. It shows counts only, never titles: documents in the trash over all accounts, accepted scan jobs that go with them, and leftovers of an interrupted run. It also runs when only leftovers exist. A run needs the typed confirmation `EMPTY TRASH` and carries the count and newest trash time the page showed; if the trash changed since, nothing happens and the administrator is asked to look again. The page does not hold the operation gate itself, as for the [reset](#development-document-reset). A run takes the operation gate for maintenance, checks the administrator, and takes the exclusive database lock, releasing it at the end. Busy, refused and changed runs change nothing; a run reports completed, completed with leftovers, or failed.

1. Finish the leftovers of an earlier run.
2. In one transaction: write a permanent tombstone for each trashed document's source key, record every blob and job folder to remove in `pending_removals`, mark filed Paperless import checkpoints of those documents `PermanentlyDeleted`, remove maintenance content that refers to them, delete the documents and the removable job rows, and commit.
3. Only then delete files. For each record, check again that nothing refers to it, delete it, then delete the record. A file that cannot be deleted keeps its record and is reported as a leftover for the next run.

- Only recorded files are deleted; the archive root is never swept ([archive blob storage](#archive-blob-storage)). The records cover assets of removed documents and uploaded originals of removed jobs. A blob stays while a remaining document asset of its namespace or any job's uploaded original refers to it, so an upload still in progress keeps its original.
- A scan job is removed only if it is `Done` and every document linked to it (job links, `jobs.document_id`, or the `scan/<job-id>` source key) is removed in the same run. Its row and whole folder go; a job in any other state, or linked to a remaining document, stays. Job folders accept only valid job IDs and refuse symbolic links, as the reset does.
- Maintenance session items keep evidence and document IDs, and their changes keep drafts, without a foreign key. An item that names a removed document is deleted with its changes; a session whose remaining items are all decided completes. An open session still loads.
- `costs` and `ai_task_runs` stay: they hold no content, and removing costs would let a run bypass the daily spending limit. Correction rules and vocabulary (correspondents, document types, tags and fields) stay.
- Copies can remain in retained job folders, in an original still used by a job, in external Paperless exports and in backups. Retained correction rules can include values or reasons taken from a document. Research workspaces can retain document IDs; import checkpoints retain source IDs and digests, not document content.
- The log holds counts, durations and exception type names only.

The operation gate keeps out work in this process, including uploads, the job runner, filing, import and web requests. Active foreground work makes collection report Busy immediately without interrupting background work. Otherwise the gate blocks new work, asks the thumbnail and embedding warmers to stop their current work and waits up to 10 seconds for them to leave. If they do not leave in time, collection reports Busy and reopens the gate. Interrupted thumbnail work is picked up by a fresh sweep. Every Kenny process holds a shared database lease, so the exclusive database lock also keeps out other current Kenny processes. Older Kenny versions and external tools, including the [recovery rehearsal](#local-recovery-rehearsal), do not take the lock; stop them first. Do not run a garbage collection between the nightly database dump and the file backup ([deployment](#deployment-on-the-nas)).

## Hybrid archive retrieval

Q1 keeps classic search as the no-embedding and provider-unavailable fallback. `DocumentEmbeddingIndex` may index one visible
document without joining the capture critical path: it sends its title/summary and every engine's nonblank page text through
the replaceable `IEmbeddingGenerator<string, Embedding<float>>`. Requests are capped at 16,000 UTF-16 code units in total.
A longer source is cut at that limit without splitting a surrogate pair; only the document ID and lengths are logged.
That model's sources for the document are replaced in one transaction only after every batch succeeds.
The generated values contain no original text. Each `document_embeddings` row records the stable document/page source, OCR engine,
document revision, provider model and a fixed 1024-element pgvector. A `hnsw` index uses cosine distance. Missing keys, local
providers and an exhausted daily budget do not produce an indexing failure or make classic retrieval unavailable.

`DocumentEmbeddingWarmer` is a hosted service that keeps the vectors current. Every minute it asks `DocumentEmbeddingIndex` for
documents outside the trash that lack a current-model metadata vector for their revision, or that have nonblank page texts
without vectors, and indexes them under the operation gate. This covers new filings, imports, corrections and a changed
embedding model without touching the capture critical path. Provider-wide unavailability (including a missing key or
exhausted budget) stops the sweep until the next interval. A rejected document is deferred in memory for five minutes,
doubling after each rejection up to 24 hours; it does not occupy a place in the pending batch or hold up other documents.
Successful indexing clears the delay, and a restart forgets it. Maintenance cancels the current indexing work; the warmer
queries again after maintenance without counting the interruption as a rejection or deferring the document. Documents removed
or trashed during a sweep are skipped. The spending reservation for an interrupted request stays counted because its outcome is unknown.

`DocumentSearch` first applies `DocumentReader`'s account, current security stamp and owner/household access check plus the exact
same metadata filters and optional selected-document IDs. Only that visible scope may enter classic or similarity ranking, and
metadata embeddings from older document revisions are ignored. The two best-per-document rank lists are combined with reciprocal
rank fusion (constant 60). A classic hit keeps its highlighted R1 passage; a similarity-only hit cites the matching page and a
plain-text excerpt. Missing embeddings never trigger a paid query-embedding request. If no vectors exist, or query generation
is unavailable or rejected, the result is the unchanged classic page, including its explicit date/title sorting and paging.

Mistral embeddings use `/v1/embeddings` and `mistral-embed`; tests inject a synthetic generator and never make paid calls.
Embedding token usage and estimated cost use the same atomic daily spending ledger and limit as OCR and chat. An HTTP error
status or missing key releases the reservation; a timeout, lost connection or unreadable or invalid success response leaves
it counted. Content is never stored in the task/cost record or logged.

## Ask Kenny with cited evidence

Q2 adds `/research/ask` to the persisted R2 workspace. Ask Kenny reloads the current account's saved filters and ordered
selection, normalises inaccessible IDs and keeps follow-up turns in the browser circuit. Q2 intersects the saved
selection with the current filters, so a selected ID retained by R2 outside the current filter page is not silently
reintroduced. With no selection, the current filtered R1 result page is the scope. The *Back to results* action returns to
the same persisted workspace.

`IResearchEvidenceRetriever` is the provider boundary. `HybridResearchEvidenceRetriever` calls Q1 `DocumentSearch`, so
classic and vector rank fusion, access checks and the no-embedding fallback remain in one retrieval implementation. It
chooses at most one page-text engine in the order Embedded, Mistral, Tesseract and refuses an over-large evidence set
rather than silently omitting part of a selection. Missing embeddings therefore cannot make classic search unavailable.

The provider receives only visible page evidence and the conversation messages. Its reply is an intermediate proposal:
every claim needs one or more exact page quotations, and every citation must identify a supplied document and stable page
ID. Kenny rejects a quotation outside that page, a model calculation and mixed currencies it cannot verify. For a
calculation proposal, each decimal is parsed locally from an exact cited literal and Kenny computes `sum`, `difference`
or `average`; the provider cannot supply the final total. The UI shows the local result and links each citation to the
archive page.

Ambiguous, missing or inaccessible evidence produces an explicit insufficient-evidence answer, never a guessed claim.
Unavailable chat or an exhausted daily budget reports that classic search still works. D7 records the logical task,
prompt/check versions, provider/model, request usage and safe citation/calculation decisions, but never the question,
follow-up, prompt, evidence, quotation or answer. Tests replace the chat client and use synthetic documents; no paid
request is made.

## Maintenance suggestions

M1 is the read-only Core entry point for archive maintenance. `MaintenanceSuggestionService.GetAsync` accepts the authenticated `SignedInUser` and returns one `MaintenanceSuggestionReport` with the number of visible documents and a ranked list. There is no endpoint or UI yet. The service reads archive rows with `AsNoTracking` in one repeatable-read PostgreSQL snapshot; it does not open blobs, call a provider, use chat, save a record or require a complete archive inventory.

The same D2 access predicate applies to the whole report: a current, enabled account sees its own documents and household-visible documents. A null, disabled or stale session gets an empty report, and the account-admin role grants no exception. The visible count and all evidence come only from that filtered snapshot. A partial archive is therefore useful as-is, and no suggestion claims to account for inaccessible or not-yet-imported records.

The detectors are deliberately conservative and deterministic:

- **Duplicate originals:** two or more distinct visible documents refer to the same original SHA-256. The hash identifies shared bytes only; the suggestion does not merge records or imply that their metadata or access should be combined.
- **Inconsistent correspondents:** distinct vocabulary rows have the same case-, accent- and punctuation-insensitive `Text.Flat` form. Evidence names each variant and its visible document count.
- **Missing typed fields:** a field appears on at least two documents and at least half of a group of at least three visible documents with the same correspondent or type, but it is absent on another member. Missing suggestions are scoped to that correspondent or type and list the observed and group counts.
- **Poor OCR:** on a page with at least eight non-whitespace characters, the best available engine has fewer than 55 percent letters or digits. A result from another engine can therefore suppress a false suggestion. Absent and empty results are not judged, because a partial archive or a blank page may explain them. Evidence contains page and engine IDs plus character measurements, never OCR text.

Each suggestion has a stable ID, kind, impact, numeric impact score, affected document count, sorted document IDs and structured evidence. Suggestions sort by descending impact score, affected document count, kind and stable ID, then receive 1-based ranks. Duplicate originals rank highest, followed by correspondent consistency, missing typed fields and poor OCR; within a kind, a wider visible scope ranks first. Two runs over the same snapshot produce the same order. Human review and all changes are left to M2 and D8.

## Reusing corrections

M3 keeps accepted D8 corrections and explicit rules separate. `CorrectionReuseService` reads one repeatable-read PostgreSQL snapshot and uses the D2 account, security-stamp and owner/household predicate for both sources; an account with no access, a null or stale session, and an inaccessible processing owner receive no support. Correction retrieval ranks only examples whose before or after metadata overlaps the current OCR, returns at most five by relevance and review time, and never reads or returns page text. Explicit rules are structured records with an owner, optional household visibility, target, match, replacement and reason. They are ranked by OCR relevance independently of examples and are limited to ten.

Relevant examples and rules are appended to the D7 metadata prompt as advisory JSON after OmNom's unchanged first-pass prompt, rules and single-pass additions. The prompt version identifies the addition. The support says that neither an example nor a rule is evidence for the current OCR and that Kenny must not apply it automatically. The provider's reply still passes the existing schema and OmNom rule checks; the review still proposes values for explicit human acceptance. AI task checks retain only the support counts, never the examples, rules or document content.

`CorrectionReuseEvaluator` accepts held-out synthetic proposals with and without support plus their expected reviewed metadata. It reports baseline and supported mistake counts, fixed and newly introduced mistakes, and identical mistakes that remain in at least two held-out cases. It compares snapshots in memory only, makes no provider request and does not mutate a proposal. OmNom's rule and request parity fixtures stay unchanged; support is absent for that parity path and all existing rule behavior remains the baseline.
## Resumable maintenance sessions

M2 starts from one persisted M1 snapshot owned by the authenticated account. It stores the visible-document count, ranked suggestion, sorted document IDs and structured evidence; refreshing a later browser never silently expands or changes that scope. The same D2 account and security-stamp predicate gates the session and every document preview. A stopped session is reopened by ID and completed decisions are never offered again.

Each suggestion has one durable decision: *Confirm corrections*, *Skip* or *Keep records separate*. Skip and keep-separate make no archive changes. Confirm requires a `DocumentCorrectionDraft` for every document in the previewed scope and preflights every revision and value through `DocumentEditor` before writing any of them. The drafts then become checkpoints, and each document is applied only by `DocumentEditor.CorrectAsync`; this preserves D8 access, validation, immutable bytes and complete correction history. Vocabulary and metadata are not changed for an item that is only previewed or stopped.

The page can stop before or after any suggestion. A confirmed application is checkpointed per document as pending, attempting, changed, recovered or unchanged. If the process ends after D8 saved a correction but before the checkpoint, resuming compares the stored target with the later D8 read and records it as recovered rather than writing it again. A stale or inaccessible document stops the session instead of being overwritten. The session report lists the exact changed document IDs and separately counts confirmations that left metadata unchanged.

## Resumable Paperless import

P3's `PaperlessImporter` is a Maintenance application service, not a scanner job and not a Paperless write client. It accepts an independent export projection plus an original-byte source, runs the P2 mapping and requires a stable source namespace and plan fingerprint. Tag, custom-field and note ordering does not affect that fingerprint or reconciliation; their source order is retained in the stored metadata. The same namespace and plan reopens the existing job; a changed source or a different Kenny owner is refused. A continuous run uses one validated plan snapshot and still checks each original's digest; a new run, resume, retry or individual checkpoint validates the supplied source again.

- PostgreSQL owns the job, progress and diagnostic checkpoint rows. One checkpoint is created for every mapped D2/D3 source key. The row records only the source ID, part, expected digest, attempts, state, committed document ID and a diagnostic code. Mapped and dry-run values are not copied into job rows.
- A run verifies the supplied original's SHA-256 before asking `DocumentWriter` to file it. The importer never infers pages or a media type, and does not file the document-wide OCR as page text. A source supplies the media type and seekable original bytes. Vocabulary and supported metadata are resolved in Kenny, then the one source key becomes one D3 filing.
- After filing, the importer reads back and checks the source key, owner, title, date, correspondent, type, tags, native field values and original digest. Only then is the checkpoint `Filed`. D3 still controls first-write-wins idempotency if a retry lands after the database commit.
- `Pause` is durable; resume and process restart continue with pending checkpoints. Cancellation leaves the current checkpoint pending. A failed source read or reconciliation marks only that checkpoint failed; retry reopens fresh streams and leaves completed checkpoints alone. Repeating a completed source produces no additional documents.
- Completion reconciles projected documents, original references, distinct original blobs, tag assignments, field values and checked source relationships. Every P2 discrepancy or unresolved link stops the run; unsupported target fields remain explicit report issues rather than silent omissions. Resolved document links, tag parents and storage-path links are counted as checked even when Kenny has no persistent target field.
- A trashed document still owns its source key, so its checkpoint stays filed. A source key the [garbage collection](#trash-and-garbage-collection) removed is marked `PermanentlyDeleted` and is never filed again; the collection also marks filed checkpoints of the documents it removes. The result counts them as `PermanentlyDeletedDocuments`, apart from filed and pending ones, and such an import no longer reconciles: its source is no longer all in Kenny.
- The source interface is intentionally read-only. P3 has no REST dependency, no Paperless mutation, no automatic AI step and no paid request. The P3 tests use synthetic export state and synthetic bytes only.

## Scanning (eSCL)

### Scanners and capabilities

Scanners can be configured by address (`http://<ip>` plus the eSCL root, normally `/eSCL`) or managed under *Settings → Scanners*. A signed-in user enters an IPv4 or IPv6 address, an optional port and HTTP or HTTPS, checks the scanner, then saves its suggested or edited name. Kenny probes again before saving; it stores the parsed model, input sources, colour modes, resolutions and document formats as the last-discovered capabilities. They are not live status: Home probes the scanner again and checks presets against the current capabilities. A failed probe does not change the stored scanner. A preset that a scanner cannot do is shown as unavailable with the reason. mDNS discovery (`_uscan._tcp`) is optional and off by default, because it needs host networking on Synology Docker.

To confirm the HP and a candidate replacement (run on any machine in the home network; prints the capability document, no secrets):

```bash
curl -s http://<scanner-ip>/eSCL/ScannerCapabilities | xmllint --format - | grep -E 'Platen|Adf|Duplex|ColorMode>|XResolution|DocumentFormatExt'
```

**Checked devices.** HP LaserJet Pro MFP 3102fdw at `192.168.178.152` (mDNS `HP6C0B5EE993F2.local`, eSCL also on port 8080), checked on 2026-12-19: eSCL 2.63; glass 75–1200 dpi, feeder 75–300 dpi, one-sided only (50 sheets, no duplex capabilities and no duplex option); black and white, grey and colour; JPEG and PDF. Its recorded capabilities support the glass and one-sided feeder presets, but not the two-sided feeder preset. The feeder has not yet been tested on the real device through Kenny. A manual test scan on 2026-12-19 (glass, A4, 300 dpi, colour, JPEG) followed the flow below: `POST ScanJobs` answered `201` in 1.4 s with an absolute `Location`; the first `NextDocument` returned the page after 5.7 s (2480 × 3508 px, 300 dpi, sRGB, 0.48 MB), the second `404`. Right after the job the scanner still reported `Processing`, then `Idle`, so the next page-by-page scan waits for `Idle`. Through Kenny itself (2026-12-19, glass, page by page) the first page took 7.1 s from the click to the stored file; a second job started at once waited for `Idle` and took 5.9 s; both pages were identical in format to the manual scan. Tesseract read the test page with a mean word confidence of 88; `ocrmypdf` took 2.2 s on the workstation, so expect several times that on the NAS. The answer, with serial number, UUID and URIs removed, is a test fixture. The HP should keep its address through a DHCP reservation. The workstation and the NAS are both in `192.168.178.0/24`, so the container reaches the HP over the Docker bridge without host networking.

HTTPS scanners need a certificate trusted by Kenny; self-signed certificate pinning is not implemented. Scanner requests do not follow redirects to other addresses.

### Presets

The defaults follow decision 11 and live in the configuration, so they can change without a release:

| Preset | Size | Resolution | Colour | Source | Blank-page removal |
| --- | --- | --- | --- | --- | --- |
| Glass - page by page | A4 | 300 dpi | RGB24 | Platen (glass) | Off |
| Feeder - one-sided | A4 | 300 dpi | RGB24 | ADF simplex | Off |
| Feeder - two-sided | A4 | 300 dpi | RGB24 | ADF duplex | On (empty back sides) |

**Glass - page by page:** each page is its own scan job. After each page the user chooses *Next page*, *Rescan page* (repeat the last page) or *Done*. This also works for stapled or fragile originals. A scanner without a glass (such as a pure sheet-fed replacement) offers this preset as unavailable. **Feeder - one-sided:** one job feeds every sheet and reads one side. **Feeder - two-sided:** one job feeds every sheet and reads both sides. Each feeder preset requires its corresponding ADF capability; a partial batch stays open for recovery.

### Scan flow

1. `GET /eSCL/ScannerStatus`. Refuse to start when the scanner is not `Idle`, or for either feeder mode when `AdfState` is `ScannerAdfEmpty`, `ScannerAdfJam` or `ScannerAdfDoorOpen`, with a clear message.
2. `POST /eSCL/ScanJobs` with `ScanSettings` (A4 region in 1/300 inch, `InputSource`, `Duplex`, `ColorMode`, `XResolution`/`YResolution`, `Intent` `Document`, `DocumentFormatExt` `image/jpeg`). The `Location` header is the job URI.
3. `GET <job>/NextDocument` repeatedly: `200` is one page (stored at once); `404` means the job is finished; `503` means not ready yet, so wait and retry with backoff (0.5 s doubling to 2 s). The HP holds this request open until the page is read, so it gets 90 s; status, capabilities, starting and cancelling get 10 s. A `Location` on another host than the configured scanner is not followed.
4. If a scanner offers only `application/pdf`, Kenny requests that and rasterises the pages for enhancement.

### Error cases

| Situation | Detection | Behaviour |
| --- | --- | --- |
| Scanner unreachable | Connection error or timeout on status | Message, job not created |
| Scanner busy | `503` on `ScanJobs`, or state `Processing`, or another Kenny job on the same scanner | Retry for up to 30 s, then message *Scanner busy* |
| Empty feeder | `AdfState` before start, or `404` on the first `NextDocument` with no pages | Message *Feeder empty*, job stays open for a new attempt |
| Paper jam mid-job | `NextDocument` fails, `ScannerStatus` shows `ScannerAdfJam` or job state `Aborted` | Pages received so far are kept. The user clears the jam and chooses to continue (scan the remaining sheets as a new batch appended to the job) or discard |
| Cancelled job | User presses *Cancel* | `DELETE <job>`, pages kept or discarded as the user chooses |
| Job aborted by the device | `410 Gone` or job state `Aborted`/`Canceled` | As a paper jam |
| Page read stalls | No progress for 60 s | Cancel the eSCL job, keep received pages, offer retry |
| Unsupported preset | Capabilities | Preset disabled with the reason |

## Enhancement

Per page, with Magick.NET, in this order:

1. **Deskew** (threshold 40 %), only if the detected angle is between 0.3° and 10°; the page keeps its scanned size.
2. **No automatic crop.** The HP's lid is white, so the paper's edge cannot be told from the lid: a trim finds only the text and would cut a short letter down to it, while a receipt and a short letter look alike. A crop by hand in the review may come later.
3. **Blank-page detection** (presets with `RemoveBlankPages`, the duplex preset): a page whose share of dark pixels (below 50 % grey, without a 2 % border) stays below `Enhancement:BlankDarkShare` (0.5 %; a typed letter page has about 4 %) is left out of the PDF and shown struck through in the review. A job whose pages are all blank keeps them all. Restoring a page in the review comes later.
4. **Contrast:** contrast stretch with 0.5 % clipped at both ends. Colour stays colour.
5. **Orientation:** left to `ocrmypdf --rotate-pages` (Tesseract OSD); the review lets the user rotate a page by hand (later).

The originals stay in the job folder until the job ends, so enhancement can be redone or switched off per page in the review.

## OCR

Two products come out of OCR: the **PDF with a text layer** that the job keeps for the archive, and the **OCR text** that the AI reads and that the evidence checks compare against.

- **Page identity:** `pages.json` is the source manifest: 1-based source order, the exact original file, the enhanced preview and the 1-based page in the PDF used by OCR. A blank page keeps its original and preview identity but has no OCR page; later OCR pages therefore point back across the gap. Tesseract form feeds are decoded into `ocr-tesseract-pages.json`; Mistral's zero-based page indexes are normalised to 1-based `ocr-mistral-pages.json` records. Each record contains page text and its source page. The existing combined text files remain unchanged for the AI, evidence review and OmNom parity.
- **Embedded PDF text:** `pdfinfo` validates the file and page count, `pdftotext` extracts one text result per PDF page and `pdftoppm` renders a private preview. A page is usable when it has at least 20 letters or digits; only when every page is usable does Kenny reuse the embedded layer as `ocr-embedded.txt` and `ocr-embedded-pages.json`. A missing or weak page makes the whole file use OCR fallback, avoiding a hybrid text that silently misses a page.
- **PDF:** the enhanced pages (blank ones left out) become a PDF with Magick.NET, then always `ocrmypdf` with Tesseract (`-l deu+eng --rotate-pages --output-type pdfa --optimize 1 --sidecar …`), locally and free, at most 10 minutes. Mistral OCR returns text without word positions, so it cannot place a text layer.
- **OCR text, default (decision 8):** Mistral OCR (`POST https://api.mistral.ai/v1/ocr`, model `mistral-ocr-latest`, the PDF from `ocrmypdf` as a base64 data URI, so pages are already upright). The pages' Markdown, joined in page order, is the text. Rate limits (`429`), server errors and timeouts are retried: 3 attempts, waits of 2 s doubling plus jitter, or the `Retry-After` header up to 30 s, and 3 minutes per attempt. The key is read from `Mistral:KeyFile` at each use and never logged.
- **OCR text, fallback:** Tesseract's text from the same `ocrmypdf` run (the sidecar file).

**Prototype: both engines (decision 18).** With `Ocr:Engine` set to `Compare`, every job runs Tesseract and Mistral OCR on the same enhanced PDF. The AI reads the Mistral text, and the review shows both texts so the owner can judge what Mistral OCR adds (see [Review screen](#review-screen)). Per job, Kenny logs counts only for each engine: pages, characters, duration, cost, and how many of the AI's quotations are found in that engine's text, by grade. The comparison is a page of these figures over all prototype jobs, without any text.

**Retention gate.** The owner's organisation has Zero Data Retention confirmed for stateless chat completions only. The OCR endpoint is a different service and is not covered until Mistral confirms it; the owner is checking this during development. Until then:

- Only test documents are scanned. `Compare` without the confirmation requires `Ocr:TestDocumentsOnly=true`. Kenny showed a banner *Prototype – scan test documents only* until 2026-12-19; the owner removed it, because the owner is the only one scanning and scans test documents anyway.
- `Mistral` alone, and `Compare` against production, need `Ocr:MistralRetentionConfirmed=true`. If Mistral does not confirm retention, Kenny falls back to `Tesseract`.

The owner allowed live Mistral OCR during development on 2026-12-19 (decision 20), on test documents only and within 5 USD per development day.

If Mistral OCR fails (HTTP error after retries, empty text), the job continues with Tesseract's text and the review shows which engine fed the AI. OCR pages and cost per job are logged; content never is.

## Shared AI tasks

Chat is a reusable task capability behind `Microsoft.Extensions.AI.IChatClient`. The Mistral adapter is registered first, but another
provider or a local client can replace it through dependency injection. `AiTaskChat` is the only application entry point: a task starts
with a job, document or external source identity, sends one or more provider attempts, and completes with an outcome and non-content
checks. OCR is deliberately not part of that interface: `MistralOcrClient` remains a separate PDF/page capability, and Tesseract remains
the local fallback.

An `ai_task_runs` row keeps the task name, source IDs, provider, model, prompt/check versions, state, attempt counts, tokens, estimated
cost and times. `ai_task_checks` keeps only check name, target (a known metadata field/tag name), decision and reason. It never keeps a
prompt, OCR text, proposed value, quotation, reply or reasoning. Chat cost rows link to this run; OCR cost rows link only to their job or
document. The metadata task is the first consumer, and later archive questions or maintenance tasks can use the same mechanism.

## AI metadata

### Request

The metadata task reads OCR as input and makes one chat request per document (decision 7), following OmNom's settings through `AiTaskChat`
and `IChatClient`:

- `POST https://api.mistral.ai/v1/chat/completions`, model `mistral-large-4-0`, `temperature: 0`, `response_format: {"type": "json_object"}`, `reasoning_effort: "high"`.
- `max_tokens` 32,768; one extra attempt with 65,536 when `finish_reason` is `length`, independent of the ordinary attempts. Timeout 900 s.
- **System message:** OmNom's first-pass prompt verbatim (see the handover), followed by the rules as JSON (`kontext`, `partner`, `titel`, `typen` and `felder` from the archive context, and an empty `tags` object), then the single-pass additions below. Tag rules go to the separate [tagging task](#tagging-task), not to the metadata request.
- **User message:** `{"OCR": "<complete text>"}`, up to 600,000 characters. There is no previous title for a new scan, so `Titel bisher` is left out.

Single-pass additions to the system prompt, adapted from OmNom's second-pass wording without the draft:

```text
Korrespondent ist immer die Gegenpartei, nie die eigene Seite. Bei selbst verfassten Schreiben ist es der Empfänger. Titel und Kurzfassung dürfen nur enthalten, was das OCR hergibt. Jedes Zitat muss wörtlich im OCR stehen.
Zusätzliche Pflichtschlüssel: "nicht_vorhanden":[] mit den Namen aus datum, korrespondent, typ, die das Dokument tatsächlich nicht hergibt, sowie "entscheidung":"".
Tags bleiben in diesem Metadaten-Durchgang immer ein leeres Array []. Kenny entscheidet sie getrennt nach der Regelprüfung.
entscheidung nur ausfüllen, wenn Datum, Korrespondent, Typ oder ein Betrag trotz vollständigem OCR mehrdeutig bleibt oder der Scan mehrere eigenständige Dokumente enthält und ein Mensch zwischen konkreten Möglichkeiten wählen muss. Dann als eine kurze Frage mit den Möglichkeiten formulieren, sonst leer lassen. Alle übrigen Bemerkungen, etwa zu fehlenden Angaben, Anlagen, Lesefehlern, Tags, Steuer oder Zahlungsstatus, gehören nur unter unsicher.
```

The prompts are kept in resource files under version control (`src/Kenny.Core/Ai/Prompts`: `first-pass.txt`, `single-pass.txt`) with a prompt version number (`MetadataPrompt.Version`), which is stored with each job. A parity group (`request`) captures the request OmNom's first pass would send for synthetic texts and checks that Kenny's prompt head, rules JSON and user message are identical, except for the empty `Titel bisher` that Kenny leaves out and the deliberate empty `tags` object. The tagging task consumes the definitions instead.

The AI reads Mistral's OCR text when there is one, otherwise Tesseract's. Before each request `AiTaskChat` reserves an estimate against the
daily budget (about three characters per token in, the whole token limit out); afterwards the request's real tokens settle the reservation
at the chat prices. The validated reply is stored as `ai-reply.json` in the job folder; its content never reaches the database task record
or log. The local rule decisions are stored as names/outcomes only. A first live run on a synthetic page (2026-12-19) took 39 s with 1,023
prompt and 4,289 completion tokens, about 0.01 USD, and all five values were found in the text. That measurement predates
the separate tagging request; a document with candidates now has one additional chat task and reservation.

### Reply handling

- `message.content` may be a string or a list of `thinking` and `text` blocks: keep only `text`, never store or log reasoning. Strip a leading `<think>…</think>` and a surrounding ```` ```json ```` fence.
- Validate: a JSON object with all keys; `titel` and `kurz` non-empty strings; `tags` and `felder` arrays of objects; `entscheidung` a string. On a schema or JSON error, retry up to three times with `Korrigiere folgenden Formatfehler beim neuen Versuch: <error> . Halte das JSON-Schema exakt ein.` appended, waiting 5 × attempt seconds plus jitter.
- HTTP: stop at once on 401, 402, 403, 404 (key, billing, model) and show the user that the AI is unavailable; retry 408, 429, 500, 502, 503, 504. A persistent 429 fails the job's analysis step with *Try again later*.
- If analysis fails, the job still reaches the review screen with empty fields, so the user can file the document by hand. On the first start Kenny imports `context.json` after the database is migrated and refuses to start when the file is missing, unreadable or invalid; the message names the path and keys, never values. Later starts read only the PostgreSQL copy, so an external change to the file does not silently replace reviewed settings. A change on the archive-context settings page is applied to the provider in memory at once.

### Tagging task

Decision 28 for tags, which deliberately departs from decision 7's one request. After the metadata reply is validated and
stored, `TagAnalyzer` makes an `AiTaskChat` task named `tag-proposal`; it has `tagging.txt` and prompt version 1. It can run
again as `RetagAsync` from the stored OCR and metadata reply without repeating OCR or metadata analysis.

- **Candidates.** Every tag with a rule or subjects that is not manual, including a yearly definition such as `Steuer JJJJ`.
  A rule with no subjects is still a candidate. Plain vocabulary and manual tags are not sent.
- **Request.** The system message says that every candidate needs exactly one entry; each object has `name`, concrete `tag`,
  `urteil` (`ja`, `nein`, `unsicher`), `grund` and `beleg`. The user message is the complete OCR (the same 600,000-character
  limit) plus the proposed title, date, correspondent, type and summary as data. Candidate definitions carry rule,
  exclusion, subject names and terms, and reach (`direkt_betroffen` or `erwähnt`).
- **Validation.** A reply that omits or repeats a candidate is a format error and is retried up to three times. A yes needs a
  concrete allowed tag name and a quotation that is present word for word in the OCR. A no or unsure may have no quotation,
  and a supplied quotation must be in the OCR. A yearly yes must contain a year from 1900 to 2099.
- **Safe provenance.** The private provider reply is atomic `ai-tags-reply.json` in the job folder. `ai_task_checks` gets
  only the candidate name, `Yes`/`No`/`Unsure`, and `Passage`/`NoPassage`. The prompt, OCR, reason text and quotations never
  enter the task record or a log.
- **Failure.** A no-key, budget, HTTP or format failure leaves the valid metadata proposal in place, and the previous tag
  reply if there is one. Why the run failed is stored on the job (`tag_problem`). The metadata task is not marked failed.
  Tokens and actual cost are added to the job's totals and to the shared daily limit.
- **In the review.** Below the tags the page says when the check runs, why it failed, that it has not run, or that no tag
  rule applies, and offers *Suggest tags again* (no automatic retry; owner decision, 2026-12-23). That repeats only the
  tagging request, in the job runner, and is cancelled when the job is discarded. The run never writes the draft: the open
  review, or the next one to open it, adds the tags to fill in to the draft as it is on screen. A tag the reviewer removed
  is never filled in again, and the [track record](#tag-review-record) counts only tags that were offered.

Three signals are combined independently:

1. **Model:** a `ja` verdict with checked quotation.
2. **Text:** a subject name or term, normalised and case-folded like the OmNom rules. It matches only at Unicode word
   boundaries, so a person or customer number does not match inside a longer word or number.
3. **Precedent:** a tag carried by up to eight similar accepted documents from the most recent 1,000 visible to the job
   owner's account. Exact typed customer, contract and insurance identifiers score highest, followed by the same
   correspondent and overlap of long title/summary/correspondent words. The query uses `DocumentReader.VisibleTo`;
   inaccessible and disabled accounts contribute no precedent. Page text never leaves PostgreSQL for this decision.

Two positive signals fill the tag into the review draft. One positive signal, or any tag in suggest mode, is held back and
offered as a suggestion. An explicit `nein` from the model holds a tag back however many other signals speak for it
(`ModelDisagrees`; owner decision, 2026-12-23); `unsicher` does not. A `ja` alone never fills in, also for the default topic
tags (same date). Manual tags never become decisions. *Why?* on a tag shows the reason it is only suggested, the signal
names, the model's short reason marked as the model's (for, against or unsure) and the quotation. A tag in one category does not inherit a model's confidence: the signal count, not a self-reported confidence,
controls the grade. The OmNom vehicle, type and inheritance checks still run over the concrete result.

The result is derived again when a review opens, using the same persisted provider reply and current tag definition. A
changed or removed definition contributes nothing; *Suggest tags again* can replace the reply. This keeps a rule edit visible
without trusting old candidates.

### Local checks (port of OmNom)

OmNom's `intelligence.sh` and `tests/test_offline.py` are the specification. Ported to `Kenny.Core/Rules`:

| OmNom function | Purpose in Kenny |
| --- | --- |
| `context` | Select the parts of `context.json` relevant to this OCR text |
| `evidence` | Grade each quotation: `Wörtlich`, `Normalisiert`, `Fragmente`, `Offen` |
| `review`, `date_matches`, `period_matches`, `customer_label_nearby`, `name_in_text` | Domain checks per value; held-back values with their reason |
| `priority` (adapted) | `Prüfen` / `Kurz prüfen` / `Vorschlag`, shown as a hint in the review; there is no previous date to compare |
| `match_partners`, `company` | Reuse existing correspondents by name; legal forms kept apart |
| `without_party`, `same_party` | Drop a last title part that names the correspondent |
| `amount`, `field_value` | Paperless value formats (`EUR123.45`, `YYYY-MM-DD`, 128 characters) |
| `UNREAD` | Titles saying unreadable or unknown are flagged |

Which tags are manual is no longer a fixed list in the checks: it follows each tag's mode ([Tags](#tags)). `Bezahlt` and `ToDo` are always manual; the tax tags `Steuer JJJJ` and `Steuerrelevant`, which OmNom never proposes, are proposed (decision 28).

**Status in kenny.** One complete pass with `entscheidung` and `nicht_vorhanden` is OmNom's second pass without a draft, so the status follows OmNom's `priority_checked` with no changes: `Prüfen` when correspondent or type is missing (and the model did not say the document lacks it), `entscheidung` is set, or values conflict; `Kurz prüfen` when the date is missing or correspondent or type are shown without a confirmed quotation; otherwise `Vorschlag`. A title flagged as unreadable always gives `Prüfen`. In the code the statuses and reasons are English enums; the comments give OmNom's German wording, and the UI words them.

**Special cases become configuration.** OmNom has three special cases in code that name the owner's vehicles and a vendor. Kenny reads them from optional keys in `context.json`, which OmNom ignores, so the owner's file can carry them for both:

| Key | Replaces in OmNom | Meaning |
| --- | --- | --- |
| `fahrzeuge.<name>.stichworte` | a model word that selects two vehicles in `context` | Words that also point to the vehicle; a word anywhere in the text selects it |
| `fahrzeugkonflikte` | the pair of vehicles in `review` | Lists of vehicles that exclude each other: tagging both, or one while the other's plate is in the text, holds the tags back |
| `korrespondenten.schreibweisen` | the fixed spelling of one vendor | Prefix → spelling: an accepted correspondent that starts with the prefix is written with the spelling |

Without these keys Kenny behaves like OmNom minus those special cases. To keep OmNom's behaviour, the owner adds the three entries to the private file.

**Parity with OmNom.** `tools/omnom-parity/generate.py` runs OmNom's own functions, loaded from `intelligence.sh` as OmNom's tests load them, on the synthetic cases in `tests/Kenny.Tests/Rules/Parity/cases.json` with a synthetic `context.json`, and writes `expected.json` with the OmNom commit it came from. The C# tests compare every case, including all examples from OmNom's own rule tests. When OmNom's rules change, regenerate the fixture and fix any difference in kenny. Deliberate differences, all at the edges of malformed input:

- Dates: `YYYY-MM-DD` and `YYYYMMDD`; Python also reads ISO week dates.
- An address in `context.json` that does not split into exactly street and city at `, ` makes OmNom fail; Kenny treats the whole address as the street.
- Reply values that are lists or objects instead of text count as missing; OmNom would turn some of them into text.
- `str.casefold()` is reproduced for the characters that occur in German text (ß, ligatures, long s), not for every script.

One difference is not at the edges: OmNom's fixed list of manual tax and status tags is data in Kenny (decision 28). The parity tests supply that list as manual tag definitions, so the `review` group still compares every case; Kenny's own definitions propose the tax tags.

### Tags

Decision 28. A tag is a row in `document_tags` with what the user told Kenny about it; *Settings → Tags* edits it (see [Settings](#settings)).

| Part | Meaning |
| --- | --- |
| Rule | When the tag applies, in the user's words, and optionally when it does not |
| Subjects | The persons, families, properties or vehicles the tag covers, each with the terms it appears under in documents: spellings, addresses, customer, contract and policy numbers, plates |
| Reach | Whether a document must directly concern a subject (as recipient, insured person or contract partner) or only mention one. It applies only to a tag with subjects |
| Mode | *Fill in*: the tag goes into the review draft. *Suggest*: it is offered beside the tags field and the reviewer takes it over. *Leave to me*: Kenny never proposes it |

- **Which tags Kenny proposes.** Only a tag with a rule or subjects. Any other tag is vocabulary for people: a tag typed in a review or imported from Paperless is not proposed until it gets a rule.
- **People and things.** Each person, household, community, property and vehicle of the archive context becomes a tag with subjects: a person with their full name, a household with its members, a property with its street and tenants, a vehicle with its plate, model and keywords. The rule is the context's rule for people, properties or vehicles, the reach *directly concerned*, the mode *Fill in*. This happens once per archive, after its first administrator exists, and again after a wipe (owner decision, 2026-12-23). A tag that already has a definition keeps it, a bare name gets one, and a tag removed later stays removed. A name added to the context afterwards needs its tag added on *Settings → Tags*.
- **Yearly tags.** `JJJJ` in a name stands for a year from 1900 to 2099: the definition `Steuer JJJJ` governs `Steuer 2025`. A year with a definition of its own follows that instead. A yearly definition is not offered for assignment.
- **Status tags.** `Bezahlt` and `ToDo`, in English `Paid` and `To do`, record what the owner did with a document, which no text shows, so they are always manual, whatever is stored.
- **Request.** The metadata reply's `tags` array is always empty (decision 28). The definitions are sent only to the separate [tagging task](#tagging-task).
- **Checks.** The tagging task checks the model quotation; the combined proposal additionally passes the OmNom tag checks. One positive signal gets `OneTagSignal`; a model `nein` gets `ModelDisagrees`; a *Suggest* definition gets `SuggestOnly`. Both become suggestions with their independent signals. A manual tag is excluded from the task and is not shown.
- **Default tags.** A new or wiped archive starts with general household tags (`src/Kenny.Core/Tags/Defaults/household-tags.json`; owner decision, 2026-12-23): topics such as health, insurance, home or school, each with a rule and an exclusion that separates it from its neighbours. A document can belong to several topics. The file holds the same set in English and German. Tags are shared by the household, so an archive gets one language: that of the administrator who wipes it, or of the first administrator of a new one. The tax tag starts as a suggestion, the paid and to-do tags are manual, all others fill in. The defaults are ordinary tags afterwards: they can be changed and removed, and neither an update nor a language change touches the tags of an existing archive. They name no document type, because the document type is a field of its own.
- **Import.** `tagregeln` is read on two occasions only. The migration that introduced the definitions copied the rules of the stored context, and *Settings → Tags* imports them on request: it adds a tag for each rule that has none and never changes an existing tag. Both make status tags manual and start `Steuer JJJJ` and `Steuerrelevant` as suggestions; every other rule fills in. No change to the archive context adds, changes or removes a tag. The key stays unchanged in the stored and exported JSON, because OmNom cannot start without it.
- **Limits.** A unique name of up to 128 characters; rule and exclusion up to 2,000 characters each; up to 40 subjects per tag with 40 terms each; subject names and terms up to 128 characters, and subject names unique within the tag. Whitespace is collapsed, and empty subjects and terms are dropped.
- **Privacy.** Rules and terms name people and numbers. They live only in PostgreSQL and in the request to the provider, never in a log, a task record or Git.

### Tag review record

Decision of 2026-12-22. The review record is derived from what acceptance already keeps, rather than being a second
history:

1. `document_review_evidence` says which tags the proposal offered and whether each had grade *Filled in* or *Suggested*.
2. The accepted document's `document_tags` say which tags were actually kept.
3. A final tag with no proposal check was added by hand.

Only accepted documents with a job link take part; a Paperless import is not a human review of Kenny's proposal. The
window is the most recent **100 accepted reviews visible to the caller**. No OCR, quotation or model reason is copied for
the record. The settings page shows counts and up to 20 disagreement links: a document where a proposal was removed or a
tag was added by hand. Both the counts and links use `DocumentReader.VisibleTo`, so another account's private or household
scope cannot appear.

Each tag stores `definition_changed`, the UTC start of its current definition. A change to its name, rule, exclusion,
subject list or reach moves this epoch and starts a fresh record. A mode-only change does not erase history: choosing
*Suggest* already prevents another fill-in, while changing it back to *Fill in* deliberately restores the old record.

A *Fill in* tag is temporarily demoted when the visible record has at least **10 fill-in proposals** and at least
**25 %** of them were removed. It keeps its stored mode, but the next tag task treats it as *Suggest*: one
confirmation therefore cannot make a poor rule return to automatic filling. The Tags page marks it *Demoted to suggest*
and shows the counts and percentage. Changing its name, rule, exclusion, subjects or reach resets the demotion. A window
with fewer than 10 fill-in proposals is never demoted.

The page labels the five counts separately: fill-in kept, fill-in removed, suggested and kept, suggested and removed,
and added by hand. A suggested-but-unused tag is recorded as a suggested removal; it is not silently treated as no
proposal. A yearly definition matches its concrete `JJJJ` years in the record.

### Try a tag rule

*Settings → Tags → Try rule* is a paid-action workflow, not a save. The first click prepares and displays everything that
needs confirmation without contacting the provider:

- a sample of at most **12** accepted documents visible to the caller, using up to 1,000 recent reviewed documents to choose
  six with the tag and six similar without it;
- documents with the same correspondent or type and overlapping title/summary words rank first among the negatives;
- the number with and without the tag and a conservative estimate for the initial request to each document.

If one side has fewer matches, the remaining space goes to the other side. Documents with no usable page text or retained
import content cannot be sampled. Preparing the plan never creates an AI task, reservation or provider request.

*Run paid trial* sends the unsaved definition as the only candidate of the existing `tag-rule-trial` task, one task per
visible document. The prompt version and strict yes/no/unsure schema are those of [Tagging task](#tagging-task), but the
initial output limit is 2,048 tokens (4,096 after a length retry). A tag `yes` for a document that lacks it is *Would gain*;
a `no` for a document that carries it is *Would lose*; the other matches stay *Unchanged*; `unsure` is *Needs a decision*.
The result shows the title, current tag state, reason and supporting passage as a link to the archive document.

The run rechecks access to every sampled document and refuses a definition that changed after the estimate. It stops at the
first daily-limit or provider failure and shows the partial result and actual reserved/settled cost. The *Cancel trial*
button and circuit disposal cancel the active request; an unknown transport outcome keeps the reservation counted, as for
every other paid task. No document, tag assignment, rule or review record is changed by a trial. Its source is the
document ID and safe task checks only; no plan or reply enters archive metadata.

### Costs

Tokens and estimated cost are logged per task: chat at 0.70 USD per million input and 2.10 USD per million output tokens (OmNom's estimate), embeddings at 0.10 USD per million input tokens, and Mistral OCR per page at `Mistral:OcrPricePerPageUsd` (0.004 USD, Mistral's list price of 4 USD per 1000 pages in December 2026). Every paid request goes into the spending ledger (task, job/document/source IDs, kind, provider/model, time, pages or tokens, estimated cost; no content). A PostgreSQL advisory transaction lock makes the check-and-reserve step atomic, including across concurrent OCR, chat and embedding tasks. The estimate counts while the request is in flight and is then replaced with actual reported usage. A crash or an unknown transport outcome leaves the conservative reservation counted; a response that proves no paid work occurred releases it.

One shared **daily limit** covers all paid capabilities per local day (`Mistral:DailyLimitUsd`): 2 USD in production (decision 16), 5 USD on a development day (decision 20). Raising it is the owner's decision.

A request that does not fit is not sent: the job falls back to Tesseract (later also manual filing for the AI step), and the review says why. The home page shows today's estimate against the limit. The review shows the job's estimated cost. *Re-analyse* asks for confirmation, because it is paid again.

## Look and feel

Decision 21. Kenny's portrait (master: [assets/kenny-portrait.png](assets/kenny-portrait.png); web sizes in `src/Kenny.Web/wwwroot/img`) appears in the header, on the sign-in page, while Kenny enhances a job's pages and builds its PDF, when the job is done, on the error page, and as the favicon. The inbox activity strip on Home uses a plain inbox icon, because the drawings below are unreadable that small.

Drawings of Kenny show what he is doing (owner decision, 2026-12-23). They are WebP files in `wwwroot/img`, decorative (empty `alt`) and never the only sign of a state; the text beside them says it.

| Drawing | Meaning | Where |
| --- | --- | --- |
| `kenny-scan`, `kenny-upload`, `kenny-research` | The three things to do | The cards on Home, on a sage, coral and lilac panel |
| `kenny-sleep` | Nothing to do | Inbox all caught up; a job waiting for another to finish processing |
| `kenny-ai` | Reading with the AI | A job's Mistral OCR and analysis steps; *Ask Kenny* while it searches |
| `kenny-review` | Puzzled, or needs a person | *Decision needed* in the review; Research without matches; page not found |

The palette complements the cream and tan fur instead of copying it:

| Name | Role | Main tone |
| --- | --- | --- |
| lagoon | Primary actions, links, the circle behind the portrait | `#226d6c` (white text 6:1) |
| cream | Page background, borders, input fields | `#fbf6ef` |
| ink | Text; `ink-500` for secondary text; `ink-950` for the header, with white text | `#1e2a36`, header `#111820` |
| coral | Small, playful highlights (*Ready for review*, new correspondent, the user's initial) | `#a3432c` on `#fde6de` |
| lilac | The panel behind the research drawing; never behind text | `#ece8fb` |
| sage, honey, brick | Success, warning, problem | `#276b43`, `#7a4b00`, `#b42318` on light tints |

Text pairs meet WCAG AA (4.5:1). Each screen has one primary (lagoon) action, except Home's equally prominent scan, upload and research actions; destructive buttons are quiet until confirmed. The job page shows the job's progress as steps: Scan, Process, Review, Done. The theme and the shared component classes (`btn`, `card`, `input`, `alert`, `badge`) are in `src/Kenny.Web/Styles/app.css`; badges keep explicit CSS classes because their names are built at runtime (`status-…`, `grade-…`, `job-…`), which Tailwind's scanner cannot see. The plan for making the UI friendlier is in [ui-plan.md](ui-plan.md).

## Review screen

Decision 2: every document stops here, and a person accepts it. Designed for a PC screen: pages and fields side by side, keyboard-friendly (tab order, Enter to confirm). On a narrow screen the sections stack, so a phone can still finish a review.

- **Pages:** thumbnails and a PDF preview. Rotate, delete, reorder, restore a removed blank page, switch enhancement off for a page, rescan or append pages. Changing pages repeats OCR and, after confirmation, the analysis.
- **Fields:** title (counter against 128 characters), date, correspondent, document type, tags, custom fields, summary. Each AI value shows its quotation and grade. Values the checks held back are not filled in; they appear below the relevant field with their evidence and reason and can be taken over with one tap, because the person reviewing is the evidence.
- **Correspondent:** a text field with the AI's proposal. The picker of existing Paperless correspondents and the `match_partners` verdict went with the upload (decision 24) and return with Kenny's own archive.
- **Warnings at the top:** `entscheidung` as a question, a title flagged as unreadable or unknown, a possible document number in the title, values over 128 characters, analysis or Mistral OCR unavailable.
- **OCR comparison (prototype):** both OCR texts side by side per page, with differences highlighted, and for each AI value whether its quotation is found in the Tesseract text, the Mistral text or both. *Analyse with Tesseract text* repeats the AI step on the other text for comparison; it is paid, so it asks first.
- **Actions:** *Accept*, *Re-analyse*, *Discard* (with confirmation). A job can be left in review and picked up later from the job list, on any device, by any signed-in user. The form shows *Saving…*, *Saved* and save failures. Revision checks stop a stale browser from overwriting a newer draft or accepting it; the reviewer can reload the latest saved draft explicitly.

**Implemented so far: fields and accept.** The review and archive editor always show title, date, correspondent, tags and summary. Document type and custom fields appear when populated; searchable *Add field* exposes other available fields. A selected or cleared field remains visible during editing, and an explicit remove action clears it. The document type is a drop-down that always lists every fixed type, whatever the field already holds; a current value outside that list stays selected as an extra entry, and the last entry, *Other type…*, opens a text field for a name of one's own, which acceptance creates as a new type. Review also shows otherwise empty fields with held-back suggestions. Tags are inline chips with autocomplete over the archive's tags and the people and things of the archive context. Suggested tags stand beside them as dashed chips: <kbd>Enter</kbd> or a click adds one, <kbd>Delete</kbd> or × dismisses it, *Add all* takes several, and a suggestion left untouched is dropped on *Accept* without a question (owner decision, 2026-12-23); the title counter appears above 110 characters. The review asks nothing of Paperless (decision 24). Every change is saved at once to `review.json` in the job folder, the draft, so a job can be left and picked up on any device. <kbd>Ctrl</kbd>+<kbd>S</kbd> (or <kbd>⌘</kbd>+<kbd>S</kbd>) commits the focused edit and retries a failed save without accepting. Saves show progress, success and a recoverable failure state. A monotonically increasing revision prevents a stale browser from overwriting a newer draft; acceptance takes the same per-job gate, rechecks the complete draft against validation and only advances the stored revision it was shown. A conflict keeps the browser's unsaved edits and offers *Reload latest saved version*. The first open fills the draft from the AI proposal: the values the checks accepted and the title without a trailing correspondent (`without_party`). Values the checks held back appear beside their field with quotation and reason and are taken over with *Use*; a tag whose mode is *Suggest* appears there as *Suggested* ([Tags](#tags)). Problems that stop *Accept* are shown on the field and as links above the buttons: an empty or overlong title, an invalid date, a name over 128 characters, a value that does not fit the field's type in `context.json` (`Geldbetrag` an amount with currency such as `EUR123.45`, `Datum` a date as `YYYY-MM-DD`). *Accept* saves the draft, checks the same revision and files the independent document before ending the job (see [Job lifecycle](#job-lifecycle)); a filing failure leaves the review available with a retry message. *Analyse again* (paid, confirmed) runs the AI step again on the stored OCR text and starts a new draft. Page editing (rotate, delete, reorder, restore, rescan, append) and the OCR comparison come in a later branch.

**Implemented so far: review queue.** The ready reviews form one queue in the inbox's order (oldest first). A bar above the review shows *Review 2 of 5* and, when jobs wait in recovery, a link to them with their count, so a failed job is never hidden by the queue. *Accept & next* (<kbd>Ctrl</kbd>+<kbd>Enter</kbd>, <kbd>⌘</kbd>+<kbd>Enter</kbd> on a Mac) commits the draft on screen, checks it, accepts exactly that revision and opens the next ready review; the next review after an accepted one is the one that followed it, wrapping around to the start. *Skip* (<kbd>Alt</kbd>+<kbd>N</kbd>) commits the draft, which may still have problems, and leaves the job in the queue, where it comes back after the others; on a job that is not in review, the same key and a *Review next* button resume the queue. Before either action the focused field hands over its value and any running save finishes. Nothing advances unless the draft was saved: a failed save, a stale revision (another browser saved or accepted meanwhile) or a validation problem keeps the job and the browser's edits on screen with the usual save state, reload offer or field problems, and a note why Kenny stayed. Nothing is ever accepted on its own: once the current draft is saved and valid, the next review is read ahead (pages, texts, proposal and draft) without changing its state, and on arrival it is checked again against the stored job and draft, so a review accepted or edited elsewhere in the meantime is not shown stale. The title field takes the focus after moving on. The aim is to open the read-ahead review in under 250 ms; this is a [target](vision.md#8-speed-and-friction-budgets), not a measured result. The queue logic lives in `ReviewNavigator` (Kenny.Core); the page and the bar only show it.

**Implemented so far: layout.** On a PC (from 1024 px wide) the review has two columns. The document is on the left and stays in view while the page scrolls (sticky). Its single compact toolbar has tabs and a fit selector, defaulting to *Fit page*; *Fit width* or a click on the page enlarges it. Previous/next controls and thumbnails appear only for multipage documents; arrow keys and page notes remain available. Other tabs show *Mistral text* and *Tesseract text* (each with its figures and a note on which text the AI read), and *AI checks* (the AI's title and summary, every value with quotation and grade, missing values, the AI's doubts, tokens and the job's estimated cost). A tab whose content is missing, such as Mistral's text after a Tesseract-only run, is left out. The form is on the right with labels above the fields, and its actions stay at the bottom while editing. On a narrow screen the form comes first and the document follows. One screen rather than two, because the review is checking values against the paper: splitting it would separate the two again.

## Paperless

Kenny writes nothing to Paperless (decision 24) and no longer asks it who may sign in (decision 25). It keeps the read side of its client for the later one-time import, including a [fake-backed source coverage check](paperless-import-notes.md#source-read-coverage-p1). The app does not run the check or call Paperless, and Kenny starts without the token.

Inside the Docker network Kenny reaches `http://webserver:8000` with `Host: localhost`, which Paperless accepts even when `PAPERLESS_URL` limits host names. The token of `kenny` is a file on the NAS with private permissions, mounted into the container; never in Git or the image.

## Sign-in and access

Decision 25: Kenny's own accounts, in the table `accounts` (`src/Kenny.Core/Access`).

- **Accounts.** A username (1 to 64 letters, digits and `. _ - @`; unique and matched ignoring case, kept as typed), a display name, a password hash, an admin flag, a disabled flag, a security stamp, and when it was created, changed and last signed in. Jobs keep the username as text (`user_name`, `reviewed_by`), so the jobs from the Paperless sign-in stay as they are.
- **Passwords** are hashed with ASP.NET Core Identity's `PasswordHasher<T>` (PBKDF2 with a salt per password; Kenny rehashes at the next sign-in when the hasher's defaults grow stronger), without the rest of ASP.NET Core Identity: its tables, UI and token machinery are more than a household needs. At least 12 and at most 256 characters, not the username, no composition rules (NIST SP 800-63B). A password is never stored, logged, returned or written back into a page.
- **Signing in.** `/sign-in` checks the username and password. An unknown username, a wrong password and a disabled account get the same answer and take as long (a dummy hash is checked), so the page does not reveal which accounts exist. Attempts are rate-limited in memory: after 5 failed attempts for a username (case ignored) or 20 from one client address within 15 minutes, further attempts are refused until the oldest failure is 15 minutes old. A successful sign-in clears the username's count. A restart forgets the counts.
- **The cookie** holds the account ID, username, display name, the role `admin` when set, and the security stamp, encrypted with ASP.NET Core data protection (keys in `SignIn:KeyFolder` on the volume, mode 700). Every request compares the stamp with the account's: a new password, a reset, a changed admin flag or a disabled account changes the stamp and ends the account's sessions on every device at their next request; a changed display name is taken over. A page already open in an interactive circuit keeps running until its next request. Cookies from the Paperless sign-in carry no stamp, so everyone signs in once more.
- **Session.** It lasts `SignIn:SessionDays` (30) days after the last visit on a device (sliding expiration) and ends with *Sign out*, a form post with antiforgery token. The cookie `kenny.session` is HttpOnly, SameSite=Lax and Secure behind the HTTPS proxy.
- **Access.** Every page, the job endpoints and the page images and PDF need a signed-in user (a fallback authorization policy); only `/sign-in`, `/healthz`, `/readyz`, static assets and the error pages are open. After sign-in Kenny returns to the page asked for, and only to an address on Kenny itself. A job records the user who started it and the one who accepted it (decision 12).
- **Your account** (`/account`, the name in the header): everyone changes their display name, chooses English or German for the web interface and, with the current password, changes their password. A language change applies to every device signed in to that account and renews this device's cookie; it does not end sessions. A new password ends the other sessions; this device's cookie is issued again in the same request, so it stays signed in.
- **Settings → Accounts** (`/settings/accounts`, admins only, the role checked on the page and again in `AccountService`): add an account with a first password to pass on, reset a password, make or remove an admin, disable or enable. Admins cannot disable themselves or remove their own admin role, so the last admin always stays. The other settings stay open to every account (decision 22).
- **The command** `kenny accounts add <username> [--admin] [--name "…"] [--language en|de]`, `kenny accounts set-password <username>` and `kenny accounts list`, run in the container ([production command](deployment.md#first-installation)) or on the workstation (`dotnet run --project src/Kenny.Web -- accounts …`). It migrates the database like a start, then works on it and exits, logging only warnings. Passwords are asked for twice without echo, or read one per line from redirected input; never as arguments, which would leave them in the shell history and the process list. Only someone who can run commands in the container can use it, so it needs no sign-in. The sign-in page points to it while no account exists.
- **Logs** use account IDs for successful sign-ins and account changes, and record refusals without usernames; never a password or hash.

## Settings

Decision 22. The settings pages (*Settings* in the header) change settings while Kenny runs; changes apply at once, for every user, without a restart.

- **Storage.** The table `settings` in Kenny's PostgreSQL database: one row per section (`general`, `scanners` and the complete `archive-context`), the value as `jsonb`, with who changed it last and when. New general settings go into the JSON of that section.
- **Precedence.** A value saved on a settings page overrides `appsettings*.json` and environment variables. A general value equal to the file's default is stored as unset, so a later change to the files still applies; each general field shows whether it is at its default and offers *Use the default*. Scanners start with the configured list; the first settings change stores the complete list, including any configured scanners. Thereafter the stored list, even when empty, overrides the configured list.
- **Live.** Each save signals the options to rebuild (`IOptionsMonitor`); the sign-in cookie's lifetime follows too. Code that reads an editable setting uses `IOptionsMonitor`, never a snapshot taken at start.
- **Checks.** A change is saved only when every field is valid and the whole configuration with it passes the start-up validation, so a saved setting never keeps Kenny from starting.
- **Scanners.** Every signed-in user may add, edit and remove scanners. A scanner cannot be renamed, moved or removed while an unfinished capture refers to it; finish or discard that capture first. A scanner edit or removal and the creation of a capture are coordinated so the capture does not lose its scanner. Scanner changes take effect without restarting; simultaneous edits based on an outdated list are refused.
- **Not editable.** The safety gates of decision 18 (`Ocr:*`), other service addresses, file paths and secrets stay in the files.
- **Archive context.** The database copy is imported once from `Context:File`, and is then the source of truth. *Settings → Archive context* edits the lossless OmNom JSON. A save validates it, synchronizes D2's fixed document types and custom fields in the same PostgreSQL transaction, and atomically exports it for OmNom with mode 600. Its `tagregeln` key is optional and is kept only for OmNom; a save never adds or removes a tag. If the vocabulary is still used by a document, or the export mount is not writable, nothing is saved and the page gives a specific diagnostic. The file is never reread on an ordinary restart.
- **Tags.** *Settings → Tags* lists every tag with its mode, or *No rule* for a tag Kenny does not propose, and filters the list by name. The editor sits beside the list from 1024 pixels and below it on narrower screens. Choosing a tag moves focus to the editor heading and brings it into view. Every signed-in user may add a tag, edit its [definition](#tags) and remove a tag that no document carries. A save based on a form that somebody else's change has overtaken is refused, as is a name another tag has. The mode of `Bezahlt` and `ToDo` cannot be changed. A change applies to the next proposal and to a review the next time it is opened, because the checks run again on every read.
- **Garbage collection.** *Settings → Garbage collection*, for administrators only, removes the trash of every account permanently; see [Trash and garbage collection](#trash-and-garbage-collection).
- **About.** *Settings → About* shows the web assembly's build date and time in the configured display formats and server time zone, and its full source commit. The build embeds these values; CI passes the checked-out revision into the production image because its build context excludes Git metadata. A commit identifies the checkout, not any uncommitted changes. A value that was not available at build time is shown as unavailable. Local Docker builds can supply the commit with `--build-arg SOURCE_REVISION=<commit>`.
- **Log.** The section, never the user name or values.

**Implemented so far: general settings, scanners and archive context.** Date and time format (with a live example), the daily Mistral limit (0 to 1,000 USD), abandoned empty job retention (1 to 365 days), how long a session lasts (1 to 365 days), scanner management, and the lossless editable OmNom context. *Accounts* is described in [Sign-in and access](#sign-in-and-access); preset editing follows separately.

To undo every general-settings change made in the UI, delete only that row: `delete from settings where key = 'general';` in `psql` (development: `docker compose -f deploy/dev/compose.yml exec postgres psql -U kenny`), then restart Kenny. Do not delete `archive-context` casually: its database copy is the current reviewed vocabulary and the corresponding export already contains the same JSON.

## Configuration

`appsettings.json` with defaults, overridden by environment variables; secrets only as files.

| Setting | Example | Notes |
| --- | --- | --- |
| `Logging:Level` | `Information` | Startup minimum in production: `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` or `None`, set by `Kenny__Logging__Level`. More specific category or provider rules can be stricter, not less strict. Development retains its existing `Error` setting and category precedence; VS Code's **Kenny (full logging)** profile sets `Trace`. See [deployment.md](deployment.md#logs) for production diagnostics |
| `Paperless:Url` / `Paperless:HostHeader` | `http://webserver:8000` / `localhost` | `Host` is sent only when set; leave it empty for an HTTPS address. Development: `~/.config/kenny/paperless_token` as `TokenFile` |
| `Paperless:TokenFile` | `/run/secrets/paperless_token` | Private file on the NAS, for the later import; Kenny starts without it |
| `SignIn:KeyFolder` | `/data/keys` | Data protection keys for the sign-in cookie, on the volume so sessions survive a new container (development: `data/keys`) |
| `SignIn:SessionDays` | `30` | Sliding: counted from the last visit; 1 to 365. Editable on the settings page |
| `Display:DateFormat` | `dd.MM.yyyy` | How the UI shows dates (26.12.2026), a .NET custom format that must show day, month and year. Dates in the review draft stay `YYYY-MM-DD`. Editable on the settings page, as is the time format |
| `Display:TimeFormat` | `HH:mm` | How the UI shows a time after the date |
| `Database:Host` / `Database:Port` | `kenny-postgres` / `5432` | The PostgreSQL server (decision 23). On the NAS the container name, because Kenny is also on the Paperless network. Workstation development: `localhost` / `5433`; dev containers and Codespaces: `postgres` / `5432`, using their existing service. Database tasks follow that target; see [development.md](development.md#vs-code). Not editable on the settings page |
| `Database:Name` / `Database:User` | `kenny` / `kenny` | |
| `Database:MigrateOnStartup` | `true` (production Compose: `false`) | Off: Kenny starts only against a database that matches its migrations, which `kenny database migrate` applies first ([deployment.md](deployment.md#database-migrations)) |
| `Database:PasswordFile` | `/run/secrets/postgres_password` | Private file (mode 600) holding only the password; never in a setting, a log or an exception message. Development: `~/.config/kenny/postgres_password` |
| `Mistral:KeyFile` | `/run/secrets/mistral_key` | A leading `~/` means the home folder (development: `~/.config/kenny/mistral_key`) |
| `Mistral:Model` | `mistral-large-4-0` | |
| `Mistral:EmbeddingModel` / `Mistral:EmbeddingDimensions` | `mistral-embed` / `1024` | The first embedding model and the fixed pgvector column width; provider implementations can otherwise be replaced through dependency injection |
| `Mistral:DailyLimitUsd` | `2` (development: `5`) | All paid requests, per local day (decisions 16 and 20); 0 to 1,000. Editable on the settings page |
| `Mistral:OcrPricePerPageUsd` | `0.004` | |
| `Mistral:Url` | `https://api.mistral.ai/` | Changed only for tests |
| `Enhancement:BlankDarkShare` | `0.005` | Below this share of dark pixels a page is blank |
| `Ocr:Engine` | `Tesseract` \| `Mistral` \| `Compare` | `Compare` (prototype default) needs `Ocr:TestDocumentsOnly=true` or `Ocr:MistralRetentionConfirmed=true`; `Mistral` needs the confirmation |
| `Ocr:TestDocumentsOnly` | `true` | The owner declares that only test documents are scanned (decision 18) |
| `Context:File` | `/config/context.json` | OmNom-compatible `context.json`: imported once, then replaced atomically after every settings change. The parent directory must be a writable mount, not a read-only single-file mount. The handover calls the setting `Context__Path`; Kenny keeps all settings under `Kenny`, so it is `Kenny__Context__File`. Development: the synthetic `examples/context.example.json`, unless the Git-ignored `src/Kenny.Web/appsettings.Local.json` names another file (a copy of the development context in `~/.config/kenny/`). A leading `~/` is the home folder |
| `Mistral:ChatInputPricePerMillionUsd` / `Mistral:ChatOutputPricePerMillionUsd` / `Mistral:EmbeddingPricePerMillionUsd` | `0.70` / `2.10` / `0.10` | OmNom/Mistral estimates; compare with the current provider billing before live use |
| `Scanners` | list of `{ name, url, esclRoot? }` | Initial list; after a settings-page change the saved list takes precedence |
| `Presets` | list as in [Presets](#presets) | |
| `Jobs:Folder` / `Jobs:RetentionDays` | `/data/jobs` / `14` | Relative paths (development: `data/…`) are relative to `src/Kenny.Web`. Empty-job retention and idle temporary file cleanup: 1 to 365 days, editable on the settings page. Captured work and accepted jobs do not expire |
| `Archive:Folder` | `/data/archive` | Private immutable originals and derivatives, separate from job folders and the web root (development: `data/archive`) |
| `Jobs:PdfMaxFiles` / `Jobs:PdfMaxBytes` / `Jobs:PdfMaxPages` | `25` / `104857600` / `500` | Per-request file count, per-file byte limit and per-file page count. Limits are enforced independently for each result |

The owner's real `context.json` stays on the NAS and is never in Git, the image, logs or the conversation. The first start imports it into PostgreSQL; later Kenny reads that copy. The export replaces the file for OmNom with a private temporary file and rename, so a database change is refused when the file cannot be written. The deployment therefore mounts a private parent directory (the template uses `./context:/config`) read-write, with `/config/context.json` inside it; a read-only bind mount or a single-file bind mount is intentionally rejected. The file and its directory belong to Kenny's service user and remain private. On the workstation, a development copy in `~/.config/kenny/context.json` (mode 600) is named in `appsettings.Local.json`; saves update that local export only and do not send anything over SSH. The repository holds two synthetic examples: `docs/context.example.json` from the handover (the format reference) and `examples/context.example.json` (development and tests, with Kenny's optional keys). Both are checked by tests.

**Context check.** Every key from the handover's table must exist, with its type: `eigene_namen` a list of strings; the three rule texts strings; `personen`, `tagregeln` and `zusatzfelder` objects of strings; `haushalte` and `korrespondenten.bankhinweise` objects of string lists; `immobilien` and `fahrzeuge` objects of objects; `korrespondenten.regel` a string. Two keys are looser than the handover's table, because the owner's file differs from it and OmNom accepts both: `zielbetrieb.titel` may be a string or an object (the owner's has schema, example, rule and approval), which goes to the model unchanged as in OmNom; `gemeinschaften` must be an object, with any values (a description in the handover, a member list in OmNom's tests, an object in the owner's file), because OmNom reads only the names.

## Privacy and logging

- Job images, OCR text, AI replies and review drafts (`review.json`: titles, values, summaries) remain in the job folder (mode 700) and the signed-in review UI. Explicit discard deletes the folder; automatic expiry is limited to abandoned empty jobs (see [Job lifecycle](#job-lifecycle)). An accepted job keeps its files. Acceptance copies originals and derivatives into the private archive blob store and stores document text, reviewed metadata and proposal evidence in PostgreSQL behind the document read policy. No document bytes or content are written to logs.
- Production defaults to `Information` and higher, with EF Core categories disabled, including failed-command SQL and exceptions that may contain private database values. EF sensitive-data logging is explicitly disabled in every environment. Development keeps its trace-heavy Kenny and debug-heavy framework category settings. Production diagnostics require explicit configuration; see [deployment.md](deployment.md#logs).
- Exact uploaded PDF bytes are separately verified and kept in the private archive original store. Explicit discard deletes the job folder but does not alter an immutable, content-addressed blob.
- The archive context's owner-specific names and rules live in the private `archive-context` settings row and the authenticated settings UI, then in a mode-600 `context.json` export. Its values never enter logs. A synthetic example, never the imported owner data, is used by tests and is the only context kept in Git.
- Paperless import job rows contain only counts, IDs and diagnostic codes.
- Kenny's application logs use job and account IDs, page counts, durations, HTTP status codes, token counts and estimated costs, not usernames, content, quotations, prompts, reasoning or secrets. Unexpected application failures record an exception type rather than its potentially sensitive message. AI task provenance is subject to the same content rule: it contains IDs, versions, provider/model names, target names and decisions, but no prompt, OCR text, proposed values or replies.
- Metadata corrections preserve immutable bytes and record reviewed history.
- Mistral receives the OCR text (chat) and, with `Mistral` or `Compare`, the enhanced PDF (OCR). Before retention for OCR is confirmed, only test documents are scanned. Paperless receives nothing but sign-in checks (decision 24). Nothing else leaves the NAS.
- Kenny is reachable only in the home network through the DSM reverse proxy with HTTPS; it is never exposed publicly.

## Tests

Development runs against fakes first, then the development Paperless, and production only with the owner's go-ahead. No paid Mistral requests without the owner's go-ahead.

GitHub Actions runs all tests except the paid live one, and tests the production image on Docker Engine 24.0.2, on the release pull request into `main` and at publishing; other pull requests get the fast run ([deployment.md](deployment.md#github-actions)); its dependencies and local test commands are described in [development.md](development.md#build-test-run).

- **Database:** tests that need the database run against a real PostgreSQL: one container per test run through Testcontainers (an xUnit assembly fixture), with the image pinned in `deploy/dev/compose.yml`, so tests and development run the same server. The migrations are applied once to a template database, and each harness or test gets its own copy (`CREATE DATABASE … TEMPLATE`), dropped afterwards. Without Docker these tests skip with a clear message. Covered beyond the existing tests: the migrations apply to an empty database, the model has no change missing from the migrations, times round-trip in UTC for jobs, costs and settings, concurrent changes to one job are not lost, Kenny does not start with incomplete settings, without the password file, when the server does not answer (a Unix socket path, no network) or when it refuses the password, and the NAS template pins the same image as development.

- **Fake eSCL scanner** (`tools/Kenny.FakeScanner`): an ASP.NET Core app that serves capabilities, status, jobs and synthetic A4 pages with a little German text (Magick.NET), and simulates an empty feeder (`PagesInFeeder=0`), a paper jam after page N (`JamAfterPage`), a busy scanner (`Busy`), cancellation, slow pages (`PageDelayMs`) and the HP's short `Processing` after a job (`SettleMs`). PDF-only devices are still to come. Used in-process by tests and standalone for UI work.
- **Mistral** mocked with WireMock.Net: string vs block content, embedding vector order, `<think>` and fences, invalid JSON, missing keys, `finish_reason: length`, 401/402/429/5xx.
- **Paperless** as an in-process fake with state (`tests/Kenny.Tests/Paperless/FakePaperless.cs`): labels, custom fields and documents, answering the reads Kenny keeps for the import (`PaperlessReadTests`, which also checks that Kenny sends only `GET` requests). P3's synthetic source opens originals from memory and checks pause across a new runner, cancellation and restart, failed-read retry, exact SHA-256 refusal, relationship stopping, final reconciliation and unchanged counts after replay. It makes no HTTP request. The upload's tests went with it (decision 24). The draft: values from the proposal, the title without correspondent, every custom field, and every validation rule, with fields typed from `context.json` alone. *Accept*: the job files one source-keyed archive document with source pages, originals, derivatives, per-page OCR, typed reviewed values, reviewer, times and proposal evidence, then becomes `Done` and keeps its folder. Repeated acceptance, a stale revision and an injected archive write failure leave exactly one recoverable filing, or none before retry; retention never deletes a done job.
- **Accounts and sign-in** (`tests/Kenny.Tests/Access`, `tests/Kenny.Tests/Web/AccessTests.cs`): the password stored only as a salted hash; username rules and uniqueness ignoring case; weak passwords refused; one's own password change needs the current one; a reset, a disabled account or a changed admin role ends the sessions, a new display name or UI language does not; only admins manage accounts, and never their own flags; the sign-in time recorded. Signing in: ID, name, language and stamp; case and spaces in the username; a wrong password and an unknown user answered alike; a disabled account refused; the throttle; no request to Paperless. The command: the first admin with the password read twice, differing or weak passwords refused, a reset, the list without secrets, and the usage for unknown commands or a password given as an argument. In the web app: an account signs in, returns to the page asked for and signs out; a wrong password (not written back); the sign-in page's hint while no account exists; a disabled account's session ends at the next request; a changed password keeps this device signed in and retires the old one; an English/German account change renews the culture, and wins over the browser language, while the sign-in page follows the browser and falls back to English; only admins reach *Settings → Accounts*; pages, job endpoints, page images and the PDF redirect to the sign-in, while the health check, the sign-in page and its assets stay open; no redirect to another site. Resource-key parity and representative localized UI, accessibility and formatting output are tested. Other web tests sign in as a synthetic admin.
- **OmNom parity:** a small Python script in `tools/` runs OmNom's functions (`evidence`, `review`, `match_partners`, `without_party`, `amount`, `date_matches`, `period_matches`) on synthetic inputs and writes their results as JSON fixtures; the C# tests must produce the same output. The fixtures are regenerated when OmNom's rules change.
- **Pipeline:** enhancement on synthetic test images (straight, skewed, blank with noise), the external-tool wrapper (arguments without a shell, exit codes, timeouts, missing tools), Mistral OCR against WireMock (answers, retries, errors, missing key), the spending limits, and processing end to end with `ocrmypdf` (skipped when it is not installed), including the fallback to Tesseract, the daily limit and a restart during processing. `ocrmypdf` in the container image is covered by the smoke test. The AI step against WireMock: OmNom's settings through `Microsoft.Extensions.AI`, reasoning blocks and fences dropped, format errors fed back, the larger token limit after `length`, stops on 401/402/404, retries on 429/5xx, no request without context or over the daily limit, and processing that still reaches the review when the AI fails. Task tests cover job/document source provenance, safe per-value checks, provider/model/prompt versions and costs without content, plus atomic concurrent reservations shared by OCR and chat. A missing provider records a skipped task, sends nothing and leaves local/manual work available. The context check: both synthetic examples pass, a missing key or a key of the wrong type is named without its value, and Kenny does not start with a missing or broken file. One paid test (`Kenny.Tests.Live`) sends a synthetic page through the whole pipeline to the real Mistral OCR and chat; it runs only with `KENNY_LIVE_MISTRAL=1` and the key file, and passed on 2026-12-19.
- **PDF intake:** synthetic generated PDFs cover a multi-file batch, one result per file, private SHA-256 original preservation, independent exact duplicates, bad-sibling isolation, I6 source/page identity, embedded-text reuse and OCR fallback. Multipart tests check the per-file response and antiforgery. Poppler and OCR tool tests skip clearly when those tools are unavailable.
- **Review queue:** the next review follows the queue order and wraps around, so a skipped review comes back; *Skip* saves an incomplete draft and leaves the job in review; *Accept & next* accepts only the job on screen and continues after its place; a validation problem, a stale revision and a failed save each block both actions and keep the edits; the read-ahead review is not accepted and is refreshed after edits or an accept elsewhere.
- **UI:** the review page renders the saved draft for editing with *Accept*, without asking Paperless, and shows its place in the queue, the shortcuts, *Skip* and the recovery count; a done job offers the next review (prerendered HTML). The archive page renders independently of job folders, links values to available source pages, and serves every original/preview through the document access check. bUnit tests cover the queue bar: the shortcuts, ignoring them while a save runs, *Skip* without another review and the keyboard module's registration.
- **Tags:** rule tests cover the three modes, yearly definitions and the request entry of a tag with subjects; database tests cover saving, the stale-form and in-use refusals, the first import and the migration that copied the stored rules; component tests drive *Settings → Tags*. OmNom parity runs with OmNom's manual list as tag definitions and the deliberate empty `tags` object in the metadata request. Mocked chat and database tests cover one verdict per candidate, format retries, OCR boundaries, inaccessible precedents, signal combination, daily-limit failure, re-running tags from stored OCR, the review record and rule trials. Trial tests verify a free capped preparation, the cost confirmation in the component, gain/loss results, access rechecks, budget and stale-definition stops, cancellation and unchanged document tags.
- **Correction reuse:** synthetic database tests verify that accepted D8 examples and explicit rules cannot escape the archive access predicate. Mocked metadata requests contain relevant support without changing the provider reply, and a held-out evaluator fixture reports repeated mistakes without network calls. OmNom parity still runs over the unchanged no-support path.

### Development Paperless

The Settings → Development page is available to signed-in administrators in every environment for now. Its
import is restricted to `https://dev.paperless.home.arpa`, with an empty `Paperless:HostHeader`; it files documents
from development Paperless into the current Kenny instance, owned by the importing administrator. It reads a complete,
unsplit directory export, excludes trashed documents and deleted notes and field values, and checks its active inventory,
metadata and original hashes against the read-only Paperless API before filing anything. A restricted token or
inconsistent export stops the run. The server continues independently of the browser, and a repeat with the same export
and owner resumes checkpoints without duplicates.

Exact mode is the default: supported metadata is mapped into Kenny, and the covered source metadata, including
document-wide text, notes and unsupported custom-field values, is also retained with each document. The optional AI
mode first reruns Kenny OCR from each PDF, JPEG or PNG original. It then uses the normal metadata prompt and local
checks to replace title, summary, date, correspondent and document type automatically. A reply that is not locally
valid is not filed. Imported tags and supported custom fields are kept exactly; the separate AI tagging task does not
run.

AI mode keeps both the original and Kenny's OCR PDF, with page-attributed Tesseract/Mistral text, while the original
Paperless text and notes remain in source metadata. OCR and chat use the shared daily budget. A budget pause leaves the
current item pending without filing stale metadata; use the same mode and unchanged export to resume. Private OCR
and model-reply artifacts are reused after interruption and removed after the checkpoint is committed. A checkpoint
lost after filing reopens the existing source key and does not repeat paid requests.

Text is searchable and shown with its notes without inventing page citations for retained Paperless text. Mapping
issues are shown on the support page. Original Paperless permissions, versions, derivatives and relationships
without a Kenny target are not recreated; keep the independent export. The exact and AI modes have synthetic
coverage but not yet a real development-export rehearsal. Setup, permissions and the private export folder are in
[development.md](development.md#development-paperless).

### Development document reset

The administrator support page can irreversibly wipe data in any environment, including production, after typed
confirmation. Kenny stays running and confirms completion. It clears the current PostgreSQL schema's application
tables, including settings, correction rules, AI provenance and spending history, as well as job folders and archive
originals, derivatives and thumbnails. Accounts and migration history remain; account sign-in and scanner selection
history are cleared. Database extensions and their own tables are not removed.

The configured context file, credentials, operational configuration, external Paperless exports and backups are not
deleted. The configured context remains available in memory and its vocabulary is imported again when needed for new
work. Other open browser circuits reload after a successful wipe so they do not retain the old displayed state.
Erasing the `costs` rows also erases request history, but the amount spent on the current local day survives as one
aggregate guard on every account. Paid requests cannot use the reset to exceed the configured daily limit. The floor has
no provider, job or request IDs, is never logged, expires at local midnight, and is removed only with the account.

Kenny refuses a reset immediately while foreground work is active. Otherwise it asks the thumbnail and embedding warmers to
stop and waits up to 10 seconds for them to leave, as for [garbage collection](#trash-and-garbage-collection). A timeout or
another Kenny process holding its shared database lease still makes the reset report Busy; retry after the work finishes and
stop other processes. Older Kenny versions and external tools do not take the lease and must also be stopped.
Changed or unsafe storage paths, links and unexpected entries are refused. File deletion and the database transaction
cannot be atomic: a failed reset may be incomplete and leaves a pending request. Do not add data until the problem is
fixed and the reset is successfully retried. A restart also retries a pending request before serving; if recovery fails,
Kenny refuses to start. A reset requested by an older version retains that version's narrower deletion scope. The
current version clears tag definitions with the rest of the database settings; the configured archive context seeds
the OmNom tag rules again when new work next needs it.

## Development loop

Decided by the owner on 2026-12-19: Kenny is built, run and tested locally on the workstation, with `tesseract` and `ocrmypdf` installed there; the Docker image is built locally only on request. GitHub Actions builds and tests it only for release pull requests into `main` and for published releases. The development PostgreSQL with `pgvector` runs in Docker from `deploy/dev/compose.yml`, pinned by version and digest. Commands and set-up: [development.md](development.md); rules and conventions: [AGENTS.md](../AGENTS.md).

## Deployment on the NAS

How to build, configure and operate it is in [deployment.md](deployment.md).

- **Delivery (decision 27):** GitHub Actions for CI, images in GitHub Container Registry, Doco-CD pulling and deploying the Compose project from the separate infrastructure repository. The image is built once per release, tested on Docker Engine 24.0.2 and published byte for byte as a single manifest, without attestations or `latest`; a version is never overwritten. A separate job proposes stable releases by exact digest in a review-only infrastructure PR after private-package verification, with monotonic version checks and retry-safe branch/PR reuse; see [deployment.md](deployment.md#production-promotion-setup).
- **Image:** multi-stage Dockerfile; runtime `mcr.microsoft.com/dotnet/aspnet:10.0-noble` (Ubuntu 24.04) with `ocrmypdf`, `tesseract-ocr-deu`, `tesseract-ocr-eng`, `ghostscript` and Poppler from apt (ocrmypdf 15.2 there, while the workstation has 17.x); built for `linux/amd64` (DS918+), for Docker Engine 24.0.2.
- **Compose project:** `/volume1/docker/kenny`. `postgres` (container `kenny-postgres`) runs the same pinned `pgvector/pgvector` image as development, on an internal network without a published port. `migrate` applies the EF Core migrations once, then `kenny` starts against the matching schema, published on `127.0.0.1:<port>` for the reverse proxy. Kenny joins the Paperless network (`paperless_default`; for testing, `paperless-dev_default` with its own token file) only with the optional override, when the import needs it. All host paths are absolute; secrets are files outside Git.
- **Backup:** the PostgreSQL database, job folders and archive blob root are one recovery set. Once archive filing is enabled, a nightly `pg_dump` (for example a DSM scheduled task running `docker exec kenny-postgres pg_dump -U kenny -Fc kenny > /volume1/backup/kenny/kenny-$(date +%F).dump`, kept for a few weeks) and the file backup need one matching point-in-time generation. The database dump holds job metadata and document text and metadata, so the target folder is private. Back up committed job folders and both archive blob namespaces; temporary write files are never authoritative. The backup folder is taken out of the Synology ACL and made private, as in OmNom's `dev-instance.md`. A [garbage collection](#trash-and-garbage-collection) between the nightly dump and the file backup leaves that backup set inconsistent: the dump still holds documents whose files the backup no longer has. Do not run one in that window. The local [recovery rehearsal](#local-recovery-rehearsal) demonstrates the restore shape without making any NAS claim.
- **Hostname:** `kenny.home.arpa` (decision 17) through an AdGuard DNS rewrite, a DSM reverse proxy entry and an mkcert certificate from the existing CA. DSM assigns new proxy entries to the default certificate, so pick the right one. Blazor Server needs WebSockets: add the WebSocket headers in the proxy entry (*Custom Header → Create → WebSocket*).
- **Clients:** every PC (and any phone used as the exception) must trust the mkcert root CA to open `https://kenny.home.arpa` without warnings, as for the other `home.arpa` services. A PWA would need the same; it is not planned for now.
- **Resources:** the DS918+ has a 4-core Celeron J3455 and 8 GB RAM. 300 dpi colour pages cost several seconds each for enhancement and `ocrmypdf`, which is why one job processes at a time. A memory limit on the container keeps Paperless safe.
- **Updates:** a new image tag is deployed by Compose; the `migrate` step applies its migrations before Kenny starts, and jobs in progress resume after the restart. A backup precedes every upgrade, since there are no down migrations. A new PostgreSQL major needs a dump and restore, not just a new image.

The commands follow the pattern of OmNom's docs: they print no secrets, store tokens with `read -rs`, and can be repeated safely.

## Related change in OmNom

None while Kenny uploads nothing (decision 24). With the upload, OmNom's `replan`/`start` would have had to skip documents with the marker `Quelle: Scan-App`; that change was never made.

## Open points

1. **Mistral OCR retention:** the owner checks with Mistral whether Zero Data Retention covers `/v1/ocr`. Until then the prototype compares both engines on test documents only.
2. **After the prototype:** keep `Compare`, or settle on one engine, based on the comparison figures.
3. **Development instance (Paperless 3.5.1, API version 10):** what the upload found there is in [paperless-import-notes.md](paperless-import-notes.md).
4. **First accounts:** on the NAS, use the [production administrator command](deployment.md#first-installation); the family members who scan get their accounts on *Settings → Accounts*. The group `kenny-users` and the permissions `view_user` and `view_group` of the Paperless user `kenny` are no longer needed and may be removed.

## Roadmap

The scan pipeline, rules, AI proposals and review are in place. The real HP scanner has been checked. PostgreSQL, accounts, archive filing, page identity, PDF intake, search, cited answers and maintenance sessions are implemented ([foundation handover](history/archive-foundation-handover.md)). The [product vision](vision.md) sets the direction; the [architecture review](paperless-architecture-review.md) records the archive decisions.

This separates shipped development work from future integration work. It is not a change to current behaviour. Confirm the relevant [open product choices](vision.md#10-product-choices-to-confirm-before-implementation) before changing existing decisions.

### 1. Capture a pile of mail and review it later

**Status:** core ingest loop implemented; session grouping and reversible page editing remain follow-up work.

Deliver in small steps, using the existing job runner and review rather than building a generic workflow engine up front.

1. **Protect captured work.** Decision 16 now limits expiry to abandoned empty jobs; see [Job lifecycle](#job-lifecycle).
2. **Scan continuously.** See [Continuous capture](#job-lifecycle) and the [scan controls](ui-plan.md#4-hands-free-scanning). Dedicated session grouping remains a follow-up.
3. **Resume and review.** Separate processing, review and recovery in the inbox. Add visible autosave, inline evidence, keyboard navigation, *Skip* and *Accept & next*. Verify that another browser can resume a draft and that a failed save cannot advance the queue. The inbox, autosave and the keyboard review queue are in place (see [Review screen](#review-screen)).
4. **Upload PDFs.** Implemented in I7: separate intake source, independent jobs and results, immutable originals, embedded-text reuse, OCR fallback, exact-duplicate flags and per-file failures. Jobs use the same processing queue and review inbox.

**Exit check:** capture several sets without waiting for AI, close the browser, then finish on another device. Check the [interaction budgets](vision.md#8-speed-and-friction-budgets). Continue improving page editing (rotate, delete, reorder, restore, rescan, append) and mixed-stack splitting beyond this first loop.

### 2. File independent archive documents

**Status:** implemented for acceptance, backfill, viewing and metadata correction.

Build on the [archive document model](#archive-document-model) and the [archive blob store](#archive-blob-storage). The archive context now lives in PostgreSQL (D6, decision 22), with one-time import, vocabulary settings and an atomic OmNom-compatible export. Reuse review components for viewing and editing.

File on acceptance and migrate already accepted jobs without losing their folders or creating duplicates on retry. Reuse the shared `Microsoft.Extensions.AI` chat task capability, separate OCR and the per-value/cost provenance now in place.

**Exit check:** a previously accepted scan and a newly uploaded PDF can both be opened and edited independently of their jobs. Editing metadata leaves original bytes unchanged.

### 3. Find and retrieve documents without AI

**Status:** indexed search, saved selections and export are implemented. AI-independent retrieval is the baseline for Ask Kenny.

Build on [classic archive search](#classic-archive-search) with saved searches, previews, download and export. Preserve research selections and context across devices.

**Exit check:** with AI offline, find a document by text and metadata, inspect the matching passage and export a selection. Measure indexed search against a representative synthetic archive.

### 4. Bring the Paperless archive home

**Status:** development support and synthetic/resumable import are implemented. The real export rehearsal and owner-operated NAS cutover remain open.

The administrator support page combines the P1 coverage check, an unsplit exporter projection, P2 mapping and the
resumable P3 filing run. The default remains exact mapping; an explicit AI-refresh mode reruns OCR and regenerates
the selected metadata before filing while retaining tags and custom fields. The integration has synthetic coverage
but still needs a real development-export rehearsal. Optional quality assessment remains separate.

**Exit check:** interrupt and repeat a development import, reconcile counts and file integrity, and account for unsupported data. Before production cutover, complete [NAS deployment](#deployment-on-the-nas), verify backup and restore of the database and files together, and obtain the owner's go-ahead. Do not retire Paperless until the migration is verified.

### 5. Ask questions of the archive

**Status:** hybrid retrieval and cited answers are implemented. Comparative verification against a real archive remains future work.

Add embeddings with `pgvector`, hybrid retrieval, scoped conversations, page citations, structured queries, deterministic calculations and document comparison. Let users move between filters and chat without losing their selection.

**Exit check:** answer a comparative question over a selected synthetic collection, reproduce the calculation from cited documents and identify missing evidence.

### 6. Improve the archive a little at a time

**Status:** ranked suggestions, resumable sessions and correction reuse are implemented.

Build optional maintenance sessions for duplicates, correspondent consolidation, metadata corrections and poor OCR. Preview bulk changes, preserve decisions and reuse accepted examples. Extend provider coverage to Lumo and local models as needed. Later sources (consume folder, mail, API) should reuse the ingest workflow.

**Exit check:** stop mid-session, resume without repeating accepted work and verify the scope of a proposed bulk correction. Check that background work does not starve capture or interactive search.
