# Kenny: development plan for parallel work

**Refreshed · 22 December 2026 · [main at b25b327][baseline]**

**First demonstration:** capture twenty documents while analysis is deliberately slow, close the browser, then continue reviewing on another device. No document waits for the previous review. No captured work disappears.

The six stages follow the [product vision][vision] and [roadmap][roadmap]. They are demonstrations, not six consecutive queues. Start a work package when its inputs are ready. The plan does not change [owner decisions][decisions] or turn [open choices][choices] into approvals.

## Where the project stands

The first three product stages and the archive/maintenance foundations are implemented in development.
The remaining boundaries are integration and operations: a real export rehearsal and NAS restore,
the owner-controlled cutover, and the backup application's UI and additional transports.

| Area | Refreshed status |
| --- | --- |
| Ingest | I1–I7 are implemented: protected captures, reliable drafts, inbox review, continuous capture, page identity and multi-PDF jobs. Session grouping and reversible page editing remain follow-up work. |
| Archive | D1–D8 are implemented: immutable originals, the document model, retry-safe filing, acceptance and backfill, PostgreSQL vocabulary, shared AI tasks, viewer and correction history. |
| Research | R1–R2, Q1–Q2 are implemented: classic search, saved selections and cited answers with hybrid retrieval and deterministic arithmetic. |
| Maintenance | M1–M3 are implemented: deterministic suggestions, resumable sessions and reuse of accepted corrections. |
| Paperless migration | P1–P3 have synthetic/development support, P4 has a local synthetic restore rehearsal, and P5 still needs owner sign-off for the migration cutover. |
| Deployment | Version 0.1.0 is deployed on the NAS through Doco-CD; see [deployment and operation](deployment.md). The Paperless migration cutover remains separate. |
| Backup | The manifest/package foundation is implemented. Consistent database/job/archive export, administrator actions and alternate destinations remain future work. |

## Starting point

| Reuse | What is missing |
| --- | --- |
| .NET and Blazor, Kenny accounts, settings, PostgreSQL with pgvector, migrations and [independent archive/search models][db] | Capturing a session still needs to expose grouped independent jobs; reversible page editing and mixed-stack splitting remain incomplete. |
| eSCL capture, atomic page writes, restart recovery, [separate scanner and processing locks][runner], protected captures and a keyboard review queue | Session grouping, full pause/resume controls and recovery UX can still be improved. |
| Enhancement, local and Mistral OCR, checked proposals, side-by-side review, [saved drafts][drafts], PDF intake and page identity | OCR and text presentation need continued per-page editing and exact correction workflows. |
| Independent archive filing, document viewer/correction, full-text and hybrid search, cited answers and resumable maintenance | Real migration rehearsal and cutover remain outstanding. |
| [Read-only Paperless support][paperless], fake scanner, mocked providers, synthetic recovery and PostgreSQL test harness | A complete real-export rehearsal and a verified NAS restore remain outstanding. |

## How to run the work in parallel

Read **down each column** for a suggested assignment to four people or agents. Start the bold items together. The rows are neither sprints nor deadlines: take the next unblocked item without waiting for the other columns.

| Capture and filing | Review and quality | Workspace and research | Originals and migration |
| --- | --- | --- | --- |
| **I1** Protect captures | **I2** Reliable saves | **I3** Inbox and activity | **I6** Page identity |
| I4 Continuous scanning | I5 Keyboard review | D2 Document model | D1 Immutable originals |
| D3 Retry-safe filing | D6 Archive context | R1 Indexed search | I7 PDF intake |
| D4 File on acceptance | D8 View and correct | D7 AI capabilities | P1 Source coverage |
| D5 Backfill accepted jobs | M1 Suggest improvements | R2 Search and export | P2 Mapping and dry run |
| P4 Rehearse restore | M2 Resumable sessions | Q1 Hybrid retrieval | P3 Rehearse import |
| P5 Cutover decision | M3 Reuse corrections | Q2 Cited answers | Support reconciliation |

