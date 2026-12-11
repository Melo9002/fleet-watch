# ADR 0002 — Monitoring runtime and operator boundaries

[Português (Brasil)](../../pt-BR/adr/0002-monitoramento.md)

**Status:** implemented in the MVP campaign. Physical devices and Windows Service registration still need separate validation.

## Decision

Run one ASP.NET Core host with independent printer and totem collection loops. The scheduler supplies cooperative deadlines, cancellation, bounded concurrency, and exact target allowlisting. The demo uses the same inventory and monitoring store without opening network collectors. Printer-MIB normalization and Windows station profile interpretation remain in their adapters.

Store inventory, attempts, collector runs, alerts, events, and maintenance audit in SQLite. Apply numbered monitoring migrations transactionally. Track attempts and the latest successful observations separately, and keep collector readiness independent of individual device outcomes. Stale readings are displayed as old. A failed query cannot open or clear a device-health alert by itself. Device IDs identify a stable module, category, and address, and are retired after removal to prevent historical misattribution.

Use browser sessions with password-hash-based role accounts and separate policies for inventory/settings and maintenance. A credential or role change invalidates previously issued tickets when the service restarts. Maintenance needs an explicit capability flag, a signed single-target confirmation, and an audit record. Live dispatch does not verify the resulting reboot.

## Why

One service keeps startup, updates, testing, and backup understandable for a small IT team. Distinct loops let one slow protocol leave the other module operational. Persisting observations and attempts separately prevents the operator from mistaking a timeout for device failure. Keeping target selection and authorization outside collectors prevents accidental or unauthorized maintenance.

An external message broker, general metrics datastore, or independent deployment for each module adds operational cost that is unnecessary for the initial single-host fleet. This release retains limited history and exposes a readable table. Independent uptime checks and a secured external alert delivery workflow can be evaluated separately.
