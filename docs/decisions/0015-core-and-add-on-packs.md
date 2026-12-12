# 0015: Open core, with add-on packs outside this repository

Status: accepted (2026-12-12)

## Decision

- This repository holds the core, under Apache-2.0: adapters, graph store, analyzers, the migration blocker rules, Markdown and SARIF reports, command line and web interface.
- The NFR readiness rules and the HTML, PDF and Word reports are supplied as an add-on pack kept in a private repository, not under Apache-2.0.
- A pack is a folder under `addons/` beside the program, or under the folder `LEGACYAUDIT_ADDONS` names. It may hold rule packs in `rules/` and report formats in `Audit.Addon.*.dll`, which implement `IReportFormat`.
- Without a pack, NFR readiness is reported as not assessed, never as clean.

This changes [0008](0008-reports-ui-licence.md), where the HTML report was part of the tool, and where NFR rules ship in [0009](0009-nfr-readiness.md).

## Reasons

- The author wants to offer the add-ons as part of consulting work.
- Rules are already data. Report formats needed one small interface.

## Consequences

- A report format add-on is code and runs with the user's rights. Packs are never looked for in the audited folder.
- The pack is built against the core's source, so a change to the report model can break it.
- The engine that the NFR rules need (constructs, `scope: web`, `absent`) stays in the core, so anyone can write their own NFR rules.
- Versions published before this decision contained the add-ons under Apache-2.0. Copies already taken keep that licence.
- Without a pack there is no print preview in the web interface.

## Rejected

- Keeping all rules and formats public.
- Moving only the NFR rules.
