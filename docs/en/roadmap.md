# Roadmap

[Português (Brasil)](../pt-BR/roteiro.md)

| Milestone | Deliverable and exit criteria |
|---|---|
| 00 — Project Foundation & Engineering Baseline | Local build, synthetic dashboard for both modules, configuration and localization, inventory persistence, tests, CI, and owner review. |
| 01 — Shared Monitoring Core | Bounded, independently scheduled collection jobs, collector health, persistence of attempts and observations, read-only adapter interfaces, retention, and synthetic recovery tests. |
| 02 — Printer Monitoring | Authorized pilot across representative printers. Reachability, latency, SNMP supply levels, thresholds, suspected replacements, searchable and sortable inventory, and CSV export. |
| 03 — Totem Monitoring | Authorized Windows pilot with a service identity. Reachability, sessions, configurable application checks, printer queues, clocks and displays, and device events. |
| 04 — Unified Dashboard & Operational History | Cross-module priority view, history, and freshness. Keep suspected events distinct from confirmations and show meaningful failure reasons. |
| 05 — Deployment, Configuration & Administration | Service setup and recovery, backups and restores, authorization, and deployment diagnostics. Design the separately authorized maintenance workflow. |
| 06 — MVP Validation & Public Release | Verify both modules against parity criteria, review the public tree and history, finalize owner-approved licensing and distribution, and validate release installation and rollback. |

The order is provisional. The two adapters can be investigated in parallel after the shared contracts work. Validate the totem service identity early so WMI access does not hold up the MVP. Both modules must pass validation before replacing the legacy dashboards. Start Milestone 01 only after the owner reviews Milestone 00.
