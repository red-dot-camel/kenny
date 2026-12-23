# Kenny: plan for a friendlier UI

**Status refresh · 22 December 2026:** Steps 1–4 and the review feedback in Step 3 are implemented.
Step 5 is partly still waiting on richer processing progress; Step 6 has independent archive documents but
still needs the final recent-filed presentation; Step 7 remains an optional polish backlog.

The redesign (decision 21, [design.md](design.md#look-and-feel)) gave Kenny his look. This plan covers how the screens work. It is ordered by what saves the most effort per document, since every document passes the review (decision 2). Each step is one branch, and the owner picks the order.

## Where it hurts today

The original hotspots below describe the redesign's starting point. They are retained as history for the
screen decisions; implemented items are marked in the steps rather than presented as current defects.

- **Review: fields and pages are far apart.** The fields are at the top and the enhanced pages and the OCR text sit far below them. Checking a date or an amount against the paper means scrolling back and forth or opening the PDF in another tab. The design asks for pages and fields side by side on a PC.
- **Values the checks held back need context.** They belong under the field they would fill, rather than in a separate table.
- **Saving is a background operation.** It needs visible progress and a clear recovery path if the file or browser version is stale.
- **Problems need to point to the repair.** Each problem that blocks *Accept* should identify its field and expose the reason there.
- **After *Accept*, the trail ends.** The original redesign had no archive view or recent-filed presentation. Independent
  document view and correction history now exist; the dedicated home presentation remains follow-up work.

## Steps

### 1. Review side by side (largest gain) — done

Implemented as described below; the tab for the proposal is called *AI checks*, and it also holds the tokens and cost. Details in [design.md](design.md#review-screen).

- On a PC, the review gets two columns: page preview on the left (large thumbnail, page switcher, zoom on click), fields on the right, both scrolling independently. On a phone they stack, fields first.
- The OCR texts and the AI's proposal move into tabs under the preview (*Pages*, *Mistral text*, *Tesseract text*, *AI proposal*) instead of a long page.
- The action bar (*Accept*, *Analyse again*, *Discard*) stays visible at the bottom of the fields column.

### 2. Suggestions where they belong

- **Implemented for held-back evidence:** a held-back value appears under its field as a suggestion with its quotation and reason, and a *Use* action. The separate table is gone.
- A field filled from a value the checks accepted gets a small tick ("found in the text") that shows the quotation on hover, so the user knows which values need a closer look.
- The correspondent field shows the match (*existing*, *new*, *unclear*) inside the field, and for *unclear*, the existing names to choose from.

### 3. Feedback and validation

- **Implemented:** a quiet "Saved" note after each save, "Saving…" while it runs and a recoverable inline failure. A revision conflict keeps the local edits and offers to reload the latest saved version.
- **Implemented:** problems that block *Accept* link to their field. The field gets a red border and the reason below it (`aria-invalid`, `aria-describedby`).
- **Implemented:** the title counter turns honey at 110 characters and brick above 128.
- Results of other commands (*Retry*, *Analyse again*) will appear as a short toast instead of shifting the page.
- **Implemented:** a keyboard review queue. <kbd>Ctrl</kbd>+<kbd>Enter</kbd> for *Accept & next*, <kbd>Alt</kbd>+<kbd>N</kbd> for *Skip* or, outside a review, *Review next*; the shortcuts are shown on the buttons, the queue bar shows *Review 2 of 5* and links to jobs needing recovery. A failed save, a stale draft or a problem keeps the review on screen. Details in [design.md](design.md#review-screen).

### 4. Hands-free scanning

- **Implemented:** on the platen, <kbd>Space</kbd> or <kbd>N</kbd> for *Next page*, <kbd>R</kbd> for *Rescan*, and <kbd>D</kbd> for *Done*. The buttons show the shortcuts and have at least 44 px high touch targets.
- **Implemented:** the saved page count updates as each page arrives. The newest image is shown large, earlier images are in a scrolling thumbnail strip, and a capture with no image preview has a link to the original.
- **Implemented:** the saved capture has its own receipt, separate from processing, and offers *Scan next document*. Home offers the remembered scanner and preset with an action named for its source; all supported choices remain in *Scan options*.
- Later: a soft sound and a short highlight when a page arrives (sound can be turned off), so the user can turn the next page without looking.

### 5. Clear progress while waiting

- Processing shows its steps as a small timeline (enhance, Tesseract, Mistral OCR, analyse), with a tick and the time taken for each finished step. Kenny already records these times.
- The browser tab title shows the state ("Ready for review – Kenny"), so a job in a background tab announces itself.

### 6. After *Accept*

- **Archive foundation implemented:** accepted jobs can be opened and corrected independently of their folders. The
  dedicated recent-filed home presentation remains follow-up work.
- **Implemented:** *Scan next document* remains available after *Accept*; it does not require waiting for or accepting the review.

(Written for the upload to Paperless, which went with decision 24; the Paperless link and the public Paperless address are void.)

### 7. Smaller polish

- Home: when there is one scanner with one available preset, a large *Scan* button at the top.
- Tag input as a combobox with chips: type to filter the vocabulary, <kbd>Enter</kbd> to add, <kbd>Backspace</kbd> to remove the last chip.
- Empty states with Kenny. **Implemented:** the empty inbox, Research without matches and page not found
  ([design.md](design.md#look-and-feel)). Open: no scanners configured, an empty history.
- Dark mode: the palette already has the tones for it. Only if the owner wants it.

## Owner decisions needed

1. The order of the steps. The suggested order is 1, 2, 3, then the rest.
2. Step 6: what *Recently filed* shows (title and date are available since decision 10).
3. Step 4: is a sound on page arrival wanted?

## Done in the redesign branch

- Name *Kenny* in the UI and the docs, the tagline, the portrait as logo, favicon and on the sign-in, processing, done and error screens.
- Tailwind CSS with the palette in [design.md](design.md#look-and-feel). Contrast checked to WCAG AA.
- A progress stepper on the job page (Scan, Process, Review, Done; *Upload* went with decision 24).
- Open jobs as clickable rows with a state badge. Scanners as cards with a status dot. The daily Mistral cost as a bar.
- Confirmations (*Discard*, *Analyse again*) as tinted inline panels. One primary button per screen.
- Reduced motion respected for the animated portrait.
- The banner *Prototype – scan test documents only* removed (owner, 2026-12-19).
