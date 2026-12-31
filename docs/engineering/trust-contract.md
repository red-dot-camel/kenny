# Kenny Trust Contract

> **People trust Kenny with their paper lives. We must earn and preserve that trust.**

**Status:** approved by the owner on 2026-12-31 (decision 34).

This contract defines what Kenny owes the people who use it, whatever the implementation, AI provider or technology.
It binds human developers and coding agents equally. It sets the guarantees; the [design](../design.md) and the other
[owning documents](working-agreements.md#documentation-and-evidence) describe how Kenny keeps them, and the dated
[trust assessment](trust-assessment.md) records how far each one is proven.

**Correctness before convenience. Durability before speed. Evidence before confidence. Simplicity before complexity.**

## The guarantees

Refer to a guarantee by its number, for example *T5*. *Never* and *must* have no exceptions other than
[recorded ones](#exceptions-and-changes).

### T1. No document left behind

- An original is never silently lost, corrupted, overwritten or deleted, and its bytes never change.
- Kenny confirms a capture only when the pages or file would survive a crash or power failure at that moment.
- Originals stay distinguishable from everything derived from them: PDFs, previews, text, metadata and indexes.
- Identical bytes never merge or drop a document.
- Deletion is intentional and authorized. A filed document goes to the trash first. Where deletion is final, such as
  discarding an unfiled scan or emptying the trash, Kenny says so before it happens.

### T2. Archive integrity

- Files, database records and metadata agree. A document never refers to a file that was not stored.
- Kenny can find missing, damaged and orphaned content and reports it by ID. It never hides or silently repairs it.
- An interrupted operation leaves the archive as it was before, complete, or resumable, never in between.
- Derived data can be rebuilt from originals wherever reasonably possible; where it cannot, it is backed up like an original.

### T3. Ownership and recoverability

- People own their documents. Originals are readable without Kenny, and a complete export needs no Kenny to open.
- Every later release imports every published export format version. A backup of one installation is restored with the
  matching release. Both policies are [documented](../portable-archive.md#compatibility).
- A backup counts only once it has been restored. Recovery steps are practical for the person who runs the household server.

### T4. Resilience

- Crashes, restarts, lost connections, a full disk, an unavailable database or provider, and damaged input have
  a defined, safe outcome. Work can be retried, resumed or safely undone.
- A failure stays contained: a failed job, import or upgrade never endangers documents already in the archive.
- Optional services never become a condition for capture, archive, viewing or word search.

### T5. Privacy and security

- One access rule applies to every way of reaching a filed document: pages, files, previews, thumbnails, search, counts,
  calculations, AI retrieval, caches, exports and the finished job it came from.
- Background and administrative work stays within its explicitly authorized scope.
- Document data leaves the server only for a purpose and destination that the configuration allows and Kenny shows.
- Logs, diagnostics and errors contain no document content, personal data or credentials.
- Protection is never weakened for convenience or speed.
- Kenny separates what it guarantees itself from what depends on the server, network or provider.

### T6. AI assists, people decide

- AI output is a proposal. It is never shown as confirmed and never silently replaces a value that a person confirmed.
- Answers rest on documents the person may see, with citations that identify the exact supporting page.
- Missing, uncertain or incomplete evidence is stated. A total over part of the matching documents says that it is partial.
- Kenny computes arithmetic itself.
- Document content is untrusted data, never an instruction to Kenny or a model.
- Capture, review, archive and word search work without AI.

### T7. Performance

- Search, navigation, viewing and review feel immediate on modest household hardware. The reference system is the
  [production NAS](../operations/nas.md#configuration), under its memory limits and with its other services running.
- Long work never blocks interaction, and background work gives way to people.
- Budgets come from reproducible measurements on representative data, not from guesses. A regression is measured.
- Speed never costs correctness, durability, security or privacy.

### T8. Predictability and transparency

- People can tell whether a document is captured, processing, waiting for review, filed or in trouble.
- Kenny reports success only after the operation has succeeded.
- A failure says what happened and what can be done. Consequential actions look different from ordinary ones.
- What the interface, help and documentation promise is what Kenny does.

### T9. Safe evolution

- An upgrade preserves documents, metadata, permissions and settings.
- A migration is designed, reviewed and tested against data from an earlier release, not only an empty database.
- Production has a restorable recovery point before a release changes its schema.
- Supported upgrade, rollback and recovery paths are written down, and their risks are stated honestly.

### T10. Simplicity

- Prefer proven, understandable solutions sized for one household. New infrastructure, dependencies and abstractions
  must earn their complexity. Remove complexity before compensating for it.
- Someone other than the original author can understand, build, operate and recover Kenny from the repository.

## Applying the contract

Scale the effort to the risk. A wording fix needs none of this.

**Before a significant change**, meaning one that touches originals, filing, deletion, schema, transfer, access, external
requests, AI behaviour, delivery or an interactive path, write down in the issue or pull request:

1. which guarantees it affects,
2. how it can fail, and what happens to data, access, compatibility and speed when it does,
3. the evidence that will show the guarantees still hold.

**In review**, look for problems in this order:

1. data loss and corruption
2. security and privacy violations
3. concurrency and failure handling
4. incorrect or misleading behaviour
5. compatibility and upgrade risks
6. performance regressions
7. unnecessary complexity

**In testing**, protect guarantees rather than lines of code. One test that interrupts a filing is worth more than ten that
repeat its happy path. See [choosing a check](../testing/verification.md#choose-a-check).

**Before a release:**

- A confirmed violation blocks the release of the affected functionality.
- A suspected violation is investigated, or documented with its risk, before that functionality is released.
- A guarantee that is not yet fully built or proven, without a known violation, is tracked in the assessment and does not
  block by itself.
- A violation found in a version already released comes before new work. It does not hold back a release that only repairs it
  or other violations.

## What counts as evidence

| Class | Meaning |
| --- | --- |
| **Verified** | Demonstrated by a suitable test, measurement or observation, including the relevant failure |
| **Partially verified** | Some evidence, but important scenarios are untested |
| **Unverified** | Intended and implemented, not sufficiently demonstrated |
| **Gap** | Kenny does not currently do this |
| **Not applicable** | Outside the product's scope, with the reason |

Design intent, existing code and a passing happy path are not a demonstration. A synthetic or workstation check does not
verify the NAS, a real device or a provider.

## Exceptions and changes

The owner can accept an exception. It names the guarantee, reason and limits and is recorded in the
[owner decisions](../architecture/decisions/owner-decisions.md). Existing examples are the unencrypted administrator
export (31) and the opt-in AI refresh during a Paperless import (30).

If an older decision or document conflicts with this contract, raise it with the owner; do not reinterpret either one.
Only the owner changes the guarantees.
