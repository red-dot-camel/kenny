# Kenny   /   Icon library
Extract the archive and open index.html. Search in English or German, filter by task or choose Original 89. Select an icon to download a file or copy code. All previews use local files.

## Choosing an icon
Keep one meaning per symbol within a screen. Start with these mappings.

| Action | Icon ID |
|---|---|
| Posteingang | inbox |
| Scannen | scan-line |
| Flachbett / Einzug | kenny-flatbed / kenny-feeder |
| Einseitig / beidseitig | kenny-single-side / kenny-duplex |
| Texterkennung | kenny-ocr |
| Leere Seiten überspringen | kenny-blank-skip |
| Zur Prüfung | kenny-review-tray |
| Dubletten prüfen | kenny-duplicate-check |
| Kontakte zusammenführen | kenny-contact-merge |
| Automatische Schlagwörter | kenny-auto-tag |
| Lokales Modell | kenny-local-model |
| Ablegen | archive |
| Recherche / Archiv durchsuchen | search / kenny-archive-search |
| Weitere Filter | sliders-horizontal |
| Einstellungen | settings |

## Integration
- The originals in icons/ use currentColor when inline. External SVG images can default to black. The petrol and ivory folders contain transparent 96 px PNGs for fixed-colour use.
- Copy system/kenny-icons.svg and system/kenny-icons.css to wwwroot/kenny/system. Load the stylesheet and place system/KennyIcon.razor in your shared components folder. The sample assumes a same-origin sprite and a correctly configured application base path. Use the complete icon ID from system/manifest.json.
- In an existing installation, the sprite keeps the old IDs and path. Invalidate cached copies when deploying. The original component remains compatible.
- Use 20 px in buttons, 24 px in navigation and at least 24 px for detailed workflow symbols. Set --k-icon-size on the component's parent. Leave room for a 44 px hit area. Keep a visible label on unfamiliar actions. Give icon-only buttons a translated accessible name. The sample component hides decorative SVGs from assistive technology.

    <button type="button" aria-label="Archiv durchsuchen">
        <KennyIcon Name="kenny-archive-search" />
    </button>

## Credits
The 16 kenny- symbols are custom workflow drawings. The other 344 use Lucide geometry with a 1.8-unit stroke. Retain icons/LICENSE.txt when redistributing the SVGs, sprite or PNG exports. The two type families in the offline catalogue include their OFL notices. The Blazor example has not been compiled against your project.
