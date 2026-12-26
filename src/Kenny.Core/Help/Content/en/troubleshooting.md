---
id: troubleshooting
title: Troubleshooting
category: troubleshooting
order: 1
summary: Common problems with scanners, uploads, processing, search and sign-in, and what to do about them.
keywords: problem, error, not working, failed, stuck, scanner not found, paper jam, cannot upload, no results, forgot password, offline, unreachable
related: scan-and-upload, inbox-and-attention, processing-and-ocr, search-and-research
---

## Scanning

- **Scanner not reachable or switched off.** Check that it is on and connected to the network, then try again. Check its address under [Scanner settings](help:scanner-settings) with *Check scanner*.
- **Scanner busy or not ready.** Wait a moment and try again; look at the scanner's display.
- **Feeder empty, open or jammed.** Fix it and scan again. Pages scanned before the problem are kept; scan only the remaining sheets.
- **Scan option unavailable.** Open *Scan options* on *Home*; it says why a preset cannot be used.

## Uploading

Kenny refuses files that are not PDFs, cannot be read, are too large, or have too many pages, and tells you which. Other files of the same batch are still added. Choose the PDFs again after you fixed the file.

## Processing

- **A job says Failed.** Open it from the *Inbox* under *Needs attention* and choose *Process again*. If it fails again, discard it and scan or upload the document again.
- **Nothing happens.** Only one job is processed at a time; yours may be waiting. You can close the page.
- **No AI proposal.** If the AI service is not available or its daily limit is used up, fill in the details by hand. The limit is shown in [General settings](help:general-settings).

## Searching

If nothing is found, try fewer words or remove filters. Documents still in the Inbox, in the Trash or private to someone else are not searched. See [Searching with Research](help:search-and-research).

## Signing in

Wrong details and disabled accounts give the same message. After several failed attempts Kenny pauses sign-in for a while. If you forgot your password, ask an administrator to set a new one; see [Accounts and administration](help:accounts-and-administration).

## Kenny is not reachable

Kenny needs your server. When the server cannot be reached, the installed app shows a short offline notice, and your work on the server is not lost. Check your network and try again.

## Still stuck?

Administrators can look into the server log. The log contains counts and error types, never the content of your documents.
