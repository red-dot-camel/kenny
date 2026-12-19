# Kenny: plan for a friendlier UI

The redesign (decision 21, [design.md](design.md#look-and-feel)) gave Kenny his look. This plan covers how the screens work. It is ordered by what saves the most effort per document, since every document passes the review (decision 2). Each step is one branch, and the owner picks the order.

## Where it hurts today

- **Review: fields and pages are far apart.** The fields are at the top and the enhanced pages and the OCR text sit far below them. Checking a date or an amount against the paper means scrolling back and forth or opening the PDF in another tab. The design asks for pages and fields side by side on a PC.
- **Values the checks held back are hard to use.** They sit in a separate table under the form, away from the field they belong to.
- **Saving is invisible.** Every change is saved when the field loses focus, but nothing confirms it. That makes people hesitate to leave the page.
- **Problems are hard to act on.** Problems that block the upload are listed above the buttons but don't point to their field, and the field doesn't show that it is wrong.
- **Scanning page by page needs the mouse.** The user stands at the glass, turns a page and has to click *Next page* each time.
- **After the upload, the trail ends.** *Done* names the Paperless document ID but doesn't link to it, and the home page doesn't show what was filed recently.

## Steps

### 1. Review side by side (largest gain) — done

Implemented as described below; the tab for the proposal is called *AI checks*, and it also holds the tokens and cost. Details in [design.md](design.md#review-screen).

- On a PC, the review gets two columns: page preview on the left (large thumbnail, page switcher, zoom on click), fields on the right, both scrolling independently. On a phone they stack, fields first.
- The OCR texts and the AI's proposal move into tabs under the preview (*Pages*, *Mistral text*, *Tesseract text*, *AI proposal*) instead of a long page.
- The action bar (*Upload to Paperless*, *Analyse again*, *Discard*) stays visible at the bottom of the fields column.

### 2. Suggestions where they belong

- A held-back value appears under its own field as a suggestion chip: "Checks held back: 2026-12-01 · *Use*", with the quotation on hover. The separate table goes away.
- A field filled from a value the checks accepted gets a small tick ("found in the text") that shows the quotation on hover, so the user knows which values need a closer look.
- The correspondent field shows the match (*existing*, *new*, *unclear*) inside the field, and for *unclear*, the existing names to choose from.

### 3. Feedback and validation

- A quiet "Saved" note with a tick after each save, and "Saving…" while it runs. If saving fails, a clear message.
- Problems that block the upload link to their field. The field gets a red border and the reason under it (`aria-invalid`, `aria-describedby`).
- The title counter turns honey at 110 characters and brick above 128.
- Results of commands (*Retry*, *Analyse again*) appear as a short toast instead of shifting the page.

### 4. Hands-free scanning

- Keyboard shortcuts on the scanning screen: <kbd>Space</kbd> or <kbd>N</kbd> for *Next page*, <kbd>R</kbd> for *Rescan*, <kbd>D</kbd> for *Done*, shown on the buttons.
- A soft sound and a short highlight when a page arrives (sound can be turned off), so the user can turn the next page without looking.
- The newest page is shown large and the earlier ones as a strip of thumbnails.

### 5. Clear progress while waiting

- Processing shows its steps as a small timeline (enhance, Tesseract, Mistral OCR, analyse), with a tick and the time taken for each finished step. Kenny already records these times.
- The browser tab title shows the state ("Ready for review – Kenny"), so a job in a background tab announces itself.

### 6. After the upload

- *Done* links to the document in Paperless. This needs the Paperless address as the user sees it, a new setting next to `Paperless:Url`, which may be an internal address.
- The home page gets *Recently filed*: the user's last jobs from the metadata rows Kenny keeps after *Done* (title is not kept, so the link and date only, unless the owner decides to keep the title).
- *Fetch the next paper* starts a scan with the same scanner and preset directly.

### 7. Smaller polish

- Home: when there is one scanner with one available preset, a large *Scan* button at the top.
- Tag input as a combobox with chips: type to filter the vocabulary, <kbd>Enter</kbd> to add, <kbd>Backspace</kbd> to remove the last chip.
- Empty states with Kenny: no open jobs ("All papers fetched!"), no scanners configured.
- Dark mode: the palette already has the tones for it. Only if the owner wants it.

## Owner decisions needed

1. The order of the steps. The suggested order is 1, 2, 3, then the rest.
2. Step 6: a setting for the public Paperless address, and whether *Recently filed* may keep the document title (today `Done` keeps no content).
3. Step 4: is a sound on page arrival wanted?

## Done in the redesign branch

- Name *Kenny* in the UI and the docs, the tagline, the portrait as logo, favicon and on the sign-in, processing, done and error screens.
- Tailwind CSS with the palette in [design.md](design.md#look-and-feel). Contrast checked to WCAG AA.
- A progress stepper on the job page (Scan, Process, Review, Upload, Done).
- Open jobs as clickable rows with a state badge. Scanners as cards with a status dot. The daily Mistral cost as a bar.
- Confirmations (*Discard*, *Analyse again*) as tinted inline panels. One primary button per screen.
- Reduced motion respected for the animated portrait.
- The banner *Prototype – scan test documents only* removed (owner, 2026-12-19).
