# Decomposition readiness plan

Saved 2026-12-13. **D0 and D1 are done; D2 to D5 are not started.** The decision is [0016](decisions/0016-decomposition-readiness.md). Estimates assume 40 hours a week and are rough.

## Done means

An audit of a sample monolith shows which modules share which tables, lists what could not be determined, and suggests candidate seams, each with its evidence. The per-service report pack turns that into one section for each candidate part.

## Milestones

| Milestone | Days | Work | Done when |
|---|---|---|---|
| D0: Spikes and sample | 3 | A small sample with shared tables, written for this project. The spikes below | Each spike has a written result |
| D1: Tables from SQL | 5 | `Table` node, `READS` and `WRITES`, table names from SQL text in source and binaries, stored procedure calls | Each way of writing SQL in the sample is found, or listed as unknown |
| D2: Tables from mappings | 4 | Entity Framework and LINQ to SQL attributes and conventions, `.edmx` files, typed DataSets | Mapped entities resolve to tables. A name taken from a convention is marked `inferred` |
| D3: Show data sharing | 3 | Tables and shared tables in the report model, Markdown, SARIF where it applies and the web interface | A reader can see which modules share a table, and where the evidence is |
| D4: Seams | 6 | References between own types, Louvain groups, betweenness, both in the report model | The same input gives the same seams. A synthetic graph of 1 million lines finishes in acceptable time |
| D5: Service report pack | 4 | Private repository. One section per candidate part: what moves, what it still calls, shared tables, what to untangle first | The sample produces the report, and it states its limits |

Total: 25 working days. D1 to D3 are worth releasing without the rest.

## Spikes in D0

| Spike | Question | If it fails |
|---|---|---|
| Reading SQL | Can table names be read reliably from whole and partial SQL, including SQL Server and Oracle? Compare Microsoft's ScriptDom parser with a small tokenizer | Report only whole statements, and count the rest as unknown |
| SQL in binaries | How much SQL is still readable as string literals in IL, also when joined together? | Table usage needs source, and the report says so |
| Seam quality | Do Louvain groups on a public legacy application make sense to a reader? | Show coupling and shared tables only, without suggested groups |

### Results (2026-12-13)

| Spike | Result | What it changes |
|---|---|---|
| [Reading SQL](spikes/d0-reading-sql.md) | A tokenizer does better than ScriptDom on Oracle and partial SQL | D1: no new dependency. A name with a run-time prefix is reported as `inferred` (built) |
| [SQL in binaries](spikes/d0-sql-in-binaries.md) | 26 of 27 uses found on the sample; no real binaries measured | D1: follow string values through the method, in source and IL |
| [Seam quality](spikes/d0-seam-quality.md) | Groups read as features once hubs are set aside; they shift with visiting order | D4: list hubs separately, leave tests out, show how stable a group is (proposed) |

### D1 (2026-12-13)

Table and procedure uses are in the graph (schema 1.5); no report shows them until D3. Every SQL use in the sample monolith is found in source and in Debug and Release binaries, or listed as unknown. On BlogEngine.NET (source) it finds 24 tables, with their prefix set aside as `inferred`; the `FileStore*` tables are left for D2.

Limits found while building it:

- Branches are not followed: a string built differently in two branches is read as both, one after the other.
- In source, a `static readonly` string declared in another file is not read, so the table is reported as unknown.
- A command whose text comes from another method or from configuration is not seen.
- The audit of BlogEngine.NET took about 10 to 25% longer than before. Timings on the development machine vary, and nothing near 1 million lines has been measured.

## What is reported as unknown

- SQL whose table name is built at run time.
- What a stored procedure, view or trigger does inside the database. The call is recorded by name.
- Whether an ORM use reads or writes, where the code does not show it.
- Tables used by code that could not be read.

## Not in this plan

- Reading database schemas or stored procedure source.
- NHibernate and other mappers. Add them when a real estate needs one.
- Business domains, team structure, load and change frequency. Change frequency could later come from Git history.
- Changing or splitting any code ([0001](decisions/0001-audit-only.md)).

## Open questions

- Does this come before the Java adapter (roadmap v0.3), and which release number does it take?
- Louvain: a library or our own code? The D0 spike suggests our own.
- Should seams group types, or only whole modules in a first version?
