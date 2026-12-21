# FleetWatch

[Português (Brasil)](README.pt-BR.md)

FleetWatch is a lightweight, self-hosted, modular infrastructure monitoring platform for IT teams. **Printers** and **Totems** are both required for the MVP. Totems include Windows kiosks, display panels, and simpler devices such as clocks.

FleetWatch includes read-only ICMP/SNMP printer monitoring and Windows station inspection, persistent inventory and history, an operational dashboard, and role-gated administration. The default synthetic demo exercises both modules without reaching a real device. Windows Service scripts are included. Live hardware and the intended Windows service identity still require an authorized pilot.

## Windows x64 portable

Double-click `FleetWatch.cmd` inside **FleetWatch-Portable**. The dashboard opens automatically. Keep the server window open. Use `Stop-FleetWatch.cmd` to stop before copying the whole folder to a trusted PC. To build or update this folder from source, run `Build-Portable.cmd` with the .NET 10 SDK. [Portable data and credentials](docs/en/operations.md#moving-the-local-dashboard-windows-x64).

## Quick start

Install Git and the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/windows). The repository pins the 10.0.4xx feature band in global.json.

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Open [localhost:5078](http://localhost:5078). Use the language links in the header to switch between English and Brazilian Portuguese. Demo mode is enabled by default and uses reserved documentation addresses. No device is contacted.

## Project guides

- [Scope, architecture, configuration, development, and troubleshooting](docs/en/guide.md)
- [Demo, module workflows, access, and Windows deployment](docs/en/operations.md)
- [MVP campaign evidence](docs/en/campaign.md)
- [Foundation decisions](docs/en/adr/0001-foundation.md) · [Monitoring runtime decisions](docs/en/adr/0002-monitoring-runtime.md)
- [Roadmap](docs/en/roadmap.md) · [Changelog](CHANGELOG.md)
- [Contributing](CONTRIBUTING.md) · [Security and privacy](SECURITY.md) · [Agent instructions](AGENTS.md)

FleetWatch is licensed under the [MIT License](LICENSE). Third-party dependencies retain their own licenses.
