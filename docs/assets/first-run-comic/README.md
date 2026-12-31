# Kenny — first-run comic asset package

Six-panel welcome comic, *Kenny and the Paper Mountain* / *Kenny und der Papierberg*.

Open `preview.html` to switch between German and English artwork, the blank master and a configurable HTML speech-overlay demonstration. The preview has no remote dependencies, uses locally bundled WebP assets, and reflows panels from a desktop 3×2 strip to two or one column on narrow screens.

## Files

- `artwork/masters/kenny-first-run-de.png` — German finished comic
- `artwork/masters/kenny-first-run-en.png` — English finished comic
- `artwork/masters/kenny-first-run-blank.png` — master with empty speech bubbles
- `artwork/web/` — WebP-compressed versions of all three, at original dimensions
- `localization/de.json` and `localization/en.json` — speech text, scene descriptions, and CTA strings
- `localization/layout.json` — source-pixel panel bounds and approximate speech-safe boxes
- `preview.html` — offline design reference, not production components

All master images are 1672 × 941 px (approximately 16:9). The German and blank editions are image-generated edits of the English original, not pixel-identical copies; minor illustration differences are possible. The text-overlay demo uses system fonts rather than the original comic hand-lettering.

## GitHub Copilot handoff

1. Put the approved WebP assets under Kenny's existing static asset directory. Use locally hosted assets only. Preserve PNG masters for future design work.
2. Select the German or English finished strip based on the existing UI culture. The blank master and the localization manifest enable future locales without regenerating the art.
3. For desktop, display the landscape strip contained at its aspect ratio; size it using both the available width and height so the page title and a real, accessible CTA can fit the typical viewport. Do not stretch, crop off bubbles, or bake the CTA into the art.
4. For narrow/mobile displays, reflow the six panels in reading order. Panel cutouts can be rendered as CSS sprite regions from the same image (see the preview and layout manifest), without physically cropping files.
5. For dynamic speech, place accessible, localized HTML text within the safe rectangles relative to the relevant panel; adapt font size and line wrapping with visual tests for each locale. Follow Kenny's normal localization strategy instead of adding a second localization framework.
6. In the baked-image mode, provide equivalent localized transcripts/alt text containing each scene and its dialogue. Use meaningful button labels and support keyboard navigation; do not make a whole comic image a clickable control.
7. The actual CTA should be **Kenny einrichten** / **Let's set up Kenny**, entering the guided Privacy & AI Center onboarding experience. Viewing the comic must not activate any AI provider, initiate external data transfer, or change settings.
8. Keep the welcome screen skippable and ensure first-run completion follows Kenny's existing onboarding persistence/authorization rules. Existing installations must not be forced into onboarding.

The comic establishes informed choice; the next step must explain actual supported capabilities, processing locations and data flows, cloud OCR separately, costs and privacy disclosures, followed by explicit confirmation.

## Validation

PNG/WebP dimensions and ZIP integrity are verified. Baked German wording was visually checked. The dynamic preview is an implementation aid; final browser-rendered layout validation and locale-specific font fitting are required in Kenny.
