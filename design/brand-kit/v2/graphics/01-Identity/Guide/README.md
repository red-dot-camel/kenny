# Kenny   /   Fetch that paper.
Open index.html after extracting the entire folder. Everything runs locally. The guide doubles as an asset picker. Click an illustration or icon to save its SVG.

## Product patch   /   ASP.NET Core & Blazor
1. Copy the Signature folder as brand, then copy mascots, fonts, app and system under wwwroot/kenny. Keep the font licenses and copy icons/LICENSE.txt alongside the sprite. Move KennyIcon.razor out of wwwroot into your shared components folder.
2. Load kenny/system/kenny.css after your styles. Apply class kenny to one test view. The sample uses the app base address and the same origin for its sprite. Merge the icons fragment into your existing PWA manifest, adjusting src relative to that manifest. Use app/kenny-180.png for apple-touch-icon and app/favicon.ico for older browsers.
3. Start with Posteingang. Link the lockup to your existing inbox route. Preserve the current scan handler, upload, document queue, selection, retries and keyboard focus. Example markup inside the view with its existing handler name substituted below.

    <button type="button" class="k-action" @onclick="StartScan">
        <KennyIcon Name="scan-line" /> Scannen
    </button>

4. Reuse the same controls on Recherche. Keep instant search and filters intact. On mobile keep one navigation bar and reserve bottom space for actions. In review, preserve edited fields when switching between Angaben and Dokument.
5. Check at 360, 768 and 1440 px, keyboard only, high contrast and 200% zoom. Test long German filenames, errors, empty states and offline behavior. The snippet is an integration example, uncompiled against your app.

## Asset notes
Use SVG first. For external images, standalone icons inherit their own default black. Inline them or use the sprite to inherit currentColor. The 89 interface glyphs are a curated Lucide subset with adjusted stroke width. Retain icons/LICENSE.txt. Fonts include their OFL notices. Mascot illustrations are vectorized artwork. 