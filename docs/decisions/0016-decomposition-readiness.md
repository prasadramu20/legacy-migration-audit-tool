# 0016: Decomposition readiness: the evidence in the core, the service report in a pack

Date: 2026-12-13. Status: accepted; where table usage is supplied is changed by [0017](0017-table-usage-in-a-pack.md). The work is planned in [plan-decomposition.md](../plan-decomposition.md).

## Context

People modernising a monolith ask where it can be split. The tool reports dependency cycles and coupling between modules. It does not know which code uses which data, and it suggests no split points. In a monolith, shared tables are often harder to separate than code.

## Decision

- The tool reports **decomposition readiness**: evidence for and against splitting, per candidate part. It gives no "microservices readiness" score and does not say that an estate should be split. Keeping a modular monolith is a valid outcome.
- The core finds **table usage**: which code reads or writes which table. Where it cannot tell (SQL built at run time, stored procedure contents, a mapping it cannot read), it says unknown.
- The core computes **candidate seams** with the graph algorithms of [0005](0005-algorithms-in-csharp.md), and always presents them as suggestions. A fixed seed makes them reproducible.
- The core puts both in the report model and in its built-in reports.
- The **per-service report** (what would move, what it would still call, which data it shares, what to untangle first) comes in an add-on pack, as a report format ([0015](0015-core-and-add-on-packs.md)).
- No rule pack is added for this. Transactions, session state, caching and shared static state are already covered by existing rules.

## Reasons

- Seams drawn from code alone can cut through a shared table and mislead.
- Table usage is useful by itself: it shows where modules share data, whether or not anything is split.
- A report format can already be supplied by a pack. Because the core does the analysis, packs need no way to add analyzers.

## Consequences

- The schema gains a `Table` node, with `READS` and `WRITES` edges to it. Until now these edges were meant to point at a `DataStore`, and no adapter emits them.
- The .NET adapter must also record references between the estate's own types. Today it records calls, inheritance and interfaces between them, which is too thin a graph for seams.
- Table names are stored. SQL text and the values in it are not.
- Static analysis cannot see business domain boundaries, team structure, load or how often parts change. The report says so.
- Seam detection is planned for .NET ahead of the Java adapter's release. Whether this moves Java is still open.

## Rejected

- A single readiness score: it would read as advice to split, on evidence that cannot support it.
- A new extension point for analyzers in packs: not needed, and it would run more add-on code against the graph.
- The graph algorithms in the paid pack: the architecture already places them in the core.
- Seams first, data later: the first suggestions could not be trusted.
