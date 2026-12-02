# PVOutput Integration Service (.NET)

A Windows service that reads a **Tesla Powerwall** gateway and uploads live data to [pvoutput.org](https://pvoutput.org).
It's a .NET 10 port of the Java [PVOutput Integration Service](https://bitbucket.org/pvoutput/pvoutput-integration-service).
It ships as one self-contained `PVOutputService.exe`, so you don't need Java or a .NET runtime.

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

**To roll back:** run `.\uninstall-service.ps1`, then re-enable and start `PVOutputSvc`. The reading logs and `status.log` are shared, so nothing is lost.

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
| `Powerwall.AllowSelfSignedCertificate` | | `true` | The gateway cert is self-signed |
| `Powerwall.CertificateThumbprint` | | none | Optional: trust only this gateway certificate |

## Commands

```
PVOutputService.exe                      run (as the service, or in a console window for testing)
PVOutputService.exe validate             check pvoutput.json and exit
PVOutputService.exe test                 one gateway read + PVOutput credentials check, uploads nothing
PVOutputService.exe import-ini <dir>     convert the Java conf\pvoutput.ini + powerwall.ini
```

## Logs

- `<LogDirectory>\service-logs\pvoutput-yyyy-MM-dd.log`: the service log, kept for 30 days. Every upload is logged as `>>>`, PVOutput's reply as `<<<`.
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

GitHub Actions builds and tests every push. Pushing a `v*` tag attaches the zipped exe to a GitHub release.

## Licence

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). This is a derivative of the PVOutput Integration Service, © 2011 pvoutput.org.
