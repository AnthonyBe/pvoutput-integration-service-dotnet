# PVOutput Integration Service (.NET)

A Windows service that reads a **Tesla Powerwall** gateway and uploads live data to [pvoutput.org](https://pvoutput.org).
It's a .NET 10 port of the Java [PVOutput Integration Service](https://bitbucket.org/pvoutput/pvoutput-integration-service).
It ships as one self-contained `PVOutputService.exe`, so you don't need Java or a .NET runtime.

<a href="https://www.buymeacoffee.com/AnthonyBe" target="_blank"><img src="https://cdn.buymeacoffee.com/buttons/default-orange.png" alt="Buy Me A Coffee" height="28" width="119">

It's a drop-in replacement for the Java build's `format=powerwall` setup:

- **Same uploads, byte for byte.** Checked against 4,218 statuses the Java service actually sent.
- **Same files.** It writes the same `PW0-yyyy-MM-dd.log` reading files and the same `status.log`, so your history carries over and you can roll back.
- **JSON config.** One `pvoutput.json` replaces `pvoutput.ini` + `powerwall.ini`, and there's a one-command converter.

## Install / migrate from the Java service

1. Download `PVOutputService-<version>-win-x64.zip` from [Releases](../../releases) and unzip it to a folder,
   for example `C:\Program Files\PVOutputService`.
2. Convert your existing config. Run this in an elevated PowerShell in that folder:
   ```powershell
   .\PVOutputService.exe import-ini "C:\Program Files (x86)\PVOutput\conf"
   ```
   This writes `pvoutput.json`. It also copies the Java `logs\status.log` into your log directory, so statuses that were already sent aren't uploaded again.
   It also connects to your gateway and **pins its certificate** (`Powerwall.CertificateThumbprint`), so the service
   trusts only your gateway. If the gateway isn't reachable at that moment, run `.\PVOutputService.exe pin-cert` later.
3. Check it, without uploading anything:
   ```powershell
   .\PVOutputService.exe test
   ```
4. Install the service. `-StopJavaService` stops and disables the old `PVOutputSvc`:
   ```powershell
   .\install-service.ps1 -StopJavaService
   ```
   The script validates the config, restricts `pvoutput.json` to Administrators/SYSTEM (it holds secrets), installs an
   auto-start (delayed) service with restart-on-failure, and starts it.

**To roll back:** the two services keep separate upload ledgers (`status.log`). Copy the .NET one back first,
otherwise the Java service will re-upload everything the .NET service already sent:

```powershell
.\uninstall-service.ps1
Copy-Item "D:\Applications\PVOutput\status.log" "C:\Program Files (x86)\PVOutput\logs\status.log"   # <LogDirectory>\status.log
Set-Service PVOutputSvc -StartupType Automatic; Start-Service PVOutputSvc
```

The `PW0-*.log` reading files are shared and use the same format, so no readings are lost.

## Configuration (`pvoutput.json`)

`pvoutput.json` is read from beside the exe, or from the path given by `--config <file>` or the `PVOUTPUT_CONFIG` environment variable.
Any setting can be overridden with an environment variable named `PVOUTPUT_<Section>__<Key>`, which keeps secrets out of the file, for example
`PVOUTPUT_PvOutput__ApiKey` or `PVOUTPUT_Powerwall__LoginPassword`. Restart the service after editing the config.

See [`pvoutput.sample.json`](src/PvOutput.Service/pvoutput.sample.json).

| Setting | Java ini | Default | Notes |
|---|---|---|---|
| `PvOutput.ApiKey` / `SystemId` | `key` / `sid` | — | Required |
| `PvOutput.ServiceUrl` | `service-url` | `https://pvoutput.org` | The Java build used plain http |
| `PvOutput.DryRun` | `service-dryrun` | `false` | Logs what would be sent |
| `PvOutput.StatusIntervalMinutes` | | `5` | Must match your PVOutput system's status interval |
| `PvOutput.EndTime` | `endtime` | `23:55` | No statuses after this time of day |
| `PvOutput.BatchSize` | | `30` | Up to 100 with a donation account |
| `PvOutput.MaxRetriesSoft` / `MaxRetriesHard` | `max-retries-soft` / `-hard` | `30` / `40` | Throttle retries / give up after this many failures |
| `PvOutput.MaxHistoryDays` | | `14` | Drop unsent statuses older than this (90 with donation) |
| `PvOutput.CatchUpHours` | | `24` | Re-queue unsent readings from the logs on startup |
| `PvOutput.UploadTemperature` / `UploadVoltage` | `upload-temperature` / `upload-voltage` | `true` | |
| `LogDirectory` | `dir` | `D:\Applications\PVOutput` | Reading logs, `status.log`, `service-logs\` |
| `TimeZone` | `timezone` | Windows local | IANA or Windows id, e.g. `Australia/Sydney` |
| `Powerwall.Url` | `url` | | `https://<gateway>/api/meters/aggregates` |
| `Powerwall.LoginUrl` / `LoginUser` / `LoginPassword` / `LoginEmail` | `login-url` / `login-user` / `login-pass` / `login-email` | user `customer` | Needed on firmware 20.49+ |
| `Powerwall.PollSeconds` | `poll` | `300` | |
| `Powerwall.Direction` | `direction` | `In` | `In` = consumption (load meter), `Out` = generation (solar meter) |
| `Powerwall.PowerField` / `VoltageField` | `power` / `voltage` | `instant_power` / none | |
| `Powerwall.SocUrl` / `SocParameter` | `soc-url` / `soc-parameter` | | Battery % to one of `v7`–`v12` |
| `Powerwall.Extended` | `v7`…`v12` | | `{ "v7": "battery.instant_power", … }`; meters: site, battery, load, solar, busway, frequency |
| `Powerwall.CertificateThumbprint` | | none | Pins the gateway's self-signed certificate; set by `import-ini` / `pin-cert` |
| `Powerwall.AllowSelfSignedCertificate` | | `false` | Insecure: trust *any* certificate (what the Java build did) |
| `Logging.LogLevel.Default` | | `Information` | Use `Debug` for gateway request tracing; applies to the console and log file |

## Commands

```
PVOutputService.exe                      run (as the service, or in a console window for testing)
PVOutputService.exe validate             check pvoutput.json and exit
PVOutputService.exe test                 one gateway read + PVOutput credentials check, uploads nothing
PVOutputService.exe import-ini <dir>     convert the Java conf\pvoutput.ini + powerwall.ini (and pin the gateway cert)
PVOutputService.exe pin-cert             show the gateway certificate thumbprint for Powerwall.CertificateThumbprint
```

## Gateway certificate

The Powerwall gateway uses a self-signed certificate, so it can't be validated the normal way. The Java build
accepted any certificate, which would let anything on your network impersonate the gateway and receive the gateway
password. This service **pins** the certificate instead: it trusts the one certificate whose SHA-1 thumbprint is in
`Powerwall.CertificateThumbprint`, and nothing else.

If the gateway is reset or replaced, its certificate changes and polls fail with a message telling you to run
`PVOutputService.exe pin-cert` again. Update the thumbprint and restart the service. `AllowSelfSignedCertificate: true`
restores the Java behaviour, but it is not recommended.

## Logs

- `<LogDirectory>\service-logs\pvoutput-yyyy-MM-dd.log`: the service log, kept for 30 days. Every upload is logged as `>>>`, PVOutput's reply as `<<<`. Verbosity follows `Logging.LogLevel`.
- Windows Event Log (Application, source `PVOutputService`): warnings and errors only.
- `<LogDirectory>\PW0-yyyy-MM-dd.log`: one line per gateway reading (same format as the Java build).

## Scope

Only the Powerwall reader has been ported. The other readers (Aurora, Enphase, CurrentCost, …), BeanShell `rule=` scripts,
the web admin console and the weather logger are not included. [docs/how-it-works.md](docs/how-it-works.md) explains how
the Java behaviour was recovered and verified, if you want to add another reader.

## Building

```
dotnet test
dotnet publish src/PvOutput.Service -c Release -r win-x64 -o publish
```

GitHub Actions builds and tests every push and pull request.

To release: merge into `main`, then on GitHub go to **Releases → Draft a new release**, create tag `vX.Y.Z` with
target **`main`**, and publish. The tag triggers a build that attaches `PVOutputService-vX.Y.Z-win-x64.zip` to the
release. Pushing a `v*` tag from the command line works too and creates the release if it doesn't exist yet.

## Licence

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). This is a derivative of the PVOutput Integration Service, © 2011 pvoutput.org.
