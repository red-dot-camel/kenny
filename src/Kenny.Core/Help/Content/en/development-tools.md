---
id: development-tools
title: Development tools (administrators)
category: settings
order: 6
summary: Import from a development Paperless, broaden visibility, and reset all documents. Reset is irreversible.
keywords: development, reset, wipe, delete everything, paperless, import, administrator, visibility
related: export-import, empty-trash, accounts-and-administration
pages: /settings/dev-support
---

*Settings → Development* is for administrators and for trying Kenny out. Despite the name, the page is available on every Kenny.

> **Reset deletes all documents, jobs, settings, tags, history and stored files of this Kenny. It cannot be undone.** Accounts are kept. Do not use it on an archive you still need.

## Make documents household visible

Beside reset, administrators can make **every current document**, including documents in the Trash, household visible after typing `HOUSEHOLD VISIBLE`. This administrative migration changes only visibility and reports the changed count. Ownership, metadata, files and OCR text stay unchanged. It also keeps an audit entry for every changed document. It is not a way to read private documents before confirming the action.

## Reset documents

Make an [export](help:export-import) first if you might need the data. Wait for active work to finish, then type the confirmation shown on the page and choose the delete button. Kenny starts afresh with its default tags in your language. Today's spending still counts towards the daily limit.

If a reset fails, do not add data before you have retried it successfully; the instance may be half empty.

## Paperless import

For development only. It reads a prepared Paperless export, checks that the export and Paperless agree, and files the documents into your account. An import can pause and be resumed with the same mode. One mode regenerates metadata with the AI service for every document, which can cost money and take hours; the daily limit still applies.