With two owners, combine Capture with Originals and Review with Workspace. Prioritise **I1 → I4** alongside **I2 + I3 → I5**. With spare capacity start **D1** and the fake-source part of **P1** immediately. Do not put import, vector search or a new job engine on the scanner's critical path.

**Scheduling rule:** `Needs` below lists direct technical prerequisites for integration. `–` means the current baseline suffices. Consumers can build tests and UI against a small synthetic example before the producer merges. Approval gates still apply. Each package has one owner; split larger packages into one independently testable deliverable per issue.

## 1. Ingest: walk away from the scanner

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| I1 | – | **Protect captured work.** After approval, distinguish disposable output and abandoned empty jobs from captured pages, originals and drafts. Exercise startup and periodic expiry, stale page counts, a jam, failed processing, restart and explicit discard. Keep accepted jobs safe. |
| I2 | – | **Make saves observable.** Show saving, saved and failure states, link validation to fields and show held-back evidence inline. A failed save or stale second browser must not overwrite newer edits or advance review. |
| I3 | – | **Turn open jobs into an inbox.** Separate ready, processing and recovery. Give I5 the next eligible job ID and a resume link. Surface Needs you, Working, Continue and History globally. Add Ingest, Research and Maintenance as usable screens arrive; keep Settings separate. Resume in one action. |
| I4 | I1 | **Scan the next document.** Remember scanner and preset, show page counts and thumbnails, acknowledge durable capture separately from analysis and offer the next scan when the scanner is free. Keep platen controls, keyboard operation and usable touch targets. Test busy, interrupted and duplex cases with the fake scanner. |
| I5 | I2, I3 | **Review a queue.** Skip, resume, preload and accept the next item by keyboard. Commit the latest validated draft before advancing. Show uncertainty and recovery actions; never auto-accept. |
| I6 | – | **Keep source and page identity.** Define the original, ordered source pages and their mapping to preview and OCR pages. Preserve per-engine page references alongside the existing combined text. Test omitted blanks and retain OmNom parity. |
| I7 | I1, I6, D1 | **Upload multiple PDFs.** Give each file its own result and job, not a fake scanner preset. Preserve original bytes, reuse good text layers, OCR where necessary and flag exact duplicates. A bad file must not block its siblings. Use the same review inbox. |

**First demo:** I1–I5. With slow or unavailable AI, measure one action to start or repeat a scan, zero AI wait, zero capture metadata fields, zero explicit saves and zero lost edits. Interrupt and resume in a second browser. A correct proposal should take one keystroke; measure under 250 ms to open the preloaded next review. **Stage exit:** repeat with a mixed PDF batch and verify original bytes. These are [targets][budgets], not measured results.

