# Access and private data

Kenny is a household service behind the [NAS HTTPS proxy](../operations/nas.md#reverse-proxy-and-https).
Keep it on the home network, not the public internet.
Authentication protects the shared inbox. Filed documents have a separate, narrower access policy.

## Sign-in and sessions

- **Accounts.** [AccountService](../../src/Kenny.Core/Access/AccountService.cs) uses Kenny's PostgreSQL
  accounts, not Paperless (decision 25). Usernames are unique ignoring case and retain the entered spelling:
  1–64 letters, digits or `._-@`. Jobs retain the initiating and reviewing usernames as text, including
  jobs that predate Kenny accounts.
- **Passwords.** ASP.NET Core Identity's `PasswordHasher` stores a salted PBKDF2 hash and supports
  rehashing on sign-in, without adopting Identity's full schema or UI. Passwords must be 12–256
  characters, not the username. Do not log, return or render passwords or hashes.
- **Sign-in.** Wrong password, unknown user and disabled account yield the same refusal. An unknown
  user still incurs a dummy hash check. [Throttling](../../src/Kenny.Core/Access/SignInThrottle.cs)
  blocks further attempts after 5 failures per username or 20 per client address in a rolling 15 minutes.
  Success clears only that username's count. Restarting clears the in-memory counters.
- **Session.** `kenny.session` is an ASP.NET Core Data Protection cookie with sliding expiry
  (`SignIn:SessionDays`, default 30), HttpOnly, SameSite=Lax and Secure for HTTPS requests.
  It carries account ID, username, display name, language, role and security stamp. Protect the
  [persistent key ring](../operations/nas.md#aspnet-core-data-protection-keys); persistence does not encrypt it at rest.
- **Revalidation.** [Cookie validation](../../src/Kenny.Web/Access/KennyClaims.cs) checks the current
  enabled account and stamp on requests. Password changes, resets, role changes and disabling invalidate
  earlier cookies. This does not immediately disconnect an open Blazor circuit. Changing one's own password
  requires the current password and renews this device's cookie. Open job and inbox views recheck access when
  account security changes. Display name and language changes do not
  end sessions.
- **Routes.** [The host](../../src/Kenny.Web/Program.cs) requires authentication by default. Sign-in,
  error pages, static assets, the PWA manifest/worker/offline shell and `/healthz` and `/readyz` are public.
  Sign-in returns only to local paths.
  The sign-out POST accepts expired sessions but requires antiforgery validation, as do scan creation
  and PDF upload.

## Progressive web app storage

The optional service worker has a public, explicit allowlist of four static resources: the branded
offline page and three PWA icons. It has no broad cache, no app-shell cache and no cache rule for
authenticated responses. Document and job endpoints continue to require authorization and their
private `no-store` policies are unchanged. Signing out therefore cannot leave document HTML, images,
thumbnails, OCR, search answers or account metadata in the PWA cache. The worker forwards navigation
to the server; only a failed network navigation or 502/503/504 gateway response receives the public
offline page.

The service-worker response is `no-cache, no-store`, JavaScript with `nosniff`, and scoped to the
origin root. Its build-specific cache name changes on a new release, and activation removes only
obsolete Kenny PWA caches. Existing tabs are not reloaded, including during uploads or editing.

Research keeps no results in the browser either. Its prerendered result page travels to the interactive
page inside the same `no-store` HTML response, compressed and encrypted with Data Protection, and is
discarded once read; a reconnected circuit searches again. Thumbnails stay `private, no-store`: caching
them would save little on a household network (#252) but leave private images in the browser cache
after signing out. The prerendered inbox (job rows without history, except on
*Filing history*) is handed over the same way, so the interactive badge, strip and list do not blank.
Ask Kenny uses the same protected handoff for indexing status or the visible scope summary, not for
selected document IDs or the conversation. The summary cannot authorize a question; the circuit reloads the workspace.

## Administration

Bootstrap the first administrator or recover a lost admin password from the trusted command line,
not an anonymous web route. `accounts add <username> [--admin] [--name "…"] [--language en|de]`,
`accounts set-password <username>` and `accounts list` run after the database startup check and exit.
Supply passwords twice through the hidden prompt or redirected input, never as arguments. See the
[workstation](../development.md#sign-in) and [container](../operations/nas.md#first-installation) commands.

*Settings → Accounts* checks the admin role on the page and in the service. Admins can create accounts,
reset passwords and change other users' roles or enabled state, not disable or demote themselves.
General, scanner, tag and archive-context settings are shared. **AI settings, Export & import, Garbage collection and Development
are admin-only**, including the [irreversible reset](../design.md#development-document-reset).
The name *Development* does not restrict that reset to a development environment.

## Archive access

The inbox and job files require a current enabled account. Jobs without a known filed association are shared.
For associated documents, job listings and file routes check the known document links, the job's document ID and
the scan source key against the same visibility rule. A permanently deleted scan source or a job marked during
collection as linked to a deleted document is inaccessible. Links to other source kinds that were already deleted
before this marker existed cannot be reconstructed; this and in-flight access changes are
tracked in [#419](https://github.com/red-dot-camel/kenny/issues/419) and are not proven safe.
Interactive review reads and draft saves, including Skip, take the draft gate and lock the current account, job and
associated documents before rechecking access. Acceptance holds those locks through filing and the final job update;
if filing commits but the update fails, retry recovers that filing. Scan, restart and discard commands recheck access
when they change the job; discard also rechecks after stopping ongoing work and stops work started in the meantime.
Processing checks the locked job state before starting, so a concurrently discarded job is not processed.
Tagging is authorized before it starts.
Work already started can finish after access changes. New filings lock their associated jobs before committing.
Job file requests hold shared account, job and associated-document locks until the file is opened or thumbnail created,
then release them before sending the response. A response already opened while authorized can finish after access is
revoked; a new request is checked again. Slow clients do not hold these database locks during delivery.
For filed content,
[DocumentReader](../../src/Kenny.Core/Documents/DocumentReader.cs) checks the current enabled
account, security stamp and owner or household visibility. Newly filed scans, uploads and Paperless imports default
to household visibility; the reviewer can explicitly file an individual new document as private. Portable restore
uses the archived value unchanged. Only the owner can later change normal document visibility. An administrator-only
Development migration can broaden every current document, including trashed documents, after typed confirmation.
Being an administrator grants no read override in Kenny, with one deliberate exception:
an [export](#exports) contains the documents of every account. Missing, inaccessible and trashed documents
are indistinguishable to the reader. Apply this scope to assets, search, research selections
and evidence, and maintenance. Knowing an ID or SHA-256 is not authorization.
The [word list of the search](../design.md#classic-archive-search) contains words from every account's documents. Use it only to look up documents that
the caller may see; never show, suggest or log an entry. Search text and passages are not logged.

Private job folders contain source pages, working text, provider replies and review drafts.
Acceptance retains the job and stores reviewed metadata, text and evidence in PostgreSQL with
references to [immutable archive assets](../design.md#archive-blob-storage). Discarding a job
does not delete an uploaded original from the blob store. Document owners and current administrators can trash
documents; only the owner can restore them. This does not broaden the normal read policy. [Permanent
collection](../design.md#trash-and-garbage-collection) is separate. Visibility mutations use the
same owner boundary, increment the document revision and write an actor/action/time before/after record without
changing metadata, ownership, bytes or OCR text.
Copies may remain in other jobs, shared blobs, exports and backups.

## Exports

A [portable export](../portable-archive.md) holds every private document, its text and its history, **unencrypted**. Like the
[NAS backup](../operations/nas.md#backup-and-restore), it is therefore as sensitive as the whole archive. Only administrators
can create, download, upload or restore one; every step checks the current account, not only the session. The page says what
the file contains. Kenny keeps it in a private folder outside the web root, logs the account ID and export ID of each
download, and deletes the file after three days.

An export never contains password hashes, security stamps, keys or tokens. A restore creates missing accounts without a
usable password and never grants the administrator role, so an archive cannot give anyone access. Uploaded archives are
[untrusted input](../portable-archive.md#how-it-works). Matching checksums show that an archive is undamaged, not who made it:
restore only files you trust, because their documents, rules and settings take effect. An original that could run scripts,
such as a web page, is offered as a download and never opened inside Kenny.

## External requests

| Integration | Data and boundary |
| --- | --- |
| Scanner | eSCL over the configured HTTP or HTTPS connection. Kenny disables redirects and checks the returned job location. |
| Watched folder | Optional local or NAS-mounted folder. It is not a web endpoint and not part of Kenny's private data volume. Anyone with write access to the share can submit a PDF as any configured account by choosing that subfolder, so the SMB/SFTP/NFS access boundary must be trusted. Kenny reads only regular files in the root or one account-named level, refuses links and never writes paths or names to logs. |
| Mistral OCR | The enhanced PDF when the configured [OCR policy](../design.md#ocr) permits it. Chat retention assurances do not establish OCR retention. |
| Task chat | Metadata and tagging use document text and relevant context, rules or examples. Tag trials can send sampled content. Ask Kenny sends the question, follow-up conversation, and scoped page or passage text with document titles and dates, document and page IDs, and page numbers. Its conversation is held only in the current browser tab, not persisted by Kenny. |
| Embeddings | [Background indexing](../design.md#hybrid-archive-retrieval) can send titles, summaries and page text without a user opening search. Hybrid retrieval can also send query text. Selecting local OCR does not disable these requests or chat. |
| Paperless | Optional read-only [development import](../design.md#development-paperless) against an independent export. No upload or authentication fallback. Exports can contain credentials as well as documents. |

In **Local model** mode, configure only a trusted OpenAI-compatible server on the private network.
Plain HTTP exposes requests to that network; use HTTPS where available. Kenny does not use a proxy,
follow redirects, send a cloud credential, or switch to hosted AI when the server fails. Cloud
embeddings are off in this mode. Separately configured remote OCR still follows its own retention
and spending policy. Kenny cannot tell whether the self-hosted server forwards requests elsewhere.

Opening the **Privacy & AI Center** or drafting a provider change sends no provider requests.
The signed-in overview does not expose endpoint addresses or credentials. Only a current administrator
can apply a reviewed provider change or run an explicit, budgeted synthetic chat check. Both activation
and restoring the deployment mode reject a change that would implicitly enable remote OCR.
The browser tab may retain only the synthetic check outcome and an opaque configuration revision
until the tab closes. No address, credential, provider response or archive content is stored with it.

## Secrets and diagnostics

Configure paths, not secret values. Keep keys, passwords, tokens, the real context and exports
outside Git and images. Use [private development files](../development.md#private-files) or
[production mounts](../operations/nas.md#storage-and-secrets). The database context and its
mode-600 export both contain private names and rules. Tests use synthetic data only.

Administrators can also set a write-only Mistral key in the Privacy & AI Center over the trusted HTTPS
connection. Kenny stores only its Data Protection ciphertext in PostgreSQL and binds its use to the
configured official Mistral HTTPS host. Mistral clients do not follow redirects. This is not a
retention or regional compliance check. Protect the database and [key ring](../operations/nas.md#aspnet-core-data-protection-keys)
together; if the key ring is lost, replace the saved API key. The saved AI mode, local connection
settings, and credential are not included in portable exports.

Log job/account IDs, counts, durations, status codes, usage and estimated costs. Report unexpected
failures by exception type, not potentially sensitive messages. Never include usernames, document
content, OCR, prompts, quotations, reasoning, provider replies or credentials. AI task records
keep IDs, versions, models, target names and decisions, not the request or answer. EF sensitive-data
logging is off; SQL, exceptions and framework diagnostics can still expose private data. Treat
[production logs](../operations/nas.md#logs), development traces and dumps as private.
