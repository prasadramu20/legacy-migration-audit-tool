# 0017: Table usage is an add-on pack; the core gets two extension points

Date: 2026-12-13. Status: accepted. Changes parts of [0016](0016-decomposition-readiness.md).

## Context

0016 put table usage (which code reads and writes which table) in the core. The author now offers it as part of the paid add-ons. Packs could supply only rules and report formats ([0015](0015-core-and-add-on-packs.md)), and reading table usage happens while the code is analysed.

## Decision

- Finding table usage, and reporting it, is supplied by an add-on pack.
- A pack may run code inside the .NET adapter, in `Audit.Extract.*.dll`, implementing `IDotNetExtension`. It is called for each source file and each compiled method, and is given the node the core records that code against.
- A pack may add a section to the report, in `Audit.Addon.*.dll`, implementing `IReportSection`. The reports and the web interface show it.
- The schema keeps the `Table` and `Procedure` node types, so that the store and analyzers know them.
- Without the pack, the report says table usage was not assessed.
- Candidate seams stay in the core. They use table sharing when the graph holds it, and say that they ignore data when it does not.

## Consequences

- A pack is code that runs with the user's rights in both processes. Packs are read only from the add-ons folder, never from the audited folder.
- An extension that fails is reported in the diagnostics, and the audit goes on.
- The adapter's extension interface is now something a core change can break.

## Rejected

- The pack as a second adapter process: it would parse everything twice and repeat the core's node IDs.
- Leaving table usage in the core.
