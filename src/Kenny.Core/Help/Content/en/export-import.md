---
id: export-import
title: Export, import and backup
category: data
order: 1
summary: Save all of Kenny in one ZIP file and restore it into a new, empty Kenny.
keywords: export, import, backup, restore, zip, move, migrate, portable, archive file, download
related: privacy-and-data, accounts-and-administration, empty-trash
pages: /settings/export-import
---

*Settings → Export & import* is for administrators. It saves a complete Kenny in one ZIP file and restores it into a new one. Use it to move to another server or to keep a copy for years.

> The file contains the **private documents of every account** and is **not encrypted**. Anyone who has it can read everything. Keep it on an encrypted disk and delete copies you no longer need.

## Export

Choose *Export everything*. Kenny keeps working while it exports and you may leave the page. When the export is ready, the page shows what it contains. Choose *Download*. Kenny deletes its own copy after a few days, or earlier with *Delete from this server*.

The file includes the original documents, recognized text, details and tags, corrections, scans that are not filed yet, and settings. It does not include passwords.

## Import

1. Set up a new Kenny and sign in as an administrator, using the same username you had before.
2. Open *Export & import*, choose the file and wait for the upload. If the connection drops, choose the same file again to continue.
3. Kenny checks the whole file and shows what it contains. Nothing has changed yet.
4. Confirm with *Restore*. Do not scan or upload anything until it is finished.
5. Set new passwords for the other people under *Settings → Accounts*.

An import works only while Kenny is still **empty**. Kenny never merges an export into existing documents and never replaces them. The settings, tags and saved Research views in the file replace the ones in the new Kenny.

## Not a server backup

An export is not a backup of the server itself, with its keys and passwords. Whoever runs your server should back that up separately. Keep both.

The administrator's [read-only archive integrity check](help:maintenance) compares the live records with files in Kenny's data folders. It does not inspect a backup or prove that one can be restored. Rehearse a restore separately.
