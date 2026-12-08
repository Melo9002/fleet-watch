# ADR 0001 — FleetWatch foundation

[Português (Brasil)](../../pt-BR/adr/0001-fundacao.md)

**Status:** accepted for Milestone 00. Live integration and production deployment are pending.

## Decision

Use C# on .NET 10 LTS, ASP.NET Core Razor Pages, SQLite through the lightweight Microsoft.Data.Sqlite provider, and xUnit. Maintain one deployable web application with internal Core, Storage, and Web boundaries. Place printer and totem data shapes in separate modules with a common attempt and observation contract. For now, synthetic observations are composed in the web host, and SQLite persists inventory only.

Use resource files and ASP.NET Core request localization for the UI. Load optional deployment settings and a bounded local PNG separately from tracked source. Use the same build and tests on Windows and Linux. Treat restart operations as a future, independently authorized workflow.

## Rationale and alternatives

Windows service hosting fits unattended intranet deployment, and the synthetic build can run without Windows management APIs. Razor Pages keeps the UI and server in one deployable app. Local SQLite suits a single host and avoids provisioning a database service. The standard provider and explicit SQL cover the current inventory table without introducing an ORM.

FastAPI could serve the same product with a Windows adapter and a separate decision about service supervision. A dedicated SPA would add a build and deployment layer for functionality the initial server-rendered dashboard can provide. A client-server database is a better option when the database must be remote or several independent writers need substantial concurrent throughput.

## Consequences

Validate Windows service identity, WMI behavior, and representative SNMP devices before committing to live adapters. Schedule collections independently and bound concurrency when implementing them. Keep live publication and maintenance behind authorization. Track schema migrations and retention when adding persisted readings and events.
