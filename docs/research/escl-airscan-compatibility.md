# eSCL (AirScan) compatibility research

Research for [issue #322](https://github.com/red-dot-camel/kenny/issues/322), as of 2026-12-28. It records how scanners of
different manufacturers behave over eSCL, how other clients cope, and where Kenny falls short. It is input for the
implementation; the [design](../design.md#scanning-escl) stays the source for what Kenny does.

**Baseline:** Kenny at [`c249d45`](https://github.com/red-dot-camel/kenny/tree/c249d45500af99b0f37c9e0b5e287aee877f4252),
the head of the [HP ADF fix](https://github.com/red-dot-camel/kenny/pull/321) (not merged at the time of writing).

## How much to trust this

| Level | Meaning |
| --- | --- |
| **Verified** | Observed by Kenny on a real device. Only the HP LaserJet Pro MFP 3102fdw. |
| **Client code** | A shipped client carries a workaround for it. Strong evidence, but firmware may have changed. |
| **Field report** | One or a few users reported it in an issue tracker. Treat as a hypothesis to test. |
| **Inference** | Concluded from code or specifications, not observed. |

Limits of this research:

- The [Mopria eSCL specification](https://mopria.org/spec-download) was **not** read: the download needs acceptance of a
  licence, which is the owner's decision. Protocol statements come from client code and field reports.
- Brother's troubleshooting and specification pages were read directly. An Epson support page refused fetching
  (HTTP 403), so the statement about it comes from a search index excerpt.
- No new device test and no packet capture was made. The search was broad, not exhaustive.

## Brother ADS-4300N (ordered)

An 80-sheet, duplex, sheet-fed document scanner with **no flatbed**, wired LAN and USB.

| Question | Finding | Level |
| --- | --- | --- |
| Does it speak eSCL? | Yes. Brother's [user guide](https://support.brother.com/g/s/id/htmldoc/ads/cv_ads4300n/use/html/GUID-878F83FC-157A-491F-AF02-BF6EAD44B86D_1.html?c=us&lang=en&prod=ads4700w_us_eu_as) documents *AirPrint Scanning*; the [sane-airscan table](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/README.md) lists eSCL *Yes*. The indexed [specification](https://support.brother.com/g/b/spec.aspx?c=us&lang=en&prod=ads4300n_all) names only *Web Services (Scan)* and HTTP/HTTPS. | Vendor, field report |
| Device setting | *Network → Protocol → AirPrint Scanning* must be enabled in Web Based Management. The default password is on a label on the device. | Vendor |
| Do scan jobs need HTTPS? | Unknown for this model. On the [ADS-1800W](https://github.com/strausmann/paperless-scan-bridge/issues/118), `POST ScanJobs` works only over HTTPS (`404` over HTTP) while capabilities answer on both. | Field report (sibling) |
| Certificate | Self-signed on [DS-940DW and ADS-4700W](https://github.com/LeoKlaus/Paperparrot/issues/168). | Field report (sibling) |
| Job `Location` | Relative on [ADS-4700W](https://github.com/cyanfish/naps2/issues/266); Kenny resolves a path-absolute one correctly. A path without a leading slash would lose `/eSCL`. | Field report (sibling) |
| Premature `404` in the feeder | Brother MFC devices return `404` when the next page is requested [too soon](https://github.com/alexpevzner/sane-airscan/issues/39). sane-airscan delays for **all** models starting with `Brother `. | Client code |
| Formats | The ADS-1800W and ADS-4700W return JPEG even when PDF is requested. | Field report (sibling) |
| Default scan area | US Letter on the ADS-1800W if no region is sent; Kenny always sends A4. | Field report (sibling) |
| Empty feeder | ADS-1800W answers `409` to `POST ScanJobs`; Kenny checks `AdfState` first. | Field report (sibling) |
| Extra capabilities | ADS-1800W advertises `AutoColorDetection`, `AutoCrop`, `BlankPageDetection`, `MultipickDetection`. | Field report (sibling) |

**Risk:** if the ADS-4300N needs HTTPS with its own certificate, Kenny cannot scan with it today. The check in
*Settings → Scanners* would succeed over HTTP and every scan would fail as *refused*
([trusted certificates only](../design.md#scanners-and-capabilities)). Importing a trusted certificate into the scanner
might work around it; this is untested.

### Device check, to run when it arrives

Run it within the return window, on the scanner's network. Use **blank or synthetic sheets only**. Keep the raw
capability files private; they identify the device.

```bash
read -r -p 'Scanner IP: ' IP
cd "$(mktemp -d)"
cat > settings.xml <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<scan:ScanSettings xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
  <pwg:Version>2.63</pwg:Version>
  <pwg:ScanRegions><pwg:ScanRegion>
    <pwg:ContentRegionUnits>escl:ThreeHundredthsOfInches</pwg:ContentRegionUnits>
    <pwg:XOffset>0</pwg:XOffset><pwg:YOffset>0</pwg:YOffset>
    <pwg:Width>2480</pwg:Width><pwg:Height>3508</pwg:Height>
  </pwg:ScanRegion></pwg:ScanRegions>
  <pwg:InputSource>Feeder</pwg:InputSource>
  <pwg:DocumentFormat>image/jpeg</pwg:DocumentFormat>
  <scan:ColorMode>RGB24</scan:ColorMode>
  <scan:XResolution>300</scan:XResolution>
  <scan:YResolution>300</scan:YResolution>
  <scan:Duplex>true</scan:Duplex>
</scan:ScanSettings>
EOF

# 1. Capabilities over both schemes; the sanitized copy is safe to use as a fixture after a manual look.
for s in http https; do
  curl -sk -o "caps-$s.xml" -w "$s capabilities: %{http_code}\n" "$s://$IP/eSCL/ScannerCapabilities"
done
caps=caps-https.xml; [ -s "$caps" ] || caps=caps-http.xml
sed -E 's#<([a-z]+:)?(SerialNumber|UUID|AdminURI|IconURI)>[^<]*</[^>]*>##g' "$caps" > caps-sanitized.xml

# 2. One duplex job. Load three sheets, run with s=http, reload, run again with s=https.
s=http
location=$(curl -sk -D headers.txt -o /dev/null -X POST "$s://$IP/eSCL/ScanJobs" \
  -H 'Content-Type: text/xml' --data-binary @settings.xml
  awk 'tolower($1)=="location:"{print $2}' headers.txt | tr -d '\r')
head -1 headers.txt; echo "Location: $location"
if [ -n "$location" ]; then
  job="$s://$IP$(echo "$location" | sed -E 's#^https?://[^/]+##')"
  n=1
  while :; do
    code=$(curl -sk -o "page-$s-$n.jpg" -w '%{http_code}' "$job/NextDocument")
    echo "page request $n: $code"
    case $code in 200) n=$((n+1)) ;; 503) ;; *) break ;; esac
    sleep 1
  done
  rm -f "page-$s-$n.jpg"
  curl -sk "$s://$IP/eSCL/ScannerStatus" | grep -oE '(AdfState|ImagesCompleted|ImagesToTransfer|JobState)>[^<]+'
  curl -sk -o /dev/null -w 'delete: %{http_code}\n' -X DELETE "$job"
fi
echo "Results in $PWD"
```

Record: status codes per scheme, the form of `Location`, pages received against sheets loaded, page order and
orientation, and whether repeating step 2 **without** `sleep 1` loses pages.

## Manufacturers

"Listed eSCL" counts devices in the community-maintained
[sane-airscan table](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/README.md):
those marked as working over eSCL, out of all listed for the vendor. The rest are WSD-only or untested over eSCL, and
some *Yes* entries are USB devices reached through IPP-over-USB, which Kenny cannot use.

| Manufacturer | Listed eSCL | Behaviour to handle (see the catalogue) | Kenny today |
| --- | --- | --- | --- |
| HP | 54 of 59 | DNL JPEG, generic `Content-Type`, `Host: localhost`, wrong host in `Location`, many `503` at high resolution | **Verified** on 3102fdw only |
| Canon | 38 of 48 | Advertised resolution too high, jam reported for empty feeder | Unknown |
| Brother | 14 of 32 | Premature `404`, HTTPS, relative `Location`, JPEG only; many older models lack eSCL | Unknown, see above |
| Epson | 14 of 25 | `Host` header needs the port | Unknown |
| Lexmark | 5 of 6 | May lower resolution when short of memory | Unknown |
| Xerox | 5 of 8 | Retry on `404`/`410`, broken IPv6 `Location`, jam reported for empty feeder | Unknown |
| Kyocera | 4 of 7 | Connection reuse, truncated TLS response, job must be deleted, own `AdfState` | Unknown |
| Pantum | 2 of 2 | Returns other formats than requested | Unknown |
| Ricoh (MFP) | 1 of 2 | Needs `ScannerStatus` between job start and first page | Unknown |
| Sharp | 1 of 1 | None found | Unknown |
| OKI | 1 of 4 | None found | Unknown |
| Samsung, Dell, Panasonic | 0 of 10 | Listed models are WSD-only | Likely no eSCL |
| Konica Minolta, Toshiba, Fujifilm | not listed | None found. They are on the [Mopria certified list](https://mopria.org/certified-products), which does not say whether a product scans | Unknown |

### Dedicated document scanners

These differ a lot from multifunction printers, and many do not speak eSCL at all.

| Device or family | eSCL | Level |
| --- | --- | --- |
| Brother ADS-4300N, ADS-4700W, ADS-1800W | Yes | Field reports |
| Brother ADS-2700W | No | sane-airscan table |
| Brother ADS-2600W | [Duplex fails in sane-airscan](https://github.com/alexpevzner/sane-airscan/issues/403), protocol not confirmed | Field report |
| Brother DS-940DW | Yes, with problems | Field report |
| Epson DS-800WN | Yes (*Using AirPrint* in the [user guide](https://download4.epson.biz/sec_pubs/ds-800wn/useg/en/GUID-4A1C49D7-6170-4A57-8423-F706870EBCFB.htm)) | Vendor |
| Epson ES-580W | No | sane-airscan table |
| HP ScanJet Pro 4500 fn1 | Yes | sane-airscan table |
| HP ScanJet Pro 2000 s2, 3500 fn1 | USB only (IPP-over-USB) | sane-airscan table |
| Ricoh/PFU fi series and ScanSnap, Canon imageFORMULA, Avision, Plustek | No evidence found; vendor drivers | Not confirmed either way |

## Behaviour catalogue

| Behaviour | Devices | Handling elsewhere | Level and source |
| --- | --- | --- | --- |
| `404` from `NextDocument` sent too early in the feeder | Brother (seen on MFC-L2710DW) | Wait up to 1 s between pages, at most half of the last page time | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L28-L50) |
| `404`/`410` mean *not ready*; broken IPv6 `Location`; job cleanup must be skipped | Xerox B205, B215 | Retry; rebuild the URL; no `DELETE` | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L585-L596) |
| Scan job refused unless `Host: localhost` | HP LaserJet MFP M630, Color LaserJet FlowMFP M578, most with `Server: HP_Compact_Server` | Override `Host` | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L713), [SANE escl](https://gitlab.com/sane-project/backends/-/blob/fb4f36933bca905390675d7d6e0e92ce12e6c28b/backend/escl/escl_hack.c) |
| `Host` must include the port | Epson | Always send the port | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L583) |
| Job stays *Pending* until the status is read | Ricoh (model text may only [contain](https://github.com/alexpevzner/sane-airscan/issues/413) `RICOH`) | `GET ScannerStatus` before the first page | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L581) |
| Keep-alive leaves the scanner *Processing* for about 10 s | Kyocera M2040dn | `Connection: close` on every request, all devices | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-http.c#L2261) |
| TLS dropped before the body of the `201` response | Kyocera M6526cdn | Use headers only | [Field report](https://github.com/alexpevzner/sane-airscan/issues/163), client code |
| Scanner stays busy (about 2 minutes) until the finished job is deleted | Kyocera MA2600cwfx and others | `DELETE` after the last page | Client code: [NAPS2](https://github.com/cyanfish/naps2/blob/db7a65f452ac20fd2551ace720c45fe9e3f42f09/NAPS2.Sdk/Scan/Internal/Escl/EsclScanDriver.cs#L214), [report](https://github.com/cyanfish/naps2/issues/906) |
| `ScannerAdfProcessing` also means no paper | Kyocera | Map when deciding why a job ended | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L1167) |
| Advertises 600 dpi, supports 300 | Canon iR2625/2630 | Cap resolutions | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L661) |
| Jam reported when scanning an empty feeder | Canon MF410, Xerox WorkCentre 3345 | Trust the pre-check `AdfState` only for these | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L758) |
| Broken PDF output | Brother MFC-J985DW | Disable PDF | Client code: [SANE escl](https://gitlab.com/sane-project/backends/-/blob/fb4f36933bca905390675d7d6e0e92ce12e6c28b/backend/escl/escl_hack.c) |
| Returned format differs from the request | Pantum M7100DN, Brother ADS, others | Decide by content, not header or request | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-device.c#L233) |
| Wrong host name in `Location` | HP Deskjet 3520 (over USB) | Keep the path, use the configured host | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L998-L1002) |
| Many `503` while loading a page | HP LaserJet MFP M28w | Up to 30 retries, 1 s apart | Client code: [sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L18-L26) |
| `409` for black and white | unspecified | Retry in grayscale | Client code: [NAPS2](https://github.com/cyanfish/naps2/blob/db7a65f452ac20fd2551ace720c45fe9e3f42f09/NAPS2.Sdk/Scan/Internal/Escl/EsclScanDriver.cs#L322) |
| HTTPS only, self-signed certificate | Brother ADS/DS, newer HP firmware | Accept (NAPS2) or pin (node-hp-scan-to) | [Field reports](https://github.com/LeoKlaus/Paperparrot/issues/168), [NAPS2](https://github.com/cyanfish/naps2/blob/db7a65f452ac20fd2551ace720c45fe9e3f42f09/NAPS2.Escl/Client/EsclClient.cs#L42), [node-hp-scan-to](https://github.com/manuc66/node-hp-scan-to/blob/f1f56a687cb198550dc03d30ace89ccc54fad60d/src/PrinterHttpsAgent.ts) |
| JPEG with frame height 0 and a DNL marker | HP ADF | Write the DNL height into the frame header | **Verified** (#319); also [node-hp-scan-to](https://github.com/manuc66/node-hp-scan-to/blob/f1f56a687cb198550dc03d30ace89ccc54fad60d/src/imageFormats/JpegUtil.ts#L94) |

libjpeg rejects a zero frame height ("DNL not supported"), so clients built on it would fail on such a page
(inference). No report of it was found outside node-hp-scan-to's code.

## How clients build the scan request

| Element | Kenny | sane-airscan | NAPS2 | node-hp-scan-to (HP) |
| --- | --- | --- | --- | --- |
| `pwg:Version` | 2.63 | 2.0 | 2.0 | 2.62 |
| `scan:Intent` | `Document` | optional | `TextAndGraphic` | `Document` |
| `pwg:DocumentFormat` | platen only | always | always | not sent |
| `scan:DocumentFormatExt` | always | if advertised | not sent | always |
| `scan:CompressionFactor` | feeder: 0 | if advertised (range minimum for JPEG) | on request | 0 |
| `scan:Duplex` | duplex only | every feeder job | always | always |
| Scan area | fixed A4 | from capabilities | clamped to maximum | device-dependent |

Sources: [Kenny](https://github.com/red-dot-camel/kenny/blob/c249d45500af99b0f37c9e0b5e287aee877f4252/src/Kenny.Core/Escl/ScanRequest.cs),
[sane-airscan](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L869-L886),
[NAPS2](https://github.com/cyanfish/naps2/blob/db7a65f452ac20fd2551ace720c45fe9e3f42f09/NAPS2.Escl/Client/EsclClient.cs),
[node-hp-scan-to](https://github.com/manuc66/node-hp-scan-to/blob/f1f56a687cb198550dc03d30ace89ccc54fad60d/src/hpModels/EsclScanJobSettings.ts).

The #319 fix changed three things at once (format element, compression, duplex element). **Which of them the HP needs
was not isolated**, and the HP capability answer advertises no compression support.

## Job flow

**Completion.** Every client ends a feeder job on `404`. A robust client should not rely on it alone:

- `ScannerStatus` carries `scan:Jobs/scan:JobInfo` with `pwg:JobState`, `pwg:JobStateReasons`, `pwg:ImagesCompleted`
  and `pwg:ImagesToTransfer`. The HP reported `ImagesCompleted` matching the fetched pages (**Verified**, #319).
- `ImagesToTransfer` can be 0 while a job is still scanning, so it is
  [not a terminal state](https://github.com/manuc66/node-hp-scan-to/blob/f1f56a687cb198550dc03d30ace89ccc54fad60d/src/hpModels/EsclScanStatus.ts).
- `AdfState` still `ScannerAdfLoaded` after `404` hints at an early end (inference).
- Match a job by its URI; `JobUri` and `JobUuid` [need not be the same](https://github.com/LeoKlaus/Paperparrot/issues/168).

**Retries.** NAPS2 retries a failed `NextDocument` up to 5 times while the job is *Pending* or *Processing*. A retry
after a broken download may skip a page the scanner considers delivered (inference), so it needs a count check.

**Cancel and cleanup.** NAPS2 and sane-airscan send `DELETE` after completion as well as on cancel, except for the
Xerox models above. sane-airscan skips cancel for a platen job whose image has arrived (Xerox VersaLink B405 otherwise
stays busy).

**Other endpoints.** `GET <job>/ScanImageInfo` reports actual page width and height and is used by
[node-hp-scan-to](https://github.com/manuc66/node-hp-scan-to/blob/f1f56a687cb198550dc03d30ace89ccc54fad60d/src/DeviceClient.ts#L1143).
Support on other vendors is unknown.

**ADF states** known to [NAPS2](https://github.com/cyanfish/naps2/blob/db7a65f452ac20fd2551ace720c45fe9e3f42f09/NAPS2.Escl/EsclAdfState.cs):
`Processing`, `Empty`, `Jam`, `Loaded`, `Mispick`, `HatchOpen`, `DuplexPageTooShort`, `DuplexPageTooLong`,
`MultipickDetected`, `InputTrayFailed`, `InputTrayOverloaded` (each prefixed `ScannerAdf`). Kenny distinguishes empty,
loaded, jam and open door.

## Capabilities, geometry and images

- **Resolution ranges.** Some devices advertise `XResolutionRange`/`YResolutionRange` instead of discrete values.
  Kenny [reads only discrete ones](https://github.com/red-dot-camel/kenny/blob/c249d45500af99b0f37c9e0b5e287aee877f4252/src/Kenny.Core/Escl/EsclParser.cs#L70),
  so every preset would be unsupported.
- **Scan area.** `MinWidth`, `MaxWidth`, `MinHeight`, `MaxHeight` are ignored. A device limited to Letter height may
  refuse the fixed A4 region (inference).
- **ADF justification.** `scan:Justification` says where a sheet lies across the feeder. With a centred feeder of
  2550 units and an A4 width of 2480 at offset 0, up to about 3 mm could be cut on one side (inference).
  [sane-airscan reads it](https://github.com/alexpevzner/sane-airscan/blob/d9879c1a7ac57557929c9edcf483502794cf21b9/airscan-escl.c#L366-L399).
- **ADF-only devices** have no `scan:Platen`. Kenny's parser handles this.
- **Namespace.** NAPS2 accepts any namespace starting with `http://schemas.hp.com/imaging/escl/`; Kenny requires the
  2011 one. No device needing this was identified.
- **eSCL 1.x** devices lack `SettingProfiles`; neither sane-airscan nor Kenny supports them.
- **Back sides** may arrive rotated on some duplex feeders; NAPS2 offers a flip option. Kenny leaves orientation to
  OCR page rotation; verify on the device.

## Kenny gap analysis

| ID | Priority | Gap | Proposed handling | Test without hardware |
| --- | --- | --- | --- | --- |
| G1 | P0 | [Trusted certificates only](../design.md#scanners-and-capabilities); HTTPS-only scanners unusable | Per-scanner certificate trust on first check, refuse changes; prefer HTTPS when offered; say when a job is refused because of the scheme | Fake with self-signed TLS, job `404` over HTTP |
| G2 | P0 | Any `404` after a page is success | Pause between feeder pages; on `404` compare with `ImagesCompleted` and `AdfState`; warn on mismatch | Fake returning one early `404` |
| G3 | P0 | Duplex never run on hardware | Device acceptance on ADS-4300N | Existing fake; order and blank-back cases |
| G4 | P1 | Feeder request is HP-shaped for all devices | Compatible default; HP form as a profile until a retest isolates the cause | Request snapshot per profile |
| G5 | P1 | [Job URL refused](https://github.com/red-dot-camel/kenny/blob/c249d45500af99b0f37c9e0b5e287aee877f4252/src/Kenny.Core/Escl/EsclClient.cs#L127) on another scheme or host name | Keep path only, always use the configured authority (no looser than today) | Absolute foreign, relative, no leading slash, IPv6 |
| G6 | P1 | No `DELETE` after completion | Delete, with a per-profile exception | Fake busy until deleted |
| G7 | P1 | Ranges, scan limits, justification unread | Parse and apply them | Capability fixtures |
| G8 | P1 | No `Host`, pre-load status, not-ready `404`/`410`, connection or truncated-TLS handling | Quirk flags; read `ScanJobs` headers without needing the body | One fake profile each |
| G9 | P2 | Unexpected `NextDocument` status cancels at once | Bounded retry while the job is active, then count check | Fake transient `500` |
| G10 | P2 | Only the start of an image is checked | Require a JPEG end marker near the end | Truncated fixture |
| G11 | P2 | Several ADF states shown as a generic abort | Map multi-feed, misfeed, tray errors to messages | Status fixtures |
| G12 | P2 | 10 s to start a job; others allow 20 to 30 s | Longer start and capability timeouts for sleeping devices | Delayed fake |
| G13 | P2 | Fixed A4 and presets assume an MFP | Check default preset choice for feeder-only devices | ADF-only fixture |

Already sound and worth keeping: content-based format detection, DNL repair, `503` backoff with a stall limit, one job
per scanner, waiting for *Idle*, pages stored as they arrive, no redirects, host restriction for job URLs.

## Suggested design

1. **Capabilities first.** Derive the request from what the device advertises; send the widest accepted form.
2. **One quirk profile** (a record of flags) chosen by model, then manufacturer, then `Server` header, default none.
   No `if vendor` branches elsewhere. Add a flag only with evidence and a test.
3. **Explicit job flow:** status check, start (`409`, `503`), optional status read, page loop (pause, `503`
   backoff), completion check, `DELETE`.
4. **Transport per scanner:** scheme, pinned certificate, configured authority.
5. **Fake scanner profiles** for each behaviour, so regressions show without hardware.
6. **Diagnosis:** log scheme, status codes, counts, job state and reason, never content or addresses; see
   [#320](https://github.com/red-dot-camel/kenny/issues/320).
7. **Support levels** in the design: *verified*, *expected*, *unknown*, *no eSCL*.

Order: device check, then G1 to G3, then G4 to G8, then the rest.

## Open questions for the owner

- How should a scanner certificate be trusted (pin on first check, or manual import only)?
- May the HP be used to isolate which request change it needs (G4)?
- Accept the Mopria licence and check the design against the specification?
- Is a watched-folder intake wanted for scanners without eSCL?

## Sources and reuse

Kenny is MIT licensed. **Reimplement behaviour; do not copy code** from GPL or LGPL projects.

| Project | Revision read | Licence |
| --- | --- | --- |
| [sane-airscan](https://github.com/alexpevzner/sane-airscan) | `d9879c1` | GPL-2.0 or later with a linking exception |
| [NAPS2](https://github.com/cyanfish/naps2) | `db7a65f` | GPL; `NAPS2.Escl` is LGPL |
| [SANE backends](https://gitlab.com/sane-project/backends) (`escl`) | `fb4f369` | GPL |
| [node-hp-scan-to](https://github.com/manuc66/node-hp-scan-to) | `f1f56a6` | MIT |
| [ipp-usb](https://github.com/OpenPrinting/ipp-usb) (USB quirks, little eSCL relevance) | `af515e4` | BSD-2-Clause |
| [stapelberg/airscan](https://github.com/stapelberg/airscan) (minimal Go client, `503` retry) | `6d2d077` | Apache-2.0 |
| [AirSane](https://github.com/SimulPiscator/AirSane) (eSCL **server**, possible interop target) | `ccca3da` | GPL-3.0 |

Also looked at: [scanservjs](https://github.com/sbs20/scanservjs) (uses SANE, no own eSCL handling) and the issue
trackers linked above.