**Owner gate:** I1 resolves the expiry part of decision 16; see [Job lifecycle](design.md#job-lifecycle). The spending limit is unchanged. Confirm grouping independent jobs into sessions and the landing page separately. Neither blocks testing saves or page identity.

## 2. Archive: open a document without its job

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| D1 | – | **Store immutable originals.** Write privately by temporary file and rename, verify SHA-256 and reuse identical bytes. Keep derivatives distinct. A content match is not permission to merge two records. |
| D2 | I6 | **Publish the document model and read contract.** Stable document and page IDs, source links, owner and access checks, originals, derivatives, text per engine, correspondents, types, tags and typed fields. Allow several documents per job and later jobs per document. |
| D3 | D1, D2 | **File once per source item.** Share a retry-safe writer across acceptance, backfill and import. Key retries by source identity and part, not just by hash. Interrupt between file and database writes; never expose a missing original or duplicate a record. |
| D4 | D3, I2 | **File on human acceptance.** Persist the validated values, reviewer, time and evidence. Two attempts produce one filing; a failed write leaves recoverable work. Link recently filed items to documents. |
| D5 | D3 | **Backfill existing `Done` jobs.** Preserve folders, reviewed values, available texts and provenance. Report missing material, never invent page citations. Repeating the backfill creates no extra documents. |
| D6 | D2 | **Move archive context into PostgreSQL.** Import once, edit the vocabulary, export for OmNom after changes and check round-trip parity with synthetic data (decision 22). Resolve the existing read-only mount before enabling export. |
| D7 | D2 | **Share AI capabilities.** Mistral first, chat through Microsoft.Extensions.AI, OCR separately. Record provider, model, prompt version, checks, per-value decisions and cost per task/document. Preserve local fallback and daily limits across concurrent work. |
| D8 | D3 | **View and correct a document.** Reuse the preview and form with archive permissions and history. Link fields to source pages when available. A confirmed metadata correction leaves original bytes unchanged. |

**Stage exit:** open a backfilled scan and a newly accepted upload independently of the job folders. Compare hashes, reviewer and typed values before and after an edit and retry. Confirm how corrections, undo after acceptance and recoverable deletion should work before enabling them.

**Parallel handoff:** as soon as D2 is stable, search, import mapping and deterministic maintenance can use the same synthetic documents. They need not wait for AI work or a production archive.

## 3. Research: find and export without AI

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| R1 | D2 | **Index and query PostgreSQL.** German and English full text, fuzzy and partial matching with `pg_trgm`, metadata filters including numeric ranges, sorting and highlighted passages. Verify access, updates and index rebuilds. |
| R2 | R1, D8, I3 | **Keep a research selection.** Preview matches, group results, select, download and export. Restore saved filters and selected document IDs on another device without adding permanent tags. |

**Stage exit:** disconnect AI, find a known synthetic document by text and typed fields, follow its matching passage, resume and export exactly the selection. Target under 200 ms server-side for typical indexed queries. Record dataset size, machine, median and p95, both idle and during background work. Confirm quick-search history and any separate unaccepted-inbox scope; do not mix drafts into archive results by default.

## 4. Maintenance: bring the Paperless archive home

**Backup foundation (21 December 2026).** PR #88 added the internal backup package boundary in
`Kenny.Core/Backup`: a versioned manifest, SHA-256 inventory verification, private staging and a
transport-neutral write contract with an atomic local/NAS folder destination. Synthetic tests cover complete
publication, abort, unsafe paths and tampered inventories. This foundation is not registered in the
application, collects no Kenny data and has no UI yet.

Next work must build a consistent exporter around that boundary: quiesce writes, run `pg_dump`, copy the job
folders, archive blobs, sign-in keys and context export, persist resumable checkpoints and then publish.
After that, add an administrator-only manual action and adapt P4's synthetic rehearsal to verify this real
package format. One-step restore and an S3-compatible Hetzner destination should reuse the manifest and
destination contracts rather than introduce another archive format.

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| P1 | – | **Prove read coverage.** Compare exporter and read-only REST against a fake, then development Paperless. Check inventory visibility, originals, text, metadata and relationships. Stop on incomplete access rather than declaring a partial inventory complete. |
| P2 | P1, D2 | **Map and dry-run.** Map by source kind and ID. Report unsupported fields, unresolved links, duplicates and expected counts without filing documents. |
| P3 | P2, D3, I3 | **Run a resumable Maintenance job.** Checkpoint, pause, retry and reconcile a development import. Verify every original by hash, account for every source ID and relationship and report discrepancies. No writes to Paperless or automatic paid enrichment. |
| P4 | D3 | **Rehearse recovery independently.** Restore a matching database, job folders and archive files into a clean environment. Verify hashes, open drafts, history and retrievability. Rehearse on the NAS with the owner before cutover. |
| P5 | P3, P4, R2, D4, D5, D6 | **Make the cutover decision.** Require approved NAS deployment, successful restore, searchable records, a final change reconciliation and a fallback to Paperless. Obtain explicit permission before production access and separately before switching over. |

**Stage exit:** interrupt and repeat an import without increasing document counts. Reconcile files, metadata and exceptions; demonstrate search and export after restore. Keep Paperless available until production verification and owner sign-off. Treating previously reviewed imports as trusted requires an explicit exception to A5 of the [archive decisions][archive]; human acceptance remains mandatory for new intake.

## 5. Research: ask about a visible selection

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| Q1 | R1, D7 | **Retrieve evidence.** Store embeddings in pgvector and combine similarity with classic search. Compare both on known synthetic questions. Respect the same access and scope, and keep classic search available if embeddings are missing. |
| Q2 | Q1, R2 | **Ask Kenny.** Preserve filters, selection and follow-ups, show document/page citations, use structured queries and deterministic arithmetic, and flag ambiguous or insufficient evidence. Return to results without losing scope. |

**Stage exit:** reproduce a comparative total from the cited pages, exclude a subset and recalculate. Remove necessary evidence and verify that Kenny explains the gap rather than guessing. No production import is required for this demonstration.

## 6. Maintenance: make a useful correction in minutes

| ID | Needs | Deliverable and acceptance check |
| --- | --- | --- |
| M1 | D2 | **Rank concrete suggestions.** Start with duplicates, inconsistent correspondents, missing fields and poor OCR. Show evidence, impact and affected counts. Do not depend on chat or demand a complete archive. |
| M2 | M1, D8, I3 | **Resume a small session.** Preview bulk scope, confirm, skip or keep separate. Record decisions and support stopping after any item. Apply only the confirmed changes. |
| M3 | M2, Q1, D4 | **Reuse corrections.** Retrieve accepted examples and explicit rules for later proposals. Compare repeated mistakes on a held-out synthetic set without weakening review or changing parity silently. |

**Stage exit:** start five suggestions, stop after two, resume without repeating decisions, and verify exactly which records changed. Run maintenance alongside capture and search and repeat their latency checks.

## Coordination and release rules

- **Parallel development, bounded runtime.** Keep one scan per scanner and one heavy processing slot. Let interactive work take priority over imports, embeddings and maintenance. Share ownership, progress, cancellation, recovery and history, not a universal state machine.
- **Keep merges small.** Follow the [issue → linked branch → PR workflow][workflow]: branch from `dev`, open the PR into `dev`, and release `dev` into `main`. Use isolated worktrees and test data. Queue EF migrations and the model snapshot through one owner. Give one integrator the shared job page, navigation and service registrations; develop components and services independently. Recheck the combined paths after each handoff.
- **Test locally first.** Use synthetic data, the fake scanner, mocked Mistral and Paperless, and PostgreSQL Testcontainers. Exercise restart, retries, concurrent edits, no provider and exhausted budget. Record missing test prerequisites, not false passes. Follow the [development checks][workflow] and [OCR retention gate][ocr]; never log document content.
- **Keep later work off the critical path.** After page identity and reliable review, add reversible page edits and mixed-stack splitting with editable boundaries; never discard a page on AI judgement. Add mail, folder and API sources through the same intake path. Lumo and local models follow demonstrated need, not the first release.

[baseline]: https://github.com/red-dot-camel/kenny/tree/b25b327
[vision]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/vision.md
[roadmap]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/design.md#roadmap
[decisions]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/design.md#owner-decisions-2026-12-19
[choices]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/vision.md#10-product-choices-to-confirm-before-implementation
[budgets]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/vision.md#8-speed-and-friction-budgets
[archive]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/paperless-architecture-review.md#7-owner-decisions-2026-12-20
[workflow]: https://github.com/red-dot-camel/kenny/blob/b25b327/AGENTS.md#git
[ocr]: https://github.com/red-dot-camel/kenny/blob/b25b327/docs/design.md#ocr
[db]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Data/KennyDb.cs#L18
[runner]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Jobs/JobRunner.cs#L30
[expiry]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Jobs/JobRunner.cs#L379
[accept]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Jobs/JobRunner.cs#L157
[drafts]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Jobs/ReviewDrafts.cs#L34
[localtext]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Jobs/JobProcessor.cs#L153
[cloudtext]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Ocr/MistralOcrClient.cs#L83
[paperless]: https://github.com/red-dot-camel/kenny/blob/b25b327/src/Kenny.Core/Paperless/PaperlessClient.cs#L35
