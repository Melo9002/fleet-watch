# FleetWatch operations

[Português (Brasil)](../pt-BR/operacao.md)

## Demonstration and daily use

Start FleetWatch with the default settings from the [quick start](../../README.md). Demo mode uses a dedicated SQLite database and never contacts a device. The overview has current, stale, and unknown readings for Printers and Totems. Check **PRN-DEMO-C** for critical toner, **PRN-DEMO-D** for a suspected replacement and its readings over time, **TOTEM-DEMO-C** for the missing session, and **PANEL-DEMO-A** for an inspection denied while a network reply is still observable. Diagnostics shows each module’s collection outcome and the initial synthetic totem collector outage. A later synthetic cycle replaces that collector summary.

Search by IP, serial number, room, floor, model, or department. Click a printer column header to sort it, and click it again to reverse the order. Use the column controls to choose what to show. CSV export includes the identification fields even if some columns are hidden on screen. Refresh readings loads the latest stored data and leaves sorting and column preferences in place. Replacement log lists changes FleetWatch detected, with the previous and current levels where available and an audit based on the configured cutoff.

To capture documentation screenshots, use a fresh demo data directory and photograph the overview, the filtered printer list, and the device detail. Use the language switch for equivalent screens. Never capture a live inventory, an authentication prompt with credentials, or deployment configuration.

On Windows, publish the local build with `dotnet publish src/FleetWatch.Web -c Release -o data/local/app` and place your private configuration at `data/local/deployment.local.json`. Double-click `FleetWatch.cmd` for Start and open, Stop, Open panel, and Status. The panel listens at `http://127.0.0.1:5078`. Keep PC awake requests temporary sleep prevention until FleetWatch stops. This launcher runs in your Windows session. For automatic startup after reboot, use the Windows Service deployment.

On another PC or Windows account, use option 8 in `FleetWatch.cmd` to enter the SNMP read community and optionally save the current FleetWatch operator password for the launcher. Windows protects these local credential files for the account that creates them. Set `FleetWatch:DataDirectory` in the deployment JSON to the absolute path of the inventory and history folder on the new PC, then start FleetWatch.

## Printers

The collector uses ICMP separately from bounded SNMPv2c Get/GetNext reads of the public Printer-MIB. It supports black, cyan, magenta, and yellow toner and the imaging drum when the device exposes identifiable supplies. A measured 0% is different from unmeasured, unsupported, or unavailable data. Manufacturer-specific MIBs and SNMPv3 are outside this release. Review support and secure transport requirements before enabling v2c on any network.

Thresholds are inclusive. The default warning is 15% and critical is 5%. A substantial jump to at least 80%, with at least 30 percentage points of increase from a prior level above the configured premature threshold, can be flagged for review. The rule needs consecutive valid observations with the same supply index and capacity and nondecreasing device uptime. A reset, missing baseline, or communications failure breaks the comparison. An event is a **suspected** replacement, with no claim about who changed the supply.

