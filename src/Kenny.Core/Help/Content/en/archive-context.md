---
id: archive-context
title: Archive context
category: settings
order: 3
summary: The vocabulary and rules Kenny uses to understand your documents, edited as one text.
keywords: context, vocabulary, rules, correspondents, document types, fields, json, omnom, advanced
related: tags, review-documents, general-settings
pages: /settings/archive-context
---

The *archive context* describes your household to Kenny: the people, correspondents, document types and custom fields that make up your archive, and the rules for filling them in. Kenny uses it when it proposes details and when it checks them.

This is an advanced page. It shows the complete context as one text file (JSON), compatible with OmNom. Most people never need to edit it. For tags there is a simpler page: [Tags](help:tags).

## Save and export

*Save and export* checks the whole text first. Only if it is valid, Kenny:

- starts to use the new vocabulary at once, and
- writes a copy for OmNom.

If a document type or field you removed is still used by a document, or the export location cannot be written, nothing is saved and the page tells you why.

## Good to know

- The first start imports the context once. After that, the copy in Kenny is the master; changing the file on the server has no effect.
- Everyone who uses this Kenny shares the context.
- The context holds names and numbers of your household. Keep it private; it is never written to the log.
- Documents that are already filed are not changed by a new context. Checks in reviews use the current context every time.
