---
id: watched-folder
title: Watched folder
category: settings
order: 3
summary: Bring PDFs from a scanner or computer into Kenny through a shared network folder.
keywords: watched folder, network folder, nas, smb, scan to folder, pdf, intake
related: scan-and-upload, scanner-settings, troubleshooting
pages: /settings/watched-folder
---

The watched folder is an optional way into Kenny for devices that cannot use AirScan. The server administrator mounts a network folder into Kenny; it is not configured in the browser.

## Add a document

Save one PDF per document. Files in a subfolder named after a Kenny account are assigned to that account. A file at the root uses the configured default account.

Kenny waits until a file has stopped changing before it takes it. The file moves through `.processing` and then `processed`; rejected files stay in `failed`. Temporary and hidden files are ignored.

## Review

Every PDF enters the normal *Inbox* and still needs a person to review it before it is filed. A file in the share is not filed automatically.

The settings status shows only counts and the last check, not file names. If the folder is unavailable, check its mount and permissions or contact the server administrator.
