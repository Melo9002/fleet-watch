# FleetWatch development and configuration guide

[Português (Brasil)](../pt-BR/guia.md)

## Vision and scope

FleetWatch helps technicians find devices needing attention and understand why a reading is current, stale, or unavailable. Both device modules share inventory, collection timing, persistence, and dashboard conventions.

- Printers will use reachability and latency checks, SNMP consumable levels, configurable thresholds, history, suspected replacements, and inventory search, sorting, filtering, and export.
- Totems will support reachability and latency, Windows sessions, configurable process checks, attached printer queues, and history. A clock can have reachability alone. Maintenance will require separate authorization from read-only collection.
- Milestone 00 runs synthetic examples and establishes contracts. It contains no live collector or maintenance control.

## Structure

| Directory | Responsibility |
|---|---|
| src/FleetWatch.Core | Shared observation, attempt, event, collector, and inventory types. Separate printer and totem payloads. No web, storage, or protocol dependencies. |
| src/FleetWatch.Storage | Parameterized SQLite inventory initialization and queries. No UI or network calls. |
| src/FleetWatch.Web | Startup, settings, localization, branding, synthetic scenarios, and Razor Pages. |
| tests/FleetWatch.Tests | xUnit tests for behavior and in-process HTTP and SQLite integration. |
| config, docs | Synthetic example settings and bilingual documentation. |

The dashboard reads inventory from SQLite and uses the bundled fixture to reconstruct demonstration observations. Fixture ages are anchored at process startup, so the display becomes stale if enough time passes. Latest observations and failed attempts have separate timestamps. An error retains the last successful reading and never changes device condition. Collector availability is independent of device state. Event certainty is modeled separately from severity. Persistent telemetry, queries, and event review are future work.

## Development and QA

Install Git and a matching .NET 10 SDK. Run these from the checkout root:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet build FleetWatch.slnx --configuration Release --no-restore
    dotnet test FleetWatch.slnx --configuration Release --no-build
    dotnet format FleetWatch.slnx --verify-no-changes --no-restore
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Open the local URL, confirm both modules and the language toggle, and use Ctrl+C to stop. Tests use temporary directories and an in-process test server. They make no equipment queries. CI runs on Windows and Linux. Compiler and NuGet warnings fail the build. Update dependency versions in Directory.Packages.props and regenerate and review lock files together.

## Configuration reference

Start with [the example](../../config/appsettings.example.json) and copy it to an external deployment directory. Set FLEETWATCH_CONFIG to its absolute path, or omit the variable for defaults. An explicitly configured missing or malformed file fails startup. Environment variables such as FleetWatch__DemoMode override JSON. Command-line settings take precedence over those variables. Restart the app after changing configuration.

| Key under FleetWatch | Default | Behavior |
|---|---|---|
| DemoMode | true | Seeds only synthetic inventory in demo.db. False opens a separate, initially empty inventory.db. |
| DataDirectory | FleetWatch under the current account's local application-data directory | Absolute directory that must be writable by the application. Keep it outside the checkout and off a network share. |
| StaleAfterSeconds | 180 | 30 to 86,400 seconds. Freshness is measured from the last successful observation. |
| Branding:OrganizationName | FleetWatch | Optional plain-text display name of up to 80 characters. |
| Branding:LogoPath | no custom logo | Optional absolute path to a local PNG up to 1 MiB and 2,048 pixels per side. The UI falls back to its text identity when the image is missing, unreadable, or fails format checks. |
| Branding:AccentColor | #2563eb | Optional six-digit hexadecimal color with a leading #. Invalid colors fall back to the default. |

The UI supports en and pt-BR and defaults to English when no supported culture is resolved. The header sets the culture explicitly. Dates use the selected locale and are displayed in UTC. The web demo uses loopback HTTP for development. Do not expose it as a production service while authentication and deployment controls are pending.

## Troubleshooting

- SDK selection fails: run dotnet --list-sdks and check the feature band against global.json.
- Startup rejects settings: verify the absolute configuration and storage paths, numeric ranges, and write permissions on the data directory.
- Empty dashboard: check DemoMode. Turning it off does not enable live monitoring.
- Old demo data: a restart resets the example observation times. Existing synthetic inventory persists in demo.db. Point test runs at a temporary data folder for a clean setup.
