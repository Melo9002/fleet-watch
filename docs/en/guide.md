# FleetWatch development and configuration guide

[Português (Brasil)](../pt-BR/guia.md)

## Vision and scope

FleetWatch helps technicians find devices needing attention and understand why a reading is current, stale, or unavailable. Both device modules share inventory, collection timing, persistence, and dashboard conventions.

- Printers support reachability and latency checks, SNMP consumable levels, configurable thresholds, history, suspected replacements, and inventory search, sorting, filtering, and export.
- Totems support reachability and latency, Windows console sessions, configurable process checks, printer queues, and history. A clock can have reachability alone. Station maintenance has its own authorization.
- The demo is the default and never reaches live equipment. See the [operations guide](operations.md) for explicit live configuration and validation limits.

## Structure

| Directory | Responsibility |
|---|---|
| src/FleetWatch.Core | Shared observation, attempt, event, collector, and inventory types. Separate printer and totem payloads. No web, storage, or protocol dependencies. |
| src/FleetWatch.Storage | Parameterized SQLite inventory, attempts, observations, alerts, event history, migrations, and collector run summaries. No UI or network calls. |
| src/FleetWatch.Web | Independently scheduled collectors, protocol adapters, synthetic scenarios, operator access, settings, and Razor Pages. |
| tests/FleetWatch.Tests | xUnit tests for behavior and in-process HTTP and SQLite integration. |
| config, docs | Synthetic example settings and bilingual documentation. |

The demo seeds its scenarios into the same SQLite store and workflow used by live collectors. Later demo startup preserves existing history. The last attempt and last successful reading have separate timestamps. Failed queries never replace a valid reading. Collector availability is independent of device state. Event certainty is separate from severity.

## Development and QA

Install Git and a matching .NET 10 SDK. Run these from the checkout root:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet build FleetWatch.slnx --configuration Release --no-restore
    dotnet test FleetWatch.slnx --configuration Release --no-build
    dotnet format FleetWatch.slnx --verify-no-changes --no-restore
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Open the local URL, confirm both modules and the language toggle, and use Ctrl+C to stop. Tests use temporary directories and an in-process test server. They make no equipment queries. CI runs on Windows and Linux. Compiler and NuGet warnings fail the build. Update dependency versions in Directory.Packages.props and regenerate and review lock files together.

## Configuration reference

Start with [the example](../../config/appsettings.example.json) and copy it to an external deployment directory. Set FLEETWATCH_CONFIG to its absolute path or use --deployment-config. A missing or malformed explicit file fails startup. Environment variables such as FleetWatch__DemoMode override JSON. Command-line settings take precedence over those variables. Restart after changing settings. The authorized Settings page edits only safe numeric fields in the selected external file.

| Key under FleetWatch | Default | Behavior |
|---|---|---|
| DemoMode | true | Seeds only synthetic inventory in demo.db. False opens a separate, initially empty inventory.db. |
| DataDirectory | FleetWatch under the current account's local application-data directory | Absolute directory that must be writable by the application. Keep it outside the checkout and off a network share. |
| StaleAfterSeconds | 180 | 30 to 86,400 seconds. Freshness is measured from the last successful observation. |
| Branding:OrganizationName | FleetWatch | Optional plain-text display name of up to 80 characters. |
| Branding:LogoPath | no custom logo | Optional absolute path to a local PNG up to 1 MiB and 2,048 pixels per side. The UI falls back to its text identity when the image is missing, unreadable, or fails format checks. |
| Branding:AccentColor | #2563eb | Optional six-digit hexadecimal color with a leading #. Invalid colors fall back to the default. |

The UI supports en and pt-BR, remembers the language in a cookie, and defaults to English when no supported culture is resolved. Dates use the selected locale and appear in UTC. Use loopback for development. Remote operator access requires HTTPS and the intended role.

## Troubleshooting

- SDK selection fails: run dotnet --list-sdks and check the feature band against global.json.
- Startup rejects settings: verify the absolute configuration and storage paths, numeric ranges, and write permissions on the data directory.
- Empty dashboard: check DemoMode, the inventory, and the active filters. Turning demo off does not enable live collection.
- Old demo data: the fixed stale scenarios stay stale by design. Start with a new data folder to reset the demo.
