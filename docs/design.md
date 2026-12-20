# Kenny: design

Status: draft for the owner's approval, 2026-12-19. Open points from the first draft answered the same day. No code yet.

Kenny is a web app that scans documents with AirScan (eSCL), enhances them, runs OCR, proposes metadata with Mistral, lets a person review the proposal and uploads the result to Paperless-ngx. Paperless stays a plain archive with no plugins, workflows or post-consumption hooks. The decisions and lessons carried over from OmNom Intelligence are in [scan-app-handover.md](scan-app-handover.md).

## Owner decisions (2026-12-19)

| # | Question | Decision |
| --- | --- | --- |
| 1 | Repository | `kenny` on Forgejo, `git.home.arpa/uwe/kenny` |
| 2 | Review screen | Every document is reviewed before upload |
| 3 | UI language | English only; more languages later (changed on 2026-12-19 from German and English) |
| 4 | Devices | PC first; a phone is the exception and gets a usable, simpler layout. No PWA for now (changed on 2026-12-19 from phone and PC as a PWA) |
| 5 | Access | Sign-in with the user's own Paperless credentials |
| 5 | Document owner | None: uploaded documents have no owner, so every Paperless user sees them |
| 6 | Paperless API user | A new dedicated user, `kenny` |
| 7 | AI passes | One pass with `reasoning_effort: "high"` and the complete OCR text |
| 8 | OCR | Mistral OCR by default (see the gate in [OCR](#ocr)) |
| 9 | Scanners | Generic eSCL, capabilities read at runtime. HP checked on 2026-12-19 (see [Scanners and capabilities](#scanners-and-capabilities)); no replacement chosen yet |
| 10 | Scan storage | Deleted as soon as Paperless confirms the upload |
| 11 | Presets | A4, 300 dpi, colour. Two modes: manual page by page (default) and duplex |
| 12 | Uploader | Recorded only in Kenny's job log, not in Paperless |
| 13 | Paperless full text | Chosen per job in the review: Mistral's text (the default when Mistral OCR ran) is written as the document's `content`, or Paperless keeps the Tesseract text layer. The PDF keeps Tesseract's text layer either way (changed on 2026-12-19 from Tesseract only, after Mistral read umlauts better) |
| 14 | Sign-in group | Only members of one Paperless group may sign in |
| 15 | Page by page | From the glass (platen) |
| 16 | Limits | 2 USD of estimated Mistral cost per day; unfinished jobs deleted after 14 days |
| 17 | Hostname | `kenny.home.arpa` |
| 18 | OCR in the prototype | Both engines on every job, to compare them, with test documents only while the owner checks retention for Mistral OCR |
| 19 | HP presets | The HP runs *Page by page* on the glass only; no feeder preset. Duplex waits for a duplex scanner |
| 20 | Live Mistral during development | Real Mistral requests during development, not only mocks, up to 5 USD per development day (`Mistral:DailyLimitUsd` in the development settings; production keeps decision 16). Still test documents only, until retention for OCR is confirmed |
| 21 | Name and look | The app is *Kenny* (capital K), after a friend's fluffy dog, with the tagline *Kenny – fetch that paper* His portrait is the logo. The UI uses Tailwind CSS with a palette that complements the portrait |
| 22 | Settings in the UI | Settings pages for general settings, scanners and presets, and the archive context. Changes are stored in Kenny's database and override the configuration files; every user who may sign in may change them. The archive context moves into the database and is exported to `context.json` after every change, for OmNom. The safety gates of decision 18 and all secrets stay in the files |
| 23 | Database (2026-12-20) | PostgreSQL with `pgvector` is Kenny's only database, following decision A2 of [paperless-architecture-review.md](paperless-architecture-review.md); the two SQLite files are gone. One context (`KennyDb`), one schema, one migration history; names in `snake_case`. The schema changes only through EF Core migrations, applied at start, so no data is dropped on a schema change. Existing SQLite data is not carried over |

## Architecture

```mermaid
flowchart LR
    U["Browser<br/>(PC; phone as exception)"] <-->|"Blazor Server<br/>SignalR over HTTPS"| W["kenny container"]
    W -->|"eSCL over HTTP"| S["Scanner<br/>(HP 3102fdw, …)"]
    W -->|"OCR (default)"| MO["Mistral OCR<br/>/v1/ocr"]
    W -->|"Metadata"| MC["Mistral chat completions"]
    W -->|"REST API<br/>http://webserver:8000"| P["Paperless-ngx"]
    W --- V[("Volume: jobs,<br/>data protection keys")]
    W <-->|"Npgsql"| DB[("PostgreSQL + pgvector<br/>jobs, costs, settings")]
    C["context.json<br/>(private, read-only mount)"] --> W
```

One ASP.NET Core process in one Docker container on the NAS:

- **Blazor Web App** with interactive server rendering. The UI is a view onto jobs and never runs them itself.
- **Job runner:** a hosted background service that runs each job through its states. A closed browser tab, a sleeping PC or a phone that locks its screen drops the SignalR circuit, so all work runs on the server and the UI reconnects to the job's current state. One job runs its CPU-heavy steps (enhancement, local OCR) at a time; others wait in a queue. Each scanner runs one scan at a time.
- **Job store:** PostgreSQL (its own container) for job state and metadata, the spending ledger and the settings changed in the UI, in one EF Core context `KennyDb` (`src/Kenny.Core/Data`), plus one private folder per job on the Docker volume for page images, the PDF, the OCR text and the AI result. Before anything reads the database, Kenny waits up to 30 seconds for it, applies the migrations in `Data/Migrations` and refuses to start, with a log message that says why, when the settings are incomplete, the password file is missing, the server does not answer or refuses, or a migration fails. A change to a job locks its row from read to save (`SELECT … FOR UPDATE`), so concurrent changes to one job (the scan loop, a cancel, processing) never overwrite each other.

### Technology

| Concern | Choice | Reason |
| --- | --- | --- |
| Runtime | .NET 10 (LTS), ASP.NET Core, Blazor Web App (interactive server) | The owner's expertise. Server rendering keeps API keys and document data off the device |
| Language | English UI text, no localisation layer yet | Decision 3. Metadata written to Paperless (titles, summaries, types, tags) stays German, because the archive and OmNom's rules are German |
| Image processing | Magick.NET | Deskew, trim, level and blank detection in one managed package; OpenCvSharp brings heavier native dependencies for no gain here |
| Local OCR and PDF | `ocrmypdf` with Tesseract (`deu`, `eng`) as command-line tools in the image | Produces PDF/A with a text layer; also the OCR fallback |
| HTTP | `HttpClient` via `IHttpClientFactory`, typed clients for eSCL, Mistral and Paperless | Testable against fakes |
| Styling | Tailwind CSS v4 through its standalone CLI, run by MSBuild before each build | Decision 21. No Node in the build: the CLI is one binary, pinned by version and SHA-256 |
| Persistence | PostgreSQL 19 with `pgvector` through EF Core and Npgsql, `snake_case` names (`EFCore.NamingConventions`), EF Core migrations | Decision 23 (A2): one store for records now, full text and vectors later; times as `timestamptz` in UTC, settings as `jsonb`, enums as text |
| Tests | xUnit v3, WireMock.Net for Mistral and Paperless, an in-process fake eSCL scanner, bUnit for components | See [Tests](#tests) |

### Repository layout (planned)

```
kenny.sln
src/Kenny.Web/            Blazor UI, sign-in, endpoints, hosting
src/Kenny.Core/           Jobs and the job runner; Escl/, Imaging/, Ocr/, Ai/, Rules/, Paperless/, Access/
tests/Kenny.Tests/        Unit and integration tests, OmNom parity fixtures
tools/Kenny.FakeScanner/  Simulated eSCL scanner, usable in tests and as a standalone dev server
examples/context.example.json   Synthetic domain context in OmNom's format
docs/context.example.json       The handover's synthetic context, the format reference
deploy/docker-compose.yml       Compose template for the NAS (Kenny and PostgreSQL)
deploy/dev/compose.yml          PostgreSQL for development; the tests run the same image
deploy/smoke-test.sh            Checks the OCR tools inside the image
Dockerfile
```

## Job lifecycle

```mermaid
stateDiagram-v2
    [*] --> Scanning
    Scanning --> Scanning: next page (manual mode)
    Scanning --> Processing: done
    Scanning --> Cancelled
    Processing --> Review: enhance, OCR, AI done
    Processing --> Failed
    Review --> Processing: pages changed / re-analyse
    Review --> Uploading: user approves
    Review --> Cancelled: user discards
    Uploading --> Finishing: Paperless task SUCCESS
    Uploading --> Failed
    Finishing --> Done: metadata, marker, note verified
    Finishing --> Failed
    Failed --> Uploading: retry
    Failed --> Cancelled: discard
    Done --> [*]
```

Every step records its result before the next one starts, so a container restart resumes a job where it stopped.

**Implemented so far: scanning.** A job's row (table `jobs`) holds its ID, user, scanner, preset, mode, state, page count, whether a scan is running, and why the last scan ended early. The page images live in the job folder as `page-001.jpg`, … (mode 700, written by temporary file and rename); the files are the record of which pages exist. A scan runs in the background on the server, so a closed tab does not stop it; the job page follows it live. If Kenny restarts during a scan, the job stays open with the pages received so far and the note *interrupted*. *Done* moves the job to `Processing`.

**Implemented so far: processing.** One job at a time runs enhancement, `ocrmypdf`, Mistral OCR and the AI step; the job page shows the step. Each step writes its result to the job folder (`enhanced/page-001.jpg`, `pages.json`, `document.pdf`, `ocr-tesseract.txt`, `ocr-mistral.txt`, `ai-reply.json`) and is skipped when it exists, so a restart resumes processing. A job then waits in `Review` (see [Review screen](#review-screen)). The checks run again each time the page loads, so a corrected `context.json` applies at once. A failure (`ocrmypdf` missing or failing, a page format Kenny cannot read) puts the job in `Failed` with *Process again* and *Discard*. Open jobs untouched for `Jobs:RetentionDays` are discarded (checked at start and every 6 hours). The schema changes only through EF Core migrations (decision 23). `Done` deletes the job folder and keeps only a metadata row (job ID, user, page count, Paperless document ID, token counts, estimated cost, timings), with no document content.

## Scanning (eSCL)

### Scanners and capabilities

Scanners are configured by address (`http://<ip>` plus the eSCL root, normally `/eSCL`). On start and on demand Kenny reads `GET /eSCL/ScannerCapabilities` and caches it: input sources (platen, ADF simplex, ADF duplex), colour modes, resolutions, document formats, maximum scan area. A preset that a scanner cannot do is shown as unavailable with the reason. mDNS discovery (`_uscan._tcp`) is optional and off by default, because it needs host networking on Synology Docker.

To confirm the HP and a candidate replacement (run on any machine in the home network; prints the capability document, no secrets):

```bash
curl -s http://<scanner-ip>/eSCL/ScannerCapabilities | xmllint --format - | grep -E 'Platen|Adf|Duplex|ColorMode>|XResolution|DocumentFormatExt'
```

**Checked devices.** HP LaserJet Pro MFP 3102fdw at `192.168.178.152` (mDNS `HP6C0B5EE993F2.local`, eSCL also on port 8080), checked on 2026-12-19: eSCL 2.63; glass 75–1200 dpi, feeder 75–300 dpi, one-sided only (50 sheets, no duplex capabilities and no duplex option); black and white, grey and colour; JPEG and PDF. Kenny shows *Page by page* as available and *Duplex* as unavailable there. A manual test scan on 2026-12-19 (glass, A4, 300 dpi, colour, JPEG) followed the flow below: `POST ScanJobs` answered `201` in 1.4 s with an absolute `Location`; the first `NextDocument` returned the page after 5.7 s (2480 × 3508 px, 300 dpi, sRGB, 0.48 MB), the second `404`. Right after the job the scanner still reported `Processing`, then `Idle`, so the next page-by-page scan waits for `Idle`. Through Kenny itself (2026-12-19, glass, page by page) the first page took 7.1 s from the click to the stored file; a second job started at once waited for `Idle` and took 5.9 s; both pages were identical in format to the manual scan. Tesseract read the test page with a mean word confidence of 88; `ocrmypdf` took 2.2 s on the workstation, so expect several times that on the NAS. The answer, with serial number, UUID and URIs removed, is a test fixture. The HP should keep its address through a DHCP reservation. The workstation and the NAS are both in `192.168.178.0/24`, so the container reaches the HP over the Docker bridge without host networking.

Some devices serve eSCL only over HTTPS with a self-signed certificate. Kenny does not turn off certificate validation: a scanner on HTTPS gets its certificate fingerprint pinned in the configuration.

### Presets

The defaults follow decision 11 and live in the configuration, so they can change without a release:

| Preset | Size | Resolution | Colour | Source | Blank-page removal |
| --- | --- | --- | --- | --- | --- |
| Page by page (default) | A4 | 300 dpi | RGB24 | Platen (glass) | Off |
| Duplex | A4 | 300 dpi | RGB24 | ADF duplex | On (empty back sides) |

**Page by page:** each page is its own scan job. After each page the user chooses *Next page*, *Rescan page* (repeat the last page) or *Done*. This also works for stapled or fragile originals. A scanner without a glass (such as a pure sheet-fed replacement) offers this preset as unavailable. **Duplex:** one job that feeds every sheet in the ADF and reads both sides.

### Scan flow

1. `GET /eSCL/ScannerStatus`. Refuse to start when the scanner is not `Idle`, or for duplex when `AdfState` is `ScannerAdfEmpty`, `ScannerAdfJam` or `ScannerAdfDoorOpen`, with a clear message.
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

Two products come out of OCR: the **PDF with a text layer** that goes to Paperless, and the **OCR text** that the AI reads and that the evidence checks compare against.

- **PDF:** the enhanced pages (blank ones left out) become a PDF with Magick.NET, then always `ocrmypdf` with Tesseract (`-l deu+eng --rotate-pages --output-type pdfa --optimize 1 --sidecar …`), locally and free, at most 10 minutes. Mistral OCR returns text without word positions, so it cannot place a text layer.
- **OCR text, default (decision 8):** Mistral OCR (`POST https://api.mistral.ai/v1/ocr`, model `mistral-ocr-latest`, the PDF from `ocrmypdf` as a base64 data URI, so pages are already upright). The pages' Markdown, joined in page order, is the text. Rate limits (`429`), server errors and timeouts are retried: 3 attempts, waits of 2 s doubling plus jitter, or the `Retry-After` header up to 30 s, and 3 minutes per attempt. The key is read from `Mistral:KeyFile` at each use and never logged.
- **OCR text, fallback:** Tesseract's text from the same `ocrmypdf` run (the sidecar file).

**Prototype: both engines (decision 18).** With `Ocr:Engine` set to `Compare`, every job runs Tesseract and Mistral OCR on the same enhanced PDF. The AI reads the Mistral text, and the review shows both texts so the owner can judge what Mistral OCR adds (see [Review screen](#review-screen)). Per job, Kenny logs counts only for each engine: pages, characters, duration, cost, and how many of the AI's quotations are found in that engine's text, by grade. The comparison is a page of these figures over all prototype jobs, without any text.

**Retention gate.** The owner's organisation has Zero Data Retention confirmed for stateless chat completions only. The OCR endpoint is a different service and is not covered until Mistral confirms it; the owner is checking this during development. Until then:

- Only test documents are scanned. `Compare` without the confirmation requires `Ocr:TestDocumentsOnly=true`. Kenny showed a banner *Prototype – scan test documents only* until 2026-12-19; the owner removed it, because the owner is the only one scanning and scans test documents anyway.
- In that state Kenny uploads only to the development Paperless: it refuses to start when `Paperless:Url` is not on the list `Paperless:TestTargets`.
- `Mistral` alone, and `Compare` against production, need `Ocr:MistralRetentionConfirmed=true`. If Mistral does not confirm retention, Kenny falls back to `Tesseract`.

The owner allowed live Mistral OCR during development on 2026-12-19 (decision 20), on test documents only and within 5 USD per development day.

If Mistral OCR fails (HTTP error after retries, empty text), the job continues with Tesseract's text and the review shows which engine fed the AI. OCR pages and cost per job are logged; content never is.

## AI metadata

### Request

One request per document (decision 7), following OmNom's settings:

- `POST https://api.mistral.ai/v1/chat/completions`, model `mistral-large-4-0`, `temperature: 0`, `response_format: {"type": "json_object"}`, `reasoning_effort: "high"`.
- `max_tokens` 32,768; one extra attempt with 65,536 when `finish_reason` is `length`, independent of the ordinary attempts. Timeout 900 s.
- **System message:** OmNom's first-pass prompt verbatim (see the handover), followed by the relevant parts of `context.json` as JSON (`kontext`, `partner`, `titel`, `typen`, `tags`, `felder`), then the single-pass additions below.
- **User message:** `{"OCR": "<complete text>"}`, up to 600,000 characters. There is no previous title for a new scan, so `Titel bisher` is left out.

Single-pass additions to the system prompt, adapted from OmNom's second-pass wording without the draft:

```text
Korrespondent ist immer die Gegenpartei, nie die eigene Seite. Bei selbst verfassten Schreiben ist es der Empfänger. Titel und Kurzfassung dürfen nur enthalten, was das OCR hergibt. Jedes Zitat muss wörtlich im OCR stehen.
Zusätzliche Pflichtschlüssel: "nicht_vorhanden":[] mit den Namen aus datum, korrespondent, typ, die das Dokument tatsächlich nicht hergibt, sowie "entscheidung":"".
entscheidung nur ausfüllen, wenn Datum, Korrespondent, Typ oder ein Betrag trotz vollständigem OCR mehrdeutig bleibt oder der Scan mehrere eigenständige Dokumente enthält und ein Mensch zwischen konkreten Möglichkeiten wählen muss. Dann als eine kurze Frage mit den Möglichkeiten formulieren, sonst leer lassen. Alle übrigen Bemerkungen, etwa zu fehlenden Angaben, Anlagen, Lesefehlern, Tags, Steuer oder Zahlungsstatus, gehören nur unter unsicher.
```

The prompts are kept in resource files under version control (`src/Kenny.Core/Ai/Prompts`: `first-pass.txt`, `single-pass.txt`) with a prompt version number (`MetadataPrompt.Version`), which is stored with each job. A parity group (`request`) captures the request OmNom's first pass would send for synthetic texts and checks that Kenny's prompt head, rules JSON and user message are identical, except for the empty `Titel bisher` that Kenny leaves out.

The AI reads Mistral's OCR text when there is one, otherwise Tesseract's. Before each request the daily limit is checked with an estimate (about three characters per token in, the whole token limit out); afterwards the request's real tokens go into the ledger at the chat prices. The validated reply is stored as `ai-reply.json` in the job folder; its content never reaches the log. A first live run on a synthetic page (2026-12-19) took 39 s with 1,023 prompt and 4,289 completion tokens, about 0.01 USD, and all five values were found in the text.

### Reply handling

- `message.content` may be a string or a list of `thinking` and `text` blocks: keep only `text`, never store or log reasoning. Strip a leading `<think>…</think>` and a surrounding ```` ```json ```` fence.
- Validate: a JSON object with all keys; `titel` and `kurz` non-empty strings; `tags` and `felder` arrays of objects; `entscheidung` a string. On a schema or JSON error, retry up to three times with `Korrigiere folgenden Formatfehler beim neuen Versuch: <error> . Halte das JSON-Schema exakt ein.` appended, waiting 5 × attempt seconds plus jitter.
- HTTP: stop at once on 401, 402, 403, 404 (key, billing, model) and show the user that the AI is unavailable; retry 408, 429, 500, 502, 503, 504. A persistent 429 fails the job's analysis step with *Try again later*.
- If analysis fails, the job still reaches the review screen with empty fields, so the user can file the document by hand. Kenny refuses to start when `context.json` is missing, unreadable, or lacks a key or has one of the wrong type (handover, "The context file"); the message names the path and the keys, never a value. If the file breaks while Kenny runs, the AI step is skipped and the review says so.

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

Tax and status tags (`Steuer JJJJ`, `Steuerrelevant`, `Bezahlt`, `ToDo`) are never proposed; the user can set them by hand in the review.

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

### Costs

Tokens and estimated cost are logged per job: chat at 0.70 USD per million input and 2.10 USD per million output tokens (OmNom's estimate), Mistral OCR per page at `Mistral:OcrPricePerPageUsd` (0.004 USD, Mistral's list price of 4 USD per 1000 pages in December 2026). Every paid request goes into a ledger in the job store (job ID, kind, time, pages or tokens, estimated cost; no content) and is checked before it is sent, with its estimate, against one limit:

- a **daily limit** for all paid requests, per local day (`Mistral:DailyLimitUsd`): 2 USD in production (decision 16), 5 USD on a development day (decision 20). Raising it is the owner's decision.

A request that does not fit is not sent: the job falls back to Tesseract (later also manual filing for the AI step), and the review says why. The home page shows today's estimate against the limit. The review shows the job's estimated cost. *Re-analyse* asks for confirmation, because it is paid again.

## Look and feel

Decision 21. Kenny's portrait (master: [assets/kenny-portrait.png](assets/kenny-portrait.png); web sizes in `src/Kenny.Web/wwwroot/img`) appears in the header, on the sign-in page, while a job is processed and when it is done, and as the favicon. The palette complements the cream and tan fur instead of copying it:

| Name | Role | Main tone |
| --- | --- | --- |
| lagoon | Primary actions, links, the circle behind the portrait | `#226d6c` (white text 6:1) |
| cream | Page background, borders, input fields | `#fbf6ef` |
| ink | Text; `ink-500` for secondary text; `ink-950` for the header, with white text | `#1e2a36`, header `#111820` |
| coral | Small, playful highlights (*Ready for review*, new correspondent, the user's initial) | `#a3432c` on `#fde6de` |
| sage, honey, brick | Success, warning, problem | `#276b43`, `#7a4b00`, `#b42318` on light tints |

Text pairs meet WCAG AA (4.5:1). Each screen has one primary (lagoon) button; destructive buttons are quiet until confirmed. The job page shows the job's progress as steps: Scan, Process, Review, Upload, Done. The theme and the shared component classes (`btn`, `card`, `input`, `alert`, `badge`) are in `src/Kenny.Web/Styles/app.css`; badges keep explicit CSS classes because their names are built at runtime (`status-…`, `grade-…`, `match-…`, `job-…`), which Tailwind's scanner cannot see. The plan for making the UI friendlier is in [ui-plan.md](ui-plan.md).

## Review screen

Decision 2: every document stops here. Designed for a PC screen: pages and fields side by side, keyboard-friendly (tab order, Enter to confirm). On a narrow screen the sections stack, so a phone can still finish a review.

- **Pages:** thumbnails and a PDF preview. Rotate, delete, reorder, restore a removed blank page, switch enhancement off for a page, rescan or append pages. Changing pages repeats OCR and, after confirmation, the analysis.
- **Fields:** title (counter against 128 characters), date, correspondent, document type, tags, custom fields, summary (becomes the note). Each AI value shows its quotation and grade. Values the checks held back are not filled in; they are listed below the field with their reason and can be taken over with one tap, because the person reviewing is the evidence.
- **Correspondent:** a picker of existing Paperless correspondents. The `match_partners` result is shown as *existing*, *new* (to be created) or *unclear* (several candidates, the user must choose).
- **Warnings at the top:** `entscheidung` as a question, a title flagged as unreadable or unknown, a possible document number in the title, values over 128 characters, analysis or Mistral OCR unavailable.
- **OCR comparison (prototype):** both OCR texts side by side per page, with differences highlighted, and for each AI value whether its quotation is found in the Tesseract text, the Mistral text or both. *Analyse with Tesseract text* repeats the AI step on the other text for comparison; it is paid, so it asks first.
- **Actions:** *Upload*, *Re-analyse*, *Discard* (with confirmation). A job can be left in review and picked up later from the job list, on any device, by any signed-in user.

**Implemented so far: fields and upload.** The review screen edits title (with the counter), date, correspondent (with the existing Paperless correspondents to pick from and the `match_partners` verdict *existing*, *new* or *unclear*), document type, tags (the vocabulary of `context.json` and Paperless's tags to pick from), one input per custom field of `context.json`, the summary and the full-text choice (decision 13). Every change is saved at once to `review.json` in the job folder, the draft, so a job can be left and picked up on any device. The first open fills the draft from the AI proposal: the values the checks accepted, the title without a trailing correspondent (`without_party`), and Mistral's text for Paperless when there is one. Values the checks held back are listed with quotation and reason and taken over with *Use*. Problems that stop the upload are listed above the buttons: an empty or overlong title, an invalid date, an unclear correspondent, a value that does not fit its field type (an amount without currency, a date that is not `YYYY-MM-DD`), a custom field or the marker missing in Paperless. When Paperless cannot be reached, the screen says so and still allows editing; the upload checks everything again. *Analyse again* (paid, confirmed) runs the AI step again on the stored OCR text and starts a new draft. Page editing (rotate, delete, reorder, restore, rescan, append) and the OCR comparison come in a later branch.

**Implemented so far: layout.** On a PC (from 1024 px wide) the review has two columns. The document is on the left and stays in view while the page scrolls (sticky). It has tabs: *Pages* (one large page, previous and next, arrow keys, a thumbnail strip, *Fit width* or a click on the page to read small print, and the page's notes such as blank or straightened), *Mistral text* and *Tesseract text* (each with its figures and a note on which text the AI read), and *AI checks* (the AI's title and summary, every value with quotation and grade, missing values, the AI's doubts, tokens and the job's estimated cost). A tab whose content is missing, such as Mistral's text after a Tesseract-only run, is left out. The form is on the right, with only what the upload needs, and its buttons stay at the bottom of the window. Its labels sit beside the fields when the form is wide enough and above them otherwise (a container query). On a narrow screen the form comes first and the document follows. One screen rather than two, because the review is checking values against the paper: splitting it would separate the two again.

## Upload to Paperless

### Access

Kenny uses its own Paperless user `kenny` (decision 6), neither superuser nor staff, with the permissions: documents view, add and change; correspondents, document types, tags and custom fields view and add; notes as in OmNom; users and groups view only, for the sign-in group check (see [Sign-in and access](#sign-in-and-access)). It needs no permissions on existing documents. Its API token is a file on the NAS with private permissions, mounted into the container; never in Git or the image.

Inside the Docker network Kenny reaches `http://webserver:8000` with `Host: localhost`, which Paperless accepts even when `PAPERLESS_URL` limits host names.

### Steps

1. **Duplicate check.** Compute the PDF's MD5 checksum (Paperless stores MD5) and look for an existing document with `GET /api/documents/?checksum__iexact=<md5>`. If one exists, the job links to it and goes to step 4 instead of uploading again.
2. **Labels.** Create missing correspondents, types and tags just before the upload, by name after `match_partners`, with `matching_algorithm: 0` and `owner: null`. Custom fields are never created by Kenny; a missing field definition is a configuration error shown in the review.
3. **Upload.** `POST /api/documents/post_document/` with the file and every field `post_document` accepts in v3.5.1 (title, created, correspondent, document_type, tags and possibly custom fields; to be confirmed in the v3.5.1 source). The response is a task UUID, stored at once. Then poll `GET /api/tasks/?task_id=<uuid>` until `SUCCESS` (gives the document ID) or `FAILURE`.
4. **Finish** with one `PATCH /api/documents/<id>/`, sending the complete lists (a `PATCH` with `tags` or `custom_fields` replaces the whole list):
   - `owner: null` (decision 5). The upload makes `kenny` the owner, so this needs no extra permission; to be confirmed on the development instance.
   - custom fields that `post_document` did not take, plus the marker `Quelle` = `Scan-App`, so that OmNom's `replan`/`start` does not count the document as new.
   - Then `POST /api/documents/<id>/notes/` with `KI · <summary>`, if no `KI ·` note exists yet.
5. **Verify.** Read the document again and compare every written value. On a match the job is `Done` and its folder is deleted (decision 10).

Each step checks before it acts (existing label, existing note, value already set), so a retry after any failure repeats nothing twice.

**As implemented.** Every step records its result in the job (task UUID, document ID, step) before the next starts, so a restart resumes an upload where it stopped. Step 3 sends title, `created` (`YYYY-MM-DD`), correspondent, document type and tags with the file, then polls `GET /api/tasks/?task_id=…` every 2 s; it reads both task formats, version 10's (lower-case status, `result_data.document_id`, `related_document_ids`) and the older one (upper case, `related_document`), so a Paperless update does not leave a job waiting. Step 4 sends one `PATCH` with complete values: title, `created`, correspondent and type (only when the draft has one: an empty value leaves whatever Paperless assigned on its own), the tags as the union of the document's tags and Kenny's (Paperless's own matching may add tags), the custom fields as the document's other fields plus Kenny's values and the marker, `owner: null` while the document has an owner, and with *Mistral* chosen, `content` set to Mistral's text. The same `PATCH` finishes a document Paperless already had (step 1 or a refused duplicate), so its values become the reviewed ones. Step 5 compares title, `created`, correspondent, type, that Kenny's tags are present, the owner, every custom field Kenny wrote, the note and the content. Requests send the token as `Authorization: Token …`, `Accept: application/json; version=10` as OmNom does, and `Host` from `Paperless:HostHeader` when it is set (leave it empty for an HTTPS address such as the development instance's). Reads and the `PATCH` are retried six times over about a minute on 5xx and timeouts; requests that create something (labels, the upload, the note) are sent once, because a lost answer is resolved by the next check instead.

### Failures

| Failure | Behaviour |
| --- | --- |
| Paperless unreachable, 5xx, timeout | Retry with backoff for a few minutes, then `Failed` with *Retry* |
| Task `FAILURE` as a duplicate | Find the existing document (step 1) and finish it, telling the user it already existed |
| Task `FAILURE` for another reason (file rejected, consumer error) | `Failed` with Paperless's message; the job folder is kept, so the user can change pages and retry or discard |
| Task stays pending over 10 minutes | `Failed` with *Paperless is still processing*; a retry first asks the task again, it never uploads twice |
| 401/403 | `Failed`, admin message: token or permissions of `kenny` |
| Mismatch after finishing | `Failed` with the differing field names; the document stays in Paperless and the retry repeats step 4 |
| Custom field or marker missing in Paperless | `Failed` before anything is created or uploaded, naming the field; an administrator adds it |

*Retry* continues where the job stopped: it asks for a known task again (the 10-minute wait starts over) and finishes a known document. As long as nothing reached Paperless (no task, no document), *Back to the review* returns the job to the review to change values first. The job row keeps only IDs, the step, the problem and field names; titles, values and summaries stay in the job folder.

Jobs left in `Failed` or `Review` are deleted after 14 days (decision 16, configurable), with a notice on the job list beforehand.

## Sign-in and access

Decision 5: users sign in with their Paperless username and password.

- Kenny checks the credentials with one `GET /api/profile/` using HTTP Basic authentication against Paperless. This has no side effects (`POST /api/token/` would create a token for the user). The development instance answers wrong credentials with 401 (checked 2026-12-19); Kenny treats 401 and 403 as a wrong password. Usernames are compared case-sensitively, as Paperless does. The password is never stored or logged and is not written back into the page after a failed attempt; Kenny keeps only the username, user ID and display name (first and last name from the profile, else the username) in an encrypted authentication cookie (ASP.NET Core data protection, keys in `SignIn:KeyFolder` on the volume, mode 700).
- Only members of the configured Paperless group (default `kenny-users`) may sign in (decision 14), with no exception for superusers. A user's own profile does not list their groups (checked on the development instance, 2026-12-19), so Kenny looks them up with its own token: `GET /api/users/?username__iexact=…` (the exact username, its `groups` and `is_active`) and `GET /api/groups/?name__iexact=…`. This needs `view_user` and `view_group` for the user `kenny`. Others are refused with a clear message; a missing group refuses everyone; a token without these permissions is reported as such. Changes to the group take effect at the next sign-in. The sign-in requests are sent once, without retries, because a person is waiting.
- Sign-in attempts are rate-limited in memory: after 5 failed attempts for a username (case ignored) or 20 from one client address within 15 minutes, further attempts are refused without asking Paperless until the oldest failure is 15 minutes old. A successful sign-in clears the username's count. A restart forgets the counts.
- The session lasts `SignIn:SessionDays` (30) days after the last visit on a device (sliding expiration) and ends with *Sign out*, a form post with antiforgery token. The cookie `kenny.session` is HttpOnly, SameSite=Lax and Secure behind the HTTPS proxy.
- Every page, the job endpoints and the page images and PDF need a signed-in user (a fallback authorization policy); only `/sign-in`, `/healthz`, static assets and the error pages are open. A job records the signed-in username. After sign-in Kenny returns to the page asked for, and only to an address on Kenny itself.
- All Paperless writes use the `kenny` service token, never the user's credentials. The signed-in user is recorded in Kenny's job log only, not in Paperless (decision 12).
- Paperless accounts with two-factor authentication: Basic authentication against the API may bypass or fail on it; to be checked on the development instance.

## Settings

Decision 22. The settings pages (*Settings* in the header) change settings while Kenny runs; changes apply at once, for every user, without a restart.

- **Storage.** The table `settings` in Kenny's PostgreSQL database: one row per section (`general` so far), the value as `jsonb`, with who changed it last and when. New settings go into the JSON of a section.
- **Precedence.** A value saved on a settings page overrides `appsettings*.json` and environment variables. A value equal to the file's default is stored as unset, so a later change to the files still applies; each field shows whether it is at its default and offers *Use the default*.
- **Live.** Each save signals the options to rebuild (`IOptionsMonitor`); the sign-in cookie's lifetime follows too. Code that reads an editable setting uses `IOptionsMonitor`, never a snapshot taken at start.
- **Checks.** A change is saved only when every field is valid and the whole configuration with it passes the start-up validation, so a saved setting never keeps Kenny from starting. A new sign-in group must exist in Paperless and include the person saving it, so nobody locks themselves out.
- **Not editable.** The safety gates of decision 18 (`Ocr:*`, `Paperless:TestTargets`), addresses, file paths and secrets stay in the files.
- **Log.** The section and the user name, never the values.

**Implemented so far: general settings.** Date and time format (with a live example), the daily Mistral limit (0 to 1,000 USD), how long unfinished jobs are kept (1 to 365 days), how long a session lasts (1 to 365 days) and the sign-in group. Scanners and presets, and the archive context (imported once from `context.json`, then exported to it after every change), follow in their own branches.

To undo every change made in the UI, delete the rows: `delete from settings;` in `psql` (development: `docker compose -f deploy/dev/compose.yml exec postgres psql -U kenny`), then restart Kenny; the files apply again.

## Configuration

`appsettings.json` with defaults, overridden by environment variables; secrets only as files.

| Setting | Example | Notes |
| --- | --- | --- |
| `Paperless:Url` / `Paperless:HostHeader` | `http://webserver:8000` / `localhost` | `Host` is sent only when set; leave it empty for an HTTPS address. Development: `~/.config/kenny/paperless_token` as `TokenFile` |
| `Paperless:TokenFile` | `/run/secrets/paperless_token` | Private file on the NAS |
| `Paperless:SignInGroup` | `kenny-users` | Required; sign-in is refused when unset. Editable on the settings page, which accepts only an existing group that includes the person saving it |
| `SignIn:KeyFolder` | `/data/keys` | Data protection keys for the sign-in cookie, on the volume so sessions survive a new container (development: `data/keys`) |
| `SignIn:SessionDays` | `30` | Sliding: counted from the last visit; 1 to 365. Editable on the settings page |
| `Display:DateFormat` | `dd.MM.yyyy` | How the UI shows dates (26.12.2026), a .NET custom format that must show day, month and year. Values written to Paperless stay `YYYY-MM-DD`. Editable on the settings page, as is the time format |
| `Display:TimeFormat` | `HH:mm` | How the UI shows a time after the date |
| `Database:Host` / `Database:Port` | `kenny-postgres` / `5432` | The PostgreSQL server (decision 23). On the NAS the container name, because Kenny is also on the Paperless network. Development: `localhost` / `5433`, the container from `deploy/dev/compose.yml`. Not editable on the settings page |
| `Database:Name` / `Database:User` | `kenny` / `kenny` | |
| `Database:PasswordFile` | `/run/secrets/postgres_password` | Private file (mode 600) holding only the password; never in a setting, a log or an exception message. Development: `~/.config/kenny/postgres_password` |
| `Mistral:KeyFile` | `/run/secrets/mistral_key` | A leading `~/` means the home folder (development: `~/.config/kenny/mistral_key`) |
| `Mistral:Model` | `mistral-large-4-0` | |
| `Mistral:DailyLimitUsd` | `2` (development: `5`) | All paid requests, per local day (decisions 16 and 20); 0 to 1,000. Editable on the settings page |
| `Mistral:OcrPricePerPageUsd` | `0.004` | |
| `Mistral:Url` | `https://api.mistral.ai/` | Changed only for tests |
| `Enhancement:BlankDarkShare` | `0.005` | Below this share of dark pixels a page is blank |
| `Ocr:Engine` | `Tesseract` \| `Mistral` \| `Compare` | `Compare` (prototype default) needs `Ocr:TestDocumentsOnly=true` or `Ocr:MistralRetentionConfirmed=true`; `Mistral` needs the confirmation |
| `Ocr:TestDocumentsOnly` | `true` | Uploads only to `Paperless:TestTargets` |
| `Paperless:TestTargets` | `["http://paperless-dev-webserver-1:8000"]` | Development Paperless addresses. Use the container name, not the service name `webserver`, because both Compose projects call their service `webserver` and only the container names differ (to be checked with `docker ps` on the NAS) |
| `Context:File` | `/config/context.json` | OmNom's `context.json`, read-only mount, reread when it changes, checked at start. The handover calls the setting `Context__Path`; Kenny keeps all settings under `Kenny`, so it is `Kenny__Context__File`. Development: the synthetic `examples/context.example.json`, unless the Git-ignored `src/Kenny.Web/appsettings.Local.json` names another file (for now a copy of the development context in `~/.config/kenny/`). A leading `~/` is the home folder |
| `Mistral:ChatInputPricePerMillionUsd` / `Mistral:ChatOutputPricePerMillionUsd` | `0.70` / `2.10` | OmNom's estimate |
| `Scanners` | list of `{ name, url, certificateSha256? }` | |
| `Presets` | list as in [Presets](#presets) | |
| `Jobs:Folder` / `Jobs:RetentionDays` | `/data/jobs` / `14` | Relative paths (development: `data/…`) are relative to `src/Kenny.Web`. Retention: 1 to 365 days, editable on the settings page |
| `Marker:Field` / `Marker:Value` | `Quelle` / `Scan-App` | |

The owner's real `context.json` stays on the NAS and is never in Git, the image or the conversation; Kenny and OmNom read the same file, and there is no second copy (handover, "The context file"). Production mounts `/var/services/homes/admin-user/omnom-v5/context.json`, development on the NAS `…/omnom-dev/context.json`, read-only at `/config/context.json`; only `admin-user` can read it, so the container runs with that user's UID and GID. On the workstation, for now, the development context is a snapshot copied from the NAS over SSH to `~/.config/kenny/context.json` (mode 600), a deliberate, temporary exception to "no second copy": the NAS offers no SFTP for an `sshfs` mount yet, and a shared folder replaces the copy later. The copy is named in `appsettings.Local.json`, which only the Development environment reads, after `appsettings.Development.json`, so environment variables and the command line still win. The repository holds two synthetic examples: `docs/context.example.json` from the handover (the format reference) and `examples/context.example.json` (development and tests, with Kenny's optional keys). Both are checked by tests. OmNom's `tools/tag_list.py` writes the vocabulary as a readable `tags.md`.

**Context check.** Every key from the handover's table must exist, with its type: `eigene_namen` a list of strings; the three rule texts strings; `personen`, `tagregeln` and `zusatzfelder` objects of strings; `haushalte` and `korrespondenten.bankhinweise` objects of string lists; `immobilien` and `fahrzeuge` objects of objects; `korrespondenten.regel` a string. Two keys are looser than the handover's table, because the owner's file differs from it and OmNom accepts both: `zielbetrieb.titel` may be a string or an object (the owner's has schema, example, rule and approval), which goes to the model unchanged as in OmNom; `gemeinschaften` must be an object, with any values (a description in the handover, a member list in OmNom's tests, an object in the owner's file), because OmNom reads only the names.

## Privacy and logging

- Document images, OCR text, AI replies, the review draft (`review.json`: titles, values, summaries) exist only in the job folder (mode 700) and in the review UI for signed-in users. They are deleted when the job is done or expires.
- Logs contain job IDs, user names, page counts, durations, HTTP status codes, token counts and estimated costs, never content, quotations, reasoning or secrets.
- Mistral receives the OCR text (chat) and, with `Mistral` or `Compare`, the enhanced PDF (OCR). Before retention for OCR is confirmed, only test documents are scanned. Paperless receives the final PDF and metadata, and with *Mistral* chosen as full text, Mistral's OCR text. Nothing else leaves the NAS.
- Kenny is reachable only in the home network through the DSM reverse proxy with HTTPS; it is never exposed publicly.

## Tests

Development runs against fakes first, then the development Paperless, and production only with the owner's go-ahead. No paid Mistral requests without the owner's go-ahead.

- **Database:** tests that need the database run against a real PostgreSQL: one container per test run through Testcontainers (an xUnit assembly fixture), with the image pinned in `deploy/dev/compose.yml`, so tests and development run the same server. The migrations are applied once to a template database, and each harness or test gets its own copy (`CREATE DATABASE … TEMPLATE`), dropped afterwards. Without Docker these tests skip with a clear message. Covered beyond the existing tests: the migrations apply to an empty database, the model has no change missing from the migrations, times round-trip in UTC for jobs, costs and settings, concurrent changes to one job are not lost, Kenny does not start with incomplete settings, without the password file, when the server does not answer (a Unix socket path, no network) or when it refuses the password, and the NAS template pins the same image as development.

- **Fake eSCL scanner** (`tools/Kenny.FakeScanner`): an ASP.NET Core app that serves capabilities, status, jobs and synthetic A4 pages with a little German text (Magick.NET), and simulates an empty feeder (`PagesInFeeder=0`), a paper jam after page N (`JamAfterPage`), a busy scanner (`Busy`), cancellation, slow pages (`PageDelayMs`) and the HP's short `Processing` after a job (`SettleMs`). PDF-only devices are still to come. Used in-process by tests and standalone for UI work.
- **Mistral** mocked with WireMock.Net: string vs block content, `<think>` and fences, invalid JSON, missing keys, `finish_reason: length`, 401/402/429/5xx.
- **Paperless** as an in-process fake with state (`tests/Kenny.Tests/Paperless/FakePaperless.cs`): labels, custom fields, documents, tasks and notes. The upload checks before it acts and verifies what Paperless stored, which needs a Paperless that remembers, so request/answer pairs (WireMock) are not enough here. Covered: a full upload (labels created without matching and owner, `post_document` once, `PATCH` with owner, fields, marker and Paperless's own tag kept, note, verification, scan deleted), an existing correspondent in another spelling, Mistral's text as content, a PDF already in Paperless, a refused duplicate, a failed consumption with *Back to the review*, a wrong token, a missing marker field, a task still pending with a retry that does not upload twice, a difference after finishing with a retry that adds no second note, and a restart during finishing. The draft: values from the proposal, the title without correspondent, every custom field, the full-text default, and every validation rule.
- **Sign-in** against the same fake Paperless, with users, groups and Basic authentication (`tests/Kenny.Tests/Access`, `tests/Kenny.Tests/Web/AccessTests.cs`): a member signs in, returns to the page asked for and signs out; a wrong password (the password is not written back), a different case in the username, a user outside the group, a missing group, a token without `view_user`, the throttle per username and per client; pages, job endpoints, page images and the PDF redirect to the sign-in, while the health check, the sign-in page and its assets stay open; no redirect to another site. Other web tests sign in as a synthetic test user.
- **OmNom parity:** a small Python script in `tools/` runs OmNom's functions (`evidence`, `review`, `match_partners`, `without_party`, `amount`, `date_matches`, `period_matches`) on synthetic inputs and writes their results as JSON fixtures; the C# tests must produce the same output. The fixtures are regenerated when OmNom's rules change.
- **Pipeline:** enhancement on synthetic test images (straight, skewed, blank with noise), the external-tool wrapper (arguments without a shell, exit codes, timeouts, missing tools), Mistral OCR against WireMock (answers, retries, errors, missing key), the spending limits, and processing end to end with `ocrmypdf` (skipped when it is not installed), including the fallback to Tesseract, the daily limit and a restart during processing. `ocrmypdf` in the container image is covered by the smoke test. The AI step against WireMock: OmNom's settings, reasoning blocks and fences dropped, format errors fed back, the larger token limit after `length`, stops on 401/402/404, retries on 429/5xx, no request without context or over the daily limit, and processing that still reaches the review when the AI fails. The context check: both synthetic examples pass, a missing key or a key of the wrong type is named without its value, and Kenny does not start with a missing or broken file. One paid test (`Kenny.Tests.Live`) sends a synthetic page through the whole pipeline to the real Mistral OCR and chat; it runs only with `KENNY_LIVE_MISTRAL=1` and the key file, and passed on 2026-12-19.
- **UI:** the review page renders the saved draft for editing and reports a Paperless it cannot reach (prerendered HTML). bUnit tests for the components may follow.
- **Development Paperless:** with a synthetic PDF and a `kenny` user there, check `post_document` fields, `owner: null`, the marker, the note, duplicate handling and the Basic-auth sign-in, before any use against production. `Kenny.Tests.Live.LivePaperlessTests` uploads a page of the fake scanner (Tesseract only, no Mistral cost) with a new correspondent, a new tag, Mistral-style full text and a note, and runs the whole verification; it runs only with `KENNY_LIVE_PAPERLESS=1` and the token file, and leaves one synthetic document (its ID is in the output), the correspondent `kenny Testfirma` and the tag `kenny-Test` behind.

### Development Paperless

Development uploads go to `https://dev.paperless.home.arpa` (OmNom's development instance, a copy of the production archive; see OmNom's `docs/dev-instance.md`), with `Paperless:HostHeader` empty because the address is HTTPS behind the DSM reverse proxy. Its user `kenny` is created by `tools/paperless-dev/kenny_user.py`, run in the Paperless container: neither staff nor superuser, no password, the permissions of [Access](#access) plus its own consumption tasks, and no permissions on existing documents. The script also creates the marker field `Quelle` (text) and the empty sign-in group `kenny-users` if they are missing, and refuses to run anywhere but the development instance. The token goes from the container into a private file on the NAS and from there over SSH into `~/.config/kenny/paperless_token`, never through a terminal or the conversation (commands in the README).

## Development loop

Decided by the owner on 2026-12-19: Kenny is built, run and tested locally on the workstation (`dotnet watch`, `dotnet test`), with `tesseract` and `ocrmypdf` installed there. The Docker image is built only on request and for deployment; a smoke test checks the tools inside it. The development PostgreSQL with `pgvector` (decision A2 of [paperless-architecture-review.md](paperless-architecture-review.md)) runs in Docker from `deploy/dev/compose.yml`, pinned by version and digest, on `127.0.0.1:5433`, with its password in `~/.config/kenny/postgres_password`. Commands and conventions are in [AGENTS.md](../AGENTS.md).

## Deployment on the NAS

- **Image:** multi-stage Dockerfile; runtime `mcr.microsoft.com/dotnet/aspnet:10.0` (Ubuntu 24.04) with `ocrmypdf`, `tesseract-ocr-deu`, `tesseract-ocr-eng` and `ghostscript` from apt (ocrmypdf 15.2 there, while the workstation has 17.x); the Dockerfile avoids BuildKit-only features; built for `linux/amd64` (DS918+). Built on the workstation or the NAS and pushed to or pulled from the Forgejo container registry.
- **Compose project:** `/volume1/docker/kenny`, two services. `kenny` is joined to the Paperless network (`paperless_default`; for testing, `paperless-dev_default` with its own token file) and the project's own network, with port `127.0.0.1:<port>` for the reverse proxy, volumes for `/data` and read-only mounts for `context.json` and the secret files. `postgres` (container `kenny-postgres`) runs the same pinned `pgvector/pgvector` image as development, with its data in `./postgres`, the password from `./postgres_password` and no published port; `kenny` waits for its health check.
- **Backup:** the database and the job folders are the state. A nightly `pg_dump` (for example a DSM scheduled task running `docker exec kenny-postgres pg_dump -U kenny -Fc kenny > /volume1/backup/kenny/kenny-$(date +%F).dump`, kept for a few weeks) goes into the existing backup; the dump holds no secrets but job metadata, so the target folder is private. The folder is taken out of the Synology ACL and made private, as in OmNom's `dev-instance.md`.
- **Hostname:** `kenny.home.arpa` (decision 17) through an AdGuard DNS rewrite, a DSM reverse proxy entry and an mkcert certificate from the existing CA. DSM assigns new proxy entries to the default certificate, so pick the right one. Blazor Server needs WebSockets: add the WebSocket headers in the proxy entry (*Custom Header → Create → WebSocket*).
- **Clients:** every PC (and any phone used as the exception) must trust the mkcert root CA to open `https://kenny.home.arpa` without warnings, as for the other `home.arpa` services. A PWA would need the same; it is not planned for now.
- **Resources:** the DS918+ has a 4-core Celeron J3455 and 8 GB RAM. 300 dpi colour pages cost several seconds each for enhancement and `ocrmypdf`, which is why one job processes at a time. A memory limit on the container keeps Paperless safe.
- **Updates:** `docker compose pull && docker compose up -d`; Kenny applies new migrations at start, and jobs in progress resume after the restart. A new PostgreSQL major needs a dump and restore, not just a new image.

The README will carry the exact build and deployment commands, in the pattern of OmNom's docs: commands that print no secrets, store tokens with `read -rs`, and run unattended.

## Related change in OmNom

OmNom's `replan`/`start` should skip documents with the marker `Quelle: Scan-App`. That is a separate, small change in `omnom-intelligence`.

## Open points

1. **Mistral OCR retention:** the owner checks with Mistral whether Zero Data Retention covers `/v1/ocr`. Until then the prototype compares both engines on test documents only, against the development Paperless.
2. **After the prototype:** keep `Compare`, or settle on one engine, based on the comparison figures.
3. **Development instance (Paperless 3.5.1, API version 10), checked on 2026-12-19** with `LivePaperlessTests`: `post_document` takes title, `created` as `YYYY-MM-DD`, correspondent, document type and tags; the task list is a page, its status is lower case (`success`) and the document is in `result_data.document_id` and `related_document_ids` (not `related_document`, which stays empty); the `kenny` user may set `owner: null` on its upload; a `PATCH` writes `content`, custom fields and the marker; the note is added; the whole verification passed, in about 30 s including Paperless's own OCR. **Still to confirm:** that `checksum__iexact` finds an existing document (the filter is accepted), the wording of a refused duplicate in version 10, and Basic authentication with two-factor accounts. A user's own `/api/profile/` lists no groups, and `kenny` got 403 on `/api/users/` and `/api/groups/` before it had `view_user` and `view_group`. With them, the sign-in worked there on 2026-12-19: a member of `kenny-users` signed in with their own Paperless credentials and saw their name in the header; a wrong password got 401.
4. **Sign-in group:** create the group (default name `kenny-users`) in Paperless and add the family members who scan.
5. **Sign-in on the development instance:** done on 2026-12-19 (`kenny_user.py` added `view_user` and `view_group` and created `kenny-users`; members were added in the Paperless interface). Still to confirm: Basic authentication with a two-factor account. Production needs the same two permissions for `kenny` and the group with its members.

## Next steps after approval

1. Solution skeleton: projects, the fake scanner, the test project, the Dockerfile and the README with build and deployment commands.
2. Port of the rules with parity fixtures.
3. Scan → enhance → OCR pipeline against the fake scanner.
4. AI step against the Mistral mock; review screen; upload against the Paperless mock.
5. Development Paperless, then the real HP scanner, then production with the owner's go-ahead.
