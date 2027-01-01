# Trust assessment

An architecture-level check of Kenny against the [Trust Contract](trust-contract.md), not a full code review.

**Assessed:** 2026-12-31, `dev` at `9a5a62e` (after release 0.10.2), with synthetic data on a Linux workstation. Nothing was
checked on the NAS, a real scanner or a live provider. The [classes](trust-contract.md#what-counts-as-evidence) are the contract's.
This assessment is published under the owner-approved [Trust Contract](trust-contract.md).
This is a dated record: replace it with the next assessment instead of editing single results.

**Update 2027-01-01 (decision 35, #436).** Ask Kenny was removed, so R2 (#420) no longer applies and is closed, and
the T6 row *Incomplete evidence is stated* has nothing left to check. The hostile-document check H4 (#426) narrows to
metadata, tags and summaries. The findings below are left as assessed.

**Update (#422).** R4 is addressed: `release.yml` runs only on `main` after the owner's merge, requires a stated recovery
point and never merges or pushes. Its rows below keep the assessed result.

**Update (#424).** H1 is partially verified: the database suite rehearses the `v0.10.2` migration boundary with synthetic
accounts, settings, documents, assets and jobs, including a rollback and re-upgrade. It does not verify the previous release
image on the NAS or a real restored installation.

## Result

Kenny's core is in good shape: immutable originals, retry-safe filing, a portable export with careful failure handling, and
local checks on AI output are backed by tests that interrupt, damage and repeat operations. The weak points are at the edges:
what happens **before** filing, **beside** the archive's access check, **during** a production upgrade and **on** the real NAS.

One gap makes the whole guarantee a gap, however well the rest is proven.

| Guarantee | Overall | Main reason |
| --- | --- | --- |
| T1 No document left behind | **Gap** | A confirmed capture is not yet forced to the disk (R3) |
| T2 Archive integrity | **Gap** | Damage is found on use or export only; orphans are not found (H2) |
| T3 Ownership and recoverability | **Partially verified** | Export and restore are well tested; a real NAS restore was never rehearsed (O1) |
| T4 Resilience | **Partially verified** | Restarts and interruptions are tested; full disk and database loss mostly are not (H3) |
| T5 Privacy and security | **Gap** | Finished jobs do not follow the visibility of their document (R1) |
| T6 AI assists, people decide | **Gap** | A whole-archive answer can be incomplete without saying so (R2) |
| T7 Performance | **Partially verified** | Measured on a workstation, never on the NAS (O2) |
| T8 Predictability | **Gap** | States and confirmations are tested, but R1 contradicts the help and R3 the *Capture saved* message |
| T9 Safe evolution | **Gap** | A release can migrate production without a recovery point (R4) |
| T10 Simplicity | **Partially verified** | Small, documented stack; no evidence yet that someone else can operate and recover it |

### Checks run for this assessment

| Check | Result |
| --- | --- |
| Mandatory .NET suite (`--filter-not-trait Run=Manual`) | 1,080 of 1,090 passed, 8 failed, 2 explicit benchmarks skipped. The failures are outdated text expectations (R5) |
| `tools/recovery-rehearsal.sh` | Passed: database dump, jobs, blobs, draft, history, access and search restored into an empty environment |
| Temporary probe: a second account and a private document | Refused by the archive, but not everywhere its finished job is served (R1) |
| Temporary probe: system calls while storing | Blob content is flushed, its new directory entry is not; job pages and PDFs are not flushed at all (R3) |
| Temporary probe: 24 matching documents, no selection | 14 reached the evidence, and the result was not marked as limited (R2) |
| PostgreSQL settings of the pinned image (development instance) | `fsync`, `synchronous_commit`, `full_page_writes` and `data_checksums` are on |

The probes were not committed. Each belongs in the fix as a regression test.

## Findings

### T1. No document left behind

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Originals never change | Verified | SHA-256 addressing, no overwrite, check on every read ([ArchiveBlobStoreTests](../../tests/Kenny.Tests/Archive/ArchiveBlobStoreTests.cs)) |
| Identical bytes never merge documents | Verified | [DocumentWriterTests](../../tests/Kenny.Tests/Data/DocumentWriterTests.cs), [PdfIntakeTests](../../tests/Kenny.Tests/Jobs/PdfIntakeTests.cs) |
| Interrupted filing loses nothing | Verified | Interruption, concurrent attempts, lost job update ([JobRunnerTests](../../tests/Kenny.Tests/Jobs/JobRunnerTests.cs)). Process interruption only |
| Confirmed capture survives a power failure | **Gap** | R3. The restore already flushes files and folders ([DirectoryFlush](../../src/Kenny.Core/Transfer/DirectoryFlush.cs)); capture and filing do not. The loss itself was not reproduced. Accepted jobs keep a second copy |
| Filed documents are recoverable after deletion | Verified | Trash, typed confirmation, recorded removals ([TrashCollectorTests](../../tests/Kenny.Tests/Maintenance/TrashCollectorTests.cs)) |
| Discarding an unfiled job is clearly final | Partially verified | It asks first, but does not say that this is permanent. A scan is then gone; the original of a discarded *upload* is now deleted with it unless a document or another job uses the same file, and the dialog says so (H6, #428) |

### T2. Archive integrity

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| A document never refers to an unpublished file | Verified | Blobs before the database commit; tested for process interruption. Power failure: R3 |
| Damage is reported, not concealed | Partially verified | Reading and [exporting](../../tests/Kenny.Tests/Transfer/ArchiveExportTests.cs) fail and name the document. Nobody learns of damage to a document that is never opened |
| Missing, damaged and orphaned content can be found on demand | **Gap** | No integrity check exists (#357, H2). Files of unfiled jobs have no digest |
| Derived data can be rebuilt | Partially verified | Search data and thumbnails: yes. Vectors: yes, at a cost. Archive PDFs and previews: only by repeating OCR, so they are exported and backed up |

*Assumption:* the NAS file system and its scrubbing protect files at rest. Not checked.

### T3. Ownership and recoverability

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Export is complete and readable without Kenny | Verified | Every column and file compared after a round trip ([ArchiveRoundTripTests](../../tests/Kenny.Tests/Transfer/ArchiveRoundTripTests.cs)). Unencrypted by decision 31 |
| Old exports stay importable | Verified | Immutable version 1 fixture and member list ([ArchiveCompatibilityTests](../../tests/Kenny.Tests/Transfer/ArchiveCompatibilityTests.cs)) |
| A failed restore leaves Kenny empty or complete | Verified | Killed, cancelled and repeated restores ([ArchiveRestoreTests](../../tests/Kenny.Tests/Transfer/ArchiveRestoreTests.cs)) |
| A backup of the installation can be restored | Unverified | The synthetic rehearsal passes. The [NAS procedure](../operations/nas.md#restore-rehearsal-before-cutover) has no recorded rehearsal (O1) |

*Assumption:* backups are taken regularly and before upgrades. The procedure is manual, stops Kenny, and nothing records whether it ran.

### T4. Resilience

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Restart during scan, processing, import and restore | Verified | Pages kept, work resumed, checkpoints reconciled ([JobRunnerTests](../../tests/Kenny.Tests/Jobs/JobRunnerTests.cs), [WatchedFolderIntakeTests](../../tests/Kenny.Tests/Jobs/WatchedFolderIntakeTests.cs)) |
| Scanner faults, damaged and unsupported files | Verified | With the fake scanner and synthetic PDFs; siblings are unaffected |
| Provider unavailable, slow or over budget | Verified | Manual review and word search remain |
| Disk full | Partially verified | Export, upload and restore check for space. Capture, filing, migration and PostgreSQL were not tested. The readiness check writes one byte, so it notices only a completely full disk |
| Database lost while running | Unverified | Startup and readiness are tested, loss during capture or filing is not. One path needs a look: if PDF intake fails after its job row was committed, it still deletes the job's folder; the stored original survives (H3) |
| Migration interrupted | Partially verified | Transactional by design; only a pending or newer schema is tested (H1) |

### T5. Privacy and security

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Sign-in, sessions and roles | Verified | [AccessTests](../../tests/Kenny.Tests/Web/AccessTests.cs), [SignInTests](../../tests/Kenny.Tests/Access/SignInTests.cs) |
| One rule for archive pages, files, thumbnails, search and Ask Kenny | Verified | One predicate in [DocumentReader](../../src/Kenny.Core/Documents/DocumentReader.cs), applied before ranking and counting; private and missing look alike |
| Private documents are private everywhere | **Gap** | R1. The inbox is shared before filing by design. After filing, finished jobs keep that shared access and do not follow the document |
| Data leaves the server only as configured | Partially verified | Local and No AI modes, no redirects, no fallback, remote OCR gate. Chat and embeddings have no such gate; background indexing sends text of every account's documents when Mistral is on, as the help says |
| Logs contain no content or names | Partially verified | Templates and [logging tests](../../tests/Kenny.Tests/Configuration/LoggingConfigurationTests.cs) for sign-in and SQL, not for every provider failure (#232) |

*Depends on others:* provider retention and region (#232, O3), HTTPS and forwarded headers at the proxy, disk encryption, and
who can write to the watched folder.

### T6. AI assists, people decide

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Proposals need a person | Verified | Acceptance checks the draft revision. Exception: opt-in import refresh (decision 30) |
| Confirmed values are not silently replaced | Verified | Archive changes need a revision check. *Analyse again* replaces an unfinished draft after asking |
| Citations are exact and arithmetic is local | Verified | [CitedAnswerPolicyTests](../../tests/Kenny.Tests/Research/CitedAnswerPolicyTests.cs). A verbatim quotation does not prove that the claim follows from it |
| Incomplete evidence is stated | **Gap** | R2. A selection that is too large is refused. Without a selection each query keeps its 14 best passages and says only how many pages were checked. Not in release 0.10.2 |
| Document content is data, not instructions | Unverified | Metadata and tag prompts say so, the research prompts do not, and no test uses a hostile document. Models have no tools, and local checks limit the effect (H4) |
| Kenny works without AI | Verified | No AI mode, review and search tests |

### T7. Performance

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Search and Research respond quickly | Partially verified | [Measured](../testing/verification.md#search-benchmark) with up to 25,000 synthetic documents on a workstation. Known misses are recorded there |
| The same on the NAS | Unverified | No measurement of search, viewing, review or export (O2) |
| Background work gives way | Partially verified | One heavy job at a time, yielding workers ([OperationGateTests](../../tests/Kenny.Tests/Maintenance/OperationGateTests.cs)). Interactive latency during OCR was not measured |
| Regressions are noticed | Unverified | The benchmarks are reproducible but run on request only. The [vision's targets](../vision.md#8-speed-and-friction-budgets) are proposals, not budgets |

### T8. Predictability and transparency

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Clear states for every job | Verified | [InboxTests](../../tests/Kenny.Tests/Web/InboxTests.cs), [JobFlowTests](../../tests/Kenny.Tests/Web/JobFlowTests.cs) |
| Success is reported only when true | Partially verified | Accept, restore and upload are tested, including lost confirmations. *Capture saved* is early (R3) |
| Consequential actions stand out | Verified | Confirmation, typed for archive-wide ones. The full [reset](../design.md#development-document-reset) is available in production by design |
| Kenny does what its texts promise | **Gap** | The help promises that only the owner can read a private document (R1) |

### T9. Safe evolution

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Older images refuse a newer schema | Verified | [DatabaseTests](../../tests/Kenny.Tests/Data/DatabaseTests.cs) |
| Upgrades preserve existing data | Partially verified | Three migrations are tested with data. The image test migrates an empty database only. No test starts from the previous release (H1) |
| Production has a recovery point before a migration | **Gap** | R4. The release workflow merges its production change itself, and the NAS then deploys and migrates. The [runbook](../operations/nas.md#upgrades-and-rollback) expects a backup before the owner merges |
| Upgrade and release rules agree | **Gap** | R4. Decision 27 says *no automatic merge*; the [working agreements](working-agreements.md#releases) and [release guide](../operations/releases.md#publishing-a-release) describe different steps |

### T10. Simplicity

| Guarantee | Class | Evidence and limits |
| --- | --- | --- |
| Proportionate architecture | Verified | One process, one database, no search engine or queue (decisions A2 and 32) |
| Maintainable by others | Unverified | Extensive documentation and a dev container, but no record of someone else building, operating or restoring Kenny (O1) |

## Stabilization backlog

Approved; implementation has not started. Track work in the linked GitHub issues; this table summarizes the acceptance criteria.
The order within a group is the priority.

### Release blockers

Confirmed violations, or conditions that stop a release today.

| ID | Problem | Done when |
| --- | --- | --- |
| **R1** (T5, T8) | Finished jobs do not follow their document's visibility. Already released | Every page, file and list entry of a finished job answers another account like a missing one while its document is private, trashed or deleted. Regression test with two accounts, including a later change of visibility. Unfiled jobs stay shared. Tracked in #419 |
| **R2** (T6) | Whole-archive answers and totals can omit matching documents silently. Not yet released | When more evidence matches than was used, the answer says so, and a total is refused or marked as partial. Test with more matches than the limit. Tracked in #420 |
| **R3** (T1, T8) | A confirmed capture may not survive a power failure. Already released | Pages, uploaded files, blobs and their folders are flushed before a row or message confirms them. A test shows the order. The cost per page is measured on the NAS. Tracked in #421 |
| **R4** (T9) | A release can migrate production without a recovery point, and the release rules contradict each other. The next release already contains a migration (`AddDocumentChunks`) | Decision 34 requires the owner to merge `dev` into `main` personally and establish a recovery point. The release workflow and guide must follow that rule. Tracked in #422 |
| **R5** (T9) | `dev` fails 8 tests since #415, so no release can be built. Its pull request passed because a change to the text catalogs does not run the tests that check those texts | The tests match the approved texts, `dev` is green, and the pull request selection includes those tests. Tracked in #423 |

### Checks only the owner can run

They block the Paperless cutover and any claim that Kenny is recoverable or fast on the NAS, not a software release.

| ID | Check | Done when |
| --- | --- | --- |
| **O1** (T3, T10) | Restore a real backup on the NAS | The [rehearsal](../operations/nas.md#restore-rehearsal-before-cutover) passes with date, duration and counts recorded; the backup interval is decided. Ideally someone else follows the runbook. Tracked in #429 |
| **O2** (T7) | Measure the NAS with synthetic data | Search, Research, viewing, opening a review and capture during OCR are measured with the existing benchmarks. Budgets are derived from the results. Tracked in #430 |
| **O3** (T5) | Provider retention and region | #232 is answered separately for OCR, chat and embeddings |

### Hardening

Safeguards that are missing or unproven, without a known violation. They do not block a release.

| ID | Work | Done when |
| --- | --- | --- |
| **H1** (T9) | Upgrade test from the previous release | The image test fills a database with the previous image, upgrades it and compares documents, access and settings. Tracked in #424 |
| **H2** (T2) | Read-only integrity check | Its acceptance criteria, plus leftover folders of discarded jobs. Tracked in #357 |
| **H3** (T4) | A few failure tests | Disk full during capture, filing and migration; PostgreSQL lost during capture and filing; lost confirmation in PDF intake. Tracked in #425 |
| **H4** (T6) | Hostile documents | Synthetic documents with embedded instructions cannot change values, scope or citations. The research prompts declare evidence as data. Tracked in #426 |
| **H5** (T5) | Access matrix | One table-driven test covers every way to reach a document for owner, household member and administrator, so that a new path cannot be forgotten. Tracked in #427 |
| **H6** (T1, T8) | Originals of discarded uploads | Decided: they are deleted with the job, and the dialog says so. Tracked in #428 |

R5 is technically first, because nothing can be released until `dev` is green. Decide R4 and, if possible, complete O1 before that
release. Among the hardening work, H1 and H5 give the most lasting protection.
