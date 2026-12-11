# MVP campaign tracker

Milestone 00 was approved. The full campaign is authorized; stage boundaries track evidence and dependencies. Production scans and maintenance remain outside development authorization.

| Stage | Depends on | Exit evidence | Status |
|---|---|---|---|
| Shared monitoring | Foundation | SQLite migrations, attempt and observation persistence, bounded scheduling, timeout/recovery/retention tests, collector readiness. | Implemented and tested |
| Printers | Shared model | Standard read-only SNMP tested on loopback, visible supplies and suspected replacements in the demo. | Implemented. Hardware pilot pending |
| Totems | Shared model | Separate component checks, grouped inventory, fake CIM session and queue exercises. | Implemented. Windows credentials and hardware pilot pending |
| Operator workflows | Shared model | Actual HTTP tests for inventory, CSV, authentication/CSRF, settings, maintenance, persisted history and locale switching. | Implemented and tested with synthetic data |
| Deployment and QA | Working modules | Release build and publish, reversible backup/restore tests, Windows script tests with fake SCM, browser workflow inspections. | Verified locally. Real service installation pending |
| Release review | All above | Independent review, corrective tests, all outgoing commits screened, remote and CI verified at handoff. | Reviewed. See GitHub Actions for published CI |

The owner approved the [MIT License](../../LICENSE). External validation is pending for representative printers and Windows stations under approved identities. No live restart is part of QA.

## Local evidence

- Release build completed with zero warnings and errors. All 93 xUnit cases passed with no skips. Locked restore succeeded, NuGet reported no known vulnerable direct or transitive dependencies, and Windows synthetic service script tests passed.
- One synthetic run read 500 device snapshots using 1,000 indexed SQLite lookups in about 11 ms with roughly 1.6 MiB of measured process allocations. This is a single local measurement and excludes HTTP rendering, network latency, and disk seeding.
- Browser QA checked English and Brazilian Portuguese, printer filtering, black-toner sorting, and device history. Authenticated workflow tests separately covered inventory imports and settings edits.
- A retired ID, a rotated credential, and a stale fast collector under a different slow collector each have regression coverage after the independent review.
