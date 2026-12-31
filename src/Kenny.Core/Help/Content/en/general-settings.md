---
id: general-settings
title: General settings
category: settings
order: 1
summary: Date format, daily AI spending limit, how long empty jobs are kept and how long you stay signed in.
keywords: settings, date format, time format, limit, budget, cost, usage, retention, session, default, about, version
related: scanner-settings, tags, accounts-and-administration, processing-and-ocr
pages: /settings, /settings/about, /settings/ai, /privacy-ai, /privacy-ai/providers, /privacy-ai/recognition, /privacy-ai/usage, /privacy-ai/setup
---

*Settings* (in the account menu) collects everything you can change while Kenny runs. Changes apply at once, for everyone who uses this Kenny.

## General

- **Date format and time format** control how dates appear. A live example shows the result.
- **Keep abandoned empty jobs** sets how long untouched, empty jobs stay in the Inbox. Scanned pages and saved drafts never expire.
- **Stay signed in** sets for how many days after your last visit you stay signed in.

Every setting shows whether it is at its default. Use *Use the default* to go back to it. A value left at its default follows the configuration of the server; a value you saved wins over it.

## Other settings pages

Under *Archive setup* you'll find [Scanners](help:scanner-settings), [Tags](help:tags) and [Archive context](help:archive-context). Under *Administration*, administrators can [manage accounts](help:accounts-and-administration), [export and import](help:export-import), [empty the Trash](help:empty-trash) and open [development tools](help:development-tools). Change your own name, language and password under *My account* instead.

## About

*About* shows when this version of Kenny was built and its exact version, which is useful when you ask for help.

## Not changeable here

Server addresses, file locations and the remote OCR policy are set by whoever runs the server.

## AI settings

Open **Privacy & AI Center** in the account menu. **AI usage & limits** shows today's estimated spend and lets you change the daily limit. A budgeted request that would exceed this limit is not sent.

The **Overview** shows which AI and text recognition are in use and where your data can go. **Provider** compares the choices; picking a card only explains it. Administrators can start the **guided setup** at any time, and Kenny suggests it until an AI choice is saved: a short comic, then choose, understand, configure, review and confirm. Opening it changes nothing.

Administrators can choose **Mistral**, **Local model**, or **No AI** and review the change before applying it. With No AI, Kenny keeps local text recognition and full-text search; enter the document details yourself. Requests already sent can finish. For Mistral, enter an API key to set or replace it. Leave the key field blank to keep the saved key or use the configured key file. Kenny never displays the saved key.

For **Local model**, enter the OpenAI-compatible server's URL and model ID. Use a private or loopback IP address and the `/v1/` path. Kenny connects from its own server or container, not from your browser. Cloud embeddings are off, and Kenny does not switch to a hosted model when the local server fails. Any remote text recognition configured separately stays on.

*Use deployment mode* restores the server's chosen mode without removing the saved key or local model settings. Kenny blocks a change that would implicitly enable remote OCR. Portable exports leave out these connection settings and the AI mode.

After saving, select *Check connection* to test chat with the active model and key. The overview in the same tab shows the outcome and indicates if the settings have changed since that check. The check sends one short test message, not document text. Hosted providers may charge for it, within the daily spending limit.
