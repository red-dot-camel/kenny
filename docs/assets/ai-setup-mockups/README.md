# Kenny — AI setup and data sovereignty

Open `index.html` in a browser to switch between all three interactive design variants:

- `entscheidungskarten.html` — provider decision cards, data flow, consequences, configuration and explicit confirmation.
- `gefuehrte-einrichtung.html` — first-run experience, no pre-selected provider; select, configure, then confirm.
- `datenschutz-cockpit.html` — scalable provider catalog and transparent detail view for ongoing administration.

All designs share the same local CSS and JavaScript in `assets/ui/`, plus the original provider assets in `assets/providers/`. No online resource or network connection is required by these previews. No settings are persisted and no API connection is attempted. Do not enter real credentials.

## Handoff for GitHub Copilot

Use the mockups as UX reference, not as production application code. Integrate with Kenny's existing frontend components and theme. Preserve settings authorization and server-side validation. Reuse the provider-selection and confirmation components for first-run setup and settings. Populate actual capability, processing destination, connection state, data-retention verification and usage-cost settings from real configuration; do not infer them from brand or selected provider. Distinguish OCR, enrichment, embeddings and chat when available. Do not silently change OCR settings or enable cloud requests on selection. A local Ollama endpoint is not a guarantee of local processing unless cloud forwarding is disabled. A Mistral ZDR claim must be verified for the relevant account and endpoint. Lumo remains a planned Kenny integration.

Save only following explicit confirmation. No AI is a valid, supported choice with ordinary document management and conventional search, but without generative AI answers or enrichment suggestions. Verify actual feature availability in the codebase.

## Provider assets

All logos are preserved as supplied/downloaded, not redrawn. Refer to them as third-party trademarks and use only for provider identification. Do not imply partnership or endorsement. Confirm brand permissions for distribution before shipping; bundle approved assets locally rather than make requests to external brand CDNs.

| Asset | Source | Status |
| --- | --- | --- |
| Mistral-Lockup-Gradient-RGB.webp | User-provided Mistral brand asset | Approval to be obtained by project owner |
| Mistral-Lockup-Gradient-inverted-RGB.webp | User-provided Mistral brand asset | Same |
| Mistral-Icon-Gradient-RGB.png | User-provided Mistral brand asset | Same |
| ollama-logo.svg | https://github.com/ollama/ollama/blob/main/docs/ollama-logo.svg | Original repository asset, trademark clearance separate from repository code license |
| lumo-ai-lockup.svg | Current logo used on https://proton.me/lumo (Lumo 2.0 trademark lockup, light variant) | Original Proton web asset; check app integration permissions |
| Lucide icons | Local Lucide package; see assets/ui/LUCIDE-LICENSE.txt | Used for interface icons |

Proton's brand kit: https://proton.me/media/kit (available for media use with reference back to proton.me; confirm applicability to an application UI). The Lumo lockup is the official logo displayed on the current product site, not a reconstruction; the complete media ZIP was not included.

## Validation

SVG files parsed successfully and checked for script/event attributes and external hrefs. JavaScript syntax checked. These are interactive HTML mockups, not static screenshots. Browser-rendered layout validation could not be completed in the current execution environment.
