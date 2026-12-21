# FleetWatch

[Português (Brasil)](README.pt-BR.md) · [Daily operations](docs/en/operations.md) · [Technical guide](docs/en/guide.md)

FleetWatch helps IT teams find **which printer needs supplies**, **where it is**, and **when it last reported**. It also monitors Windows kiosks (totems), display panels and clocks. The dashboard and history run on your own computer.

## Start here

| What do you have? | What to do |
|---|---|
| A ready-to-use **FleetWatch-Portable** folder | On the Windows x64 PC that will monitor the devices, copy the whole folder to a local drive. Double-click **FleetWatch.cmd**. |
| The source code from GitHub | On Windows x64, install the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/windows) and run **Build-Portable.cmd**. Open **FleetWatch.cmd** in the folder it produces. A fresh build uses simulated devices. |
| A running dashboard and a new printer list | Go to [Update the inventory](#update-the-inventory). Keep the current database. |

**Keep the server window open.** You can close the browser and monitoring continues while the PC is awake. Double-click `FleetWatch.cmd` again to reopen the dashboard. FleetWatch chooses a free local port, so yesterday’s bookmark may be out of date.

To stop, run **Stop-FleetWatch.cmd** in the same folder or press **Ctrl+C** in the server window. To restart, wait for it to close and run **FleetWatch.cmd** again.

> **Moving PCs?** Stop first, then copy the whole folder into a new local folder on the destination PC. Each copy has its own history. The portable dashboard opens without a login and grants local administrative access. Keep the PC and folder private, especially if the folder contains a readable SNMP credential.

## How a reading reaches the dashboard

```mermaid
flowchart TD
    A["Inventory and settings"] --> B{"Which mode?"}
    B -->|Demo| C["Simulated readings"]
    B -->|Live| D["Check only approved inventory addresses"]
    D --> P["Printers · ping and supply levels"]
    D --> T["Totems · ping and configured Windows checks"]
    C --> E[("Demo history · demo.db")]
    P --> F[("Live history · inventory.db")]
    T --> F
    E --> G["Dashboard, alerts and device history"]
    F --> G
```

**Collection and screen refresh run separately.** By default, each module waits 60 seconds after finishing a round before starting the next. With automatic refresh enabled, the visible dashboard checks for saved results every 30 seconds. **Refresh readings** loads the latest saved results. It does not contact the printer.

| Question | Where to look |
|---|---|
| Which printer needs attention first? | Click a toner or imaging drum column to sort. Click again to reverse the order. Search by serial number, room, floor or department. |
| Can the printer answer but show no toner? | Yes. Ping checks network reachability. SNMP is a separate request for supply levels. A measured **0%** means empty. A missing reading means the level is unknown. |
| Is the information current? | Compare the last attempt with the last successful reading. A failed check leaves the previous reading in history. Open **Diagnostics** to see how the collectors are doing. |
| What does a totem check cover? | Depending on its profile, FleetWatch checks the Windows console session, expected applications or browser and a configured printer queue. Clocks default to ping only. |

## Update the inventory

**Adding a laboratory or moving printers?** Use serial numbers to keep each printer’s history linked to it.

1. In **Inventory**, export the current CSV for reference. For updates, prepare a printer-only CSV. The [example below](#example-printer-csv) shows the columns.
2. Select **Update existing printers by serial number**, choose the file and import it. A matching serial can update the IP and room. New printers can be added. Review the counts for additions, changes and conflicts.
3. For live collection, check that every new or changed IP is in `FleetWatch.Monitoring.AllowedAddresses` in `data/local/deployment.local.json`. Restart after editing the configuration.
4. Search the dashboard for the room or serial number. Check the timestamp after the next collection.

> **Remove all printers** includes printers hidden by search. It keeps totems and stored history, but retires the removed IDs. Reimporting creates no automatic link to that history. Use this action only when you intend to clear the printer inventory.

### Example printer CSV

Save as UTF-8, separated by commas. The first field is blank so FleetWatch can generate an ID. This example uses a fictional device and a documentation address.

```csv
id,module,category,name,address,location,serial_number,room,floor,model,department
,printers,printer,Lab printer,192.0.2.42,North building,DEMO-042,Lab 2,1,Example X,Lab
```

## How supply alerts work

**Low supply** looks at the current level. The defaults are warning at **15% or below** and critical at **5% or below**. **Early replacement** looks at the level left *before* a large increase.

```mermaid
flowchart TD
    A{"Two comparable readings?"} -->|No| B["Wait for more data"]
    A -->|Yes| C{"Increase of at least 30 points and new level at least 80%?"}
    C -->|No| D["No replacement detected"]
    C -->|Yes| E{"Previous level above the cutoff?"}
    E -->|Yes| F["Flag for review"]
    E -->|No| G["Within policy"]
```

The readings must be consecutive and valid, with the same supply, index and capacity. A drop in device uptime breaks the comparison. A flag suggests a replacement and cannot identify who changed the supply.

**Example with a 5% cutoff** · **5% → 95%** falls within policy. **6% → 95%** is flagged. **6% → 25%** does not qualify as a replacement. The default cutoff is **15%**. To change it, open **Configuration → Flag suspected replacement above (%)**, save and restart. Review events in **Replacement log**.

## Troubleshooting

| Symptom | First check |
|---|---|
| Browser did not open | Open the address printed in the server window on that PC. |
| Only sample devices appear | A fresh build starts in demo mode. Live operation requires `DemoMode=false`, `Monitoring.EnableLiveCollection=true`, approved addresses and a live inventory. [Setup guide](docs/en/operations.md#configuration-inventory-and-access). |
| Printer is listed but has no supplies | Check its IP and allowlist entry, then SNMPv2c support and the read-only community. See [portable credentials](docs/en/operations.md#moving-the-local-dashboard-windows-x64). |
| `FW-LOCK` appears | Another process holds the database. Stop the previous copy where it is running, including any service using that database. Never delete the database or lock files to force a restart. |
| Monitoring must survive a reboot | The portable app runs in your Windows session. See [Windows Service deployment](docs/en/operations.md#windows-deployment-and-lifecycle). |

## Run the demo from source

With Git and the .NET 10 SDK installed, run these commands in the repository root. The SDK version is pinned in [global.json](global.json).

```powershell
dotnet restore FleetWatch.slnx --locked-mode
dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078
```

Open [localhost:5078](http://localhost:5078). The default demo uses a separate SQLite database and contacts no devices. Try sorting the printer list and opening **PRN-DEMO-D** to inspect a suspected replacement.

## Project guides

- [Scope, architecture, configuration, development, and troubleshooting](docs/en/guide.md)
- [Demo, module workflows, access, and Windows deployment](docs/en/operations.md)
- [MVP campaign evidence](docs/en/campaign.md)
- [Foundation decisions](docs/en/adr/0001-foundation.md) · [Monitoring runtime decisions](docs/en/adr/0002-monitoring-runtime.md)
- [Roadmap](docs/en/roadmap.md) · [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md) · [Security and privacy](SECURITY.md) · [Agent instructions](AGENTS.md)

FleetWatch is licensed under the [MIT License](LICENSE). Third-party dependencies retain their own licenses.
