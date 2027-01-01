---
id: privacy-and-data
title: Privacy and data handling
category: privacy
order: 1
summary: Where your documents live, what leaves your server and who can see what.
keywords: privacy, data, security, cloud, mistral, ai, external, private, household, cookies, telemetry, offline, tracking
related: processing-and-ocr, ask-kenny, accounts-and-administration, export-import
---

Kenny runs on your own server. Your documents, their text and your details are stored there, not with a Kenny company. This help is part of Kenny; it works without internet, makes no external requests and does not look at your documents.

## What may leave your server

Some features use online services, depending on how your Kenny is set up:

- **Scanner.** Kenny talks to your scanner on your network.
- **Text recognition.** Normally done on your server. If external text recognition is enabled, Kenny may send a processed PDF to the configured service.
- **Proposals and tags.** The AI service receives the document text and relevant rules to propose details and tags. *Try rule* sends sample documents.
- **Ask Kenny.** The AI service receives your question, the follow-up conversation, and text from relevant pages or passages, along with document titles and dates, document and page IDs, and page numbers. The conversation itself is kept only in the current browser tab and is not written to Kenny's archive.
- **Search indexing.** Kenny can send titles, dates, summaries and page text to the AI service in the background to improve search by meaning, and may send your query text when you search.

See **Privacy & AI Center** in the account menu for the effective settings and what the configured services can receive. Opening it does not contact a provider. Kenny cannot verify a provider's retention or training settings. A self-hosted endpoint may forward requests even though Kenny itself does not fall back to another provider. Costs are estimated and budgeted requests use the daily limit; see [General settings](help:general-settings).

## Who can see what

- Sign-in is required for everything except the sign-in page. Sign-out ends the session.
- Jobs without an associated document, scanners, tags and settings are shared. Newly filed scans, uploads and exact Paperless imports are *Household visible* by default; the owner can explicitly choose *Private* for an individual new document. Administrators cannot read other people's private documents, but an [export](help:export-import) contains every account's documents.
- Only the owner can change document visibility or move a document to the [Trash](help:delete-and-trash). The separate Development migration can make every current document household visible after an administrator's typed confirmation.

## Your browser

Kenny keeps documents out of the browser's storage. The installed app (PWA) stores only a few public pictures and an offline notice, never documents, search results or account data. Kenny has no tracking or analytics.

## Logs

The server log contains counts, IDs, timings and error types, never document content or user names.
