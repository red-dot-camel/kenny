# Help system

End-user help ships inside Kenny and works offline. It never reads documents or sends data anywhere.

- **Content:** Markdown files in `src/Kenny.Core/Help/Content/<language>/<id>.md` (`en` and `de`), embedded in `Kenny.Core`.
  The English file holds the front matter: `id` (equal to the file name, stable, used in `/help/<id>`),
  `title`, `category` (see `HelpCategories`), `order`, `summary`, and optionally `keywords`, `related`
  and `pages`. The German file repeats `id`, `title`, `summary` and optional `keywords`.
- **Page mapping:** `pages` lists the routes a topic explains, such as `/inbox, /inbox/*`. The exact path wins
  over a prefix. The header "?" button opens the topic of the current page in a dialog, so nothing entered is lost.
- **Links:** `[text](help:topic-id)` or an absolute path like `/settings`. Other links render as plain text.
  Only a small Markdown subset is supported (headings, lists, `>` notes, bold, italic, code, links); HTML is encoded.
- **Search:** `HelpCatalog.Search` matches all words in title, keywords, summary and text, ignoring case and diacritics.
- **Validation:** `HelpCatalog.Problems` reports duplicate ids, missing translations, unknown categories or related
  topics, invalid or duplicate page mappings and broken links. `HelpCatalogTests` fails on any problem.
- **Maintenance:** when a change affects a screen, workflow or label, update the topic in both languages.
  Use the terms from the UI strings. Add a topic only when no existing one fits.
