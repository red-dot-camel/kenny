---
id: processing-and-ocr
title: Processing and OCR
category: processing
order: 1
summary: What Kenny does automatically after a scan or upload, and what OCR means.
keywords: ocr, text recognition, tesseract, mistral, ai, enhancement, deskew, blank page, analysis, proposal
related: review-documents, inbox-and-attention, troubleshooting, privacy-and-data
---

After a scan or upload, Kenny works through the document step by step. You do not need to do anything, and you can close the page: the job keeps running and continues even after Kenny restarts.

## What happens

1. **Enhancing the pages.** Kenny straightens slightly tilted pages and improves contrast. Blank pages from a two-sided scan are left out and shown struck through in the review. Kenny never crops pages automatically, and the original scans are kept.
2. **Reading the text (OCR).** *OCR* turns the picture of a page into searchable text. Kenny does this on your own server with Tesseract. An uploaded PDF that already has a usable text layer keeps it.
3. **Proposing details.** Kenny proposes a title, summary, date, correspondent, document type and tags, and checks each proposal against the text. Proposals that look doubtful are held back and shown to you.

Only one job is processed at a time. Others wait their turn and start by themselves. While AI work
runs, the job page says whether Kenny is preparing metadata or tag rules, waiting for the AI,
checking a reply, or retrying after a temporary problem. This status contains no document text.

## Optional online services

Depending on how your Kenny is set up, an AI service may read the text to propose the details and may also be used for text recognition. If it is not available, you can still fill in the details by hand. A retry shown on the job page is automatic and does not need a new action from you. Estimated costs are shown under *AI usage & limits*, and a daily limit protects against surprises; see [General settings](help:general-settings). What is sent where is explained in [Privacy and data handling](help:privacy-and-data).

## When it does not work

A job that cannot be processed is marked *Failed* and appears under *Needs attention*. Choose *Process again* to retry or *Discard* to remove it; see [Inbox and needs attention](help:inbox-and-attention). When the job is ready, [review it](help:review-documents).
