---
id: empty-trash
title: Emptying the Trash (garbage collection)
category: settings
order: 5
summary: Permanently remove everything that is in the Trash. This cannot be undone.
keywords: garbage collection, permanent, delete forever, purge, trash, administrator
related: delete-and-trash, export-import, accounts-and-administration
pages: /settings/garbage-collection
---

> **This cannot be undone.** Documents removed here are gone for good, and nobody can restore them.

*Settings → Garbage collection* is for administrators. It permanently removes the Trash of **all accounts**: the documents, their files, and the accepted scan jobs that belong only to those documents.

## Before you start

- Check the counts shown on the page: documents in the Trash, scan jobs that go with them, and leftovers of an earlier interrupted run. Kenny shows counts only, never titles.
- Ask the owners to restore anything they still need. Only an owner can restore a document; see [Deleting documents and the Trash](help:delete-and-trash).
- Make an [export](help:export-import) or a backup first if you are unsure.
- Wait until scans and processing are finished. Kenny pauses itself while it runs and stops with *Busy* if work is still going on.

## Run it

Type the confirmation word shown on the page and choose *Remove permanently*. If the Trash changed since the counts were shown, Kenny stops and changes nothing, so you can check again.

If some files could not be deleted, the page reports how many are left. Run it again; Kenny finishes an interrupted run first.

## What stays

Spending records, correction rules and the vocabulary (correspondents, types, tags, fields) stay. Copies in earlier exports and backups are not touched.
