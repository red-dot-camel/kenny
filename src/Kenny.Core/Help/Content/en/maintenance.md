---
id: maintenance
title: Archive maintenance
category: organizing
order: 4
summary: Work through Kenny's suggestions for tidying up the archive, one decision at a time.
keywords: cleanup, duplicates, correspondents, missing field, poor ocr, session, suggestions, correct
related: edit-document-metadata, processing-and-ocr, search-and-research
pages: /maintenance, /maintenance/correspondents
---

With AI enabled, open *Research → Review archive suggestions* to find inconsistencies in filed documents and fix them in small sessions.

## How a session works

1. Choose *Preview suggestions*. Kenny looks only at documents that your account can see and ranks what it finds. Nothing changes yet.
2. Decide one suggestion at a time. You see a preview of exactly what would change.
3. *Confirm corrections* applies the change. *Skip* leaves it as it is. *Keep records separate* tells Kenny that two similar records really are different.
4. At the end, a report lists the records that were changed.

You can stop at any time with *Stop session* and come back later; earlier decisions are kept and are not asked again.

## What Kenny looks for

- **Duplicate originals:** the same file was filed more than once.
- **Inconsistent correspondents:** the same sender is spelled in different ways.
- **Missing typed field:** a field that similar documents have, such as an amount.
- **Poor OCR:** the recognized text of a page is mostly unreadable.

## Clean up correspondents

Administrators can open *Clean up correspondents* to review possible duplicate names separately from the normal maintenance session. Kenny shows one candidate pair at a time, the document counts, a preview and why the pair was suggested. Similar spelling is only a suggestion: nothing is merged automatically.

Choose the identities to include, choose the canonical identity and edit its display name. Confirming the change reassigns the selected documents in one operation and keeps every previous spelling as a searchable alias. *Keep separate* is remembered, while *Skip* only moves past the current suggestion. Recent consolidations can be undone unless a correspondent or one of its documents changed afterwards.

In the manual section, search by a current name or alias, select any identities, rename a single correspondent, or consolidate several. Resetting a keep-separate decision makes that pair eligible for suggestions again.

## Check archive integrity

Administrators can run *Check archive integrity* from this page. Kenny compares document asset references with stored files and their SHA-256 digests, checks recorded job page counts, and reports original files or job folders without a current record. The check is read-only: it does not repair, adopt or delete anything. A pending page write is shown as unchecked, not as damage.

The check pauses other Kenny work while it runs. A *Busy* result means no check was run. It does not check a NAS backup; see [Export, import and backup](help:export-import).

## Good to know

- Only documents in the previewed scope can be changed. If a document changed after the preview, Kenny asks you to reload it before continuing.
- If a saved suggestion includes a document you can no longer see or that is in the Trash, Kenny hides its details and scope. Pending unavailable suggestions can only be skipped with *Skip unavailable suggestions*. If an already-confirmed change was interrupted when access was lost, Kenny will not resume that session.
- Changes are written like a normal correction, so they appear in the document's correction history.
