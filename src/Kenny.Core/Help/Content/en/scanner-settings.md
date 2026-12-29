---
id: scanner-settings
title: Scanner settings
category: settings
order: 2
summary: Add, check and remove the network scanners Kenny can use.
keywords: scanner, add scanner, ip address, port, https, escl, airscan, preset, glass, feeder, duplex
related: scan-and-upload, troubleshooting, general-settings
pages: /settings/scanners
---

Kenny scans with network scanners that support AirScan (eSCL). Everyone who uses Kenny shares the same scanner list.

## Add a scanner

1. Choose *Add a scanner* and give it a name.
2. Enter the scanner's IP address, without `http://` and without a port. Fill in the port only if your scanner does not use the standard one.
3. Turn on *Use HTTPS* only if the scanner has a trusted certificate.
4. Keep *Scanner engine* on *Direct eSCL* for the default path. Select *SANE AirScan* to use the maintained scanner helper included in the Kenny image.
5. For SANE AirScan, leave the SANE device name blank to derive it from the eSCL address, or enter the exact name reported by `scanimage -L`.
6. Choose *Check scanner*. If Kenny finds it, the supported inputs (glass, one-sided feeder, two-sided feeder) are listed. Then save.

The listed capabilities are the ones found when you last checked; they are not the live status. Choose *Edit* and check again to refresh them.

## Change or remove

*Edit* changes a scanner; *Remove* deletes it from the list after a confirmation. A scanner cannot be renamed, moved or removed while an unfinished scan refers to it. Finish or discard that scan first.

If two people edit the list at the same time, the later save is refused so that nothing is lost.

## Tips

- Give the scanner a fixed address in your router so it does not change.
- If Kenny cannot reach a scanner, see [Troubleshooting](help:troubleshooting).
- To scan, go to *Home*; see [Scanning and uploading](help:scan-and-upload).