Reference: [RFC 3805 Printer-MIB](https://www.rfc-editor.org/rfc/rfc3805.html).

## Totems, panels, and clocks

The Windows collector checks reachability, console-session presence, expected processes, and an exact Windows printer queue name according to the station’s category profile. A process list matches if any listed process is present. Defaults inspect console sessions and common browser processes for totems, browser processes for panels, and reachability only for clocks. A configured profile replaces the default for that category. Queue checks run only when a queue name is configured.

Remote Windows inspection uses CIM over DCOM under the service identity. Test permissions for the actual account and intended read-only queries on an approved test fleet. Session inspection does not enumerate RDP sessions or retain usernames. A ping reply is network evidence. A process listing and Windows queue state are separate from application usability and physical printing. Error, denied, timeout, absent, and not-applicable results must be read as distinct.

Reference: [Microsoft remote WMI access](https://learn.microsoft.com/windows/win32/wmisdk/securing-a-remote-wmi-connection).

## Configuration, inventory, and access

Copy [the full example](../../config/appsettings.example.json) to an access-controlled directory outside the repo, then launch with --deployment-config and its absolute path, or set FLEETWATCH_CONFIG. Command-line settings override environment variables, which override JSON. The Settings page allows administrators to update bounded polling, timeout, concurrency, retention, freshness, and supply threshold settings. Restart to apply. Edits are revision checked. Environment overrides still win.

| Setting under FleetWatch | Use |
|---|---|
| Monitoring:EnableLiveCollection | False by default. Requires DemoMode=false, an approved inventory, explicit addresses, and operator access. |
| Monitoring:AllowedAddresses | Exact canonical unicast IPs, up to 2,000. No address ranges, hostname discovery, or implicit probing. |
| Monitoring:PrinterIntervalSeconds, TotemIntervalSeconds | Independent delay after each completed module cycle, 10–86,400 seconds. A long cycle does not overlap itself. |
| Monitoring:TimeoutSeconds, ConcurrencyPerModule | Per-device deadline of 1–120 seconds and 1–16 concurrent checks per module. |
| Monitoring:RetentionDays | 1–365 days. Old history and recovered alerts are pruned daily while retaining each device’s last attempt, last valid observation, and open alerts. |
| Monitoring:PrematureReplacementAbove | The prior toner or imaging drum level must exceed this value, 0–69%. Default 15. Administrators can change it in Settings. Restart to apply. |
| Protocols | SNMP port, supply thresholds, reachability and Windows timeouts, and category-keyed TotemProfiles. |
| Operators:Administrator, MaintenanceOperator, Viewer | Each configured account needs a distinct Name and an ASP.NET Core PasswordHash. There are no default credentials. |

Generate a password hash interactively with the published FleetWatch.Web.exe --hash-password command. Provide the hash through a protected deployment secret setting such as FleetWatch__Operators__Administrator__PasswordHash, with the matching Name set externally. Use different identities for administration and maintenance. Supply the read-only SNMP community using the service environment variable FLEETWATCH_SNMP_COMMUNITY. Restrict access to files and secret settings. Do not store credentials in the repo, telemetry, or logs.

An administrator can add, edit, search, and remove inventory, and import or export CSV. Use UTF-8, comma-separated fields in the order id,module,category,name,address,location. Blank IDs are generated. Import allows up to 500 records and 512 KiB and rejects invalid or duplicate records atomically. Category printer belongs to printers, while totems accepts totem, panel, clock, and short custom category slugs. A custom station category needs a matching profile for live inspection. Names and locations are editable. To change the address, module, or category, retire the old entry and create a new ID. Removing an entry cannot recall a request that has already reached a device.

## Windows deployment and lifecycle

Use a supported Windows host with the .NET 10 runtime for a framework-dependent package. Use an SDK on the build machine. Publish to a fresh absolute directory:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet publish src/FleetWatch.Web -c Release --no-restore -o C:\FleetWatchPublish

Copy [the Windows example](../../config/appsettings.windows.example.json) to a private absolute location. Pre-create the external data directory, provide the selected service account read access to config and binaries and modify access to data, and restrict other users. Start with localhost. To bind remotely, configure HTTPS with a trusted certificate and controlled firewall access and pass -AllowRemoteBinding on applicable service commands. Never expose an unauthenticated demo publicly.

From elevated Windows PowerShell:

    .\scripts\FleetWatch-Service.ps1 -Action Install -PublishDirectory C:\FleetWatchPublish -ConfigPath C:\FleetWatchConfig\settings.json
    .\scripts\FleetWatch-Service.ps1 -Action Start
    .\scripts\FleetWatch-Service.ps1 -Action Status

The script defaults to LocalService. For approved remote WMI, provide a separately approved service identity with -ServiceCredential. Do not make broad changes to firewall, WMI, or endpoint permissions to get a successful test. The app serves /health/live for process health and /health/ready for scheduler readiness. Diagnostics and application logs distinguish device failures from collector failure. Service logs use the Windows event log.

**Backup or restore:** stop FleetWatch so that its database lock is released. Run the publisher’s executable under an account that can read the deployment file and data, selecting the same DemoMode used by the service. Use a separate protected absolute backup path:

    .\FleetWatch.Web.exe --deployment-config C:\FleetWatchConfig\settings.json --backup C:\FleetWatchBackup\inventory.db
    .\FleetWatch.Web.exe --deployment-config C:\FleetWatchConfig\settings.json --restore C:\FleetWatchBackup\inventory.db

Backup refuses to overwrite existing files. Restore checks SQLite integrity and FleetWatch tables and keeps a pre-restore copy if replacing a database. Restart and verify Diagnostics and device history. Keep backups physically separate from the monitored host where possible.

**Upgrade:** stop, back up, publish to a fresh directory, then use -Action Update -PublishDirectory with that path and start. The script keeps older binaries and attempts executable rollback on an immediate restart failure. It cannot reverse a database migration. If an upgrade is incompatible, stop the service, restore the compatible database backup, and reselect the prior package. **Uninstall:** use -Action Uninstall. It unregisters FleetWatch and retains configuration, releases, and data.

## Maintenance and validation boundaries

Station restart is off by default and requires MaintenanceOperator, one explicit target, a short-lived confirmation, anti-CSRF protection, and an audit record. Demo restart additionally requires EnableSyntheticRestart. Live Windows restart additionally requires EnableLiveWindowsRestart, DemoMode=false, and an exact ID-to-IPv4 mapping in Maintenance:LiveTargets matching the existing inventory. Clocks are excluded. Leave live restart disabled until a separate approved pilot proves permissions and operational safety.

Requested means the audit was recorded. Executed means the dispatch returned successfully. Verified requires independent reboot evidence, and only the synthetic executor supplies this evidence in the current release. Outcomes that are uncertain block repeat operations for the same station pending operator review. Never infer reboot completion from the HTTP response.

Confine QA to synthetic and loopback scenarios. If probes fail, check Diagnostics, compare the time of the last attempt and reading, verify the exact allowlist and the service identity, and inspect the approved endpoint’s protocol settings. Neither physical printers nor a remote Windows station nor a real SCM install were exercised as part of this release campaign.
