# Changelog

## 2.0.0 — 2026-12-03

First release of the .NET port. Replaces the Java service (v1.5.5.2) for Tesla Powerwall users.

- Windows service built on .NET 10, published as one self-contained `PVOutputService.exe`. No JRE or .NET install needed.
- JSON configuration (`pvoutput.json`) replaces `pvoutput.ini` + `powerwall.ini`; `PVOutputService.exe import-ini` converts them.
- Powerwall reader ported from v1.5.5.x: gateway login (firmware 20.49+), load/solar power, voltage, v7–v12 meter mappings and state of charge.
- Uploads are byte-identical to the Java build: checked against 4,218 statuses the Java service sent.
- Reading log files (`PW0-yyyy-MM-dd.log`) and `status.log` keep the Java formats, so history carries over and you can roll back.
- Changes from the Java build:
  - Uploads use HTTPS, and the API key goes in request headers instead of the URL.
  - The gateway login body is proper JSON (a quote in the password no longer breaks it).
  - A failed gateway login is reported clearly instead of carrying on unauthenticated.
  - Unsent readings from the last 24 h are re-queued on startup.
  - Daily log files with 30-day retention; warnings and errors also go to the Windows Event Log.
  - `PVOutputService.exe test` checks the gateway and PVOutput credentials without uploading.
- Not ported: the other 19 device readers, BeanShell `rule=` scripts, the web admin console and the weather logger.
