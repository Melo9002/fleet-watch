# FleetWatch

[Português (Brasil)](README.pt-BR.md)

FleetWatch is a lightweight, self-hosted, modular infrastructure monitoring platform for IT teams. **Printers** and **Totems** are both required for the MVP. Totems include Windows kiosks, display panels, and simpler devices such as clocks.

Milestone 00 includes a bilingual Razor Pages dashboard with synthetic devices, SQLite inventory, monitoring contracts, deployment configuration, and optional branding. Live collectors, historical observations, replacement detection, operator actions, and installation as a Windows Service are planned.

## Quick start

Install Git and the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/windows). The repository pins the 10.0.4xx feature band in global.json.

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Open [localhost:5078](http://localhost:5078). Use the language links in the header to switch between English and Brazilian Portuguese. Demo mode is enabled by default and uses reserved documentation addresses. No device is contacted.

## Project guides

- [Scope, architecture, configuration, development, and troubleshooting](docs/en/guide.md)
- [Architecture decisions](docs/en/adr/0001-foundation.md)
- [Roadmap](docs/en/roadmap.md) · [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md) · [Security and privacy](SECURITY.md) · [Agent instructions](AGENTS.md)

The project owner has not selected a software license. Consult the owner before redistributing source or binaries.
