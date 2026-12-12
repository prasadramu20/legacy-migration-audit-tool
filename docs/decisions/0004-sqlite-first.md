# 0004: SQLite first, Neo4j later

Status: accepted (2026-12-11)

## Decision

Store the graph in SQLite (node and edge tables) behind a graph store interface. Add a Neo4j implementation later. Tests use SQLite's in-memory mode.

## Reasons

- No Docker or database server needed to try the tool.
- Analysis runs in C# (see 0005), so the store only saves and queries.

## Consequences

- No graph browser, and ad hoc multi-hop queries are awkward in SQL.
- The interface must not expose SQL or Cypher to callers, or Neo4j will be hard to add.
- Every node and edge carries a scan ID. Neo4j Community offers only one user database, so this also keeps scans apart there.

## Rejected

- Neo4j first: was recommended for graph exploration, deferred by the author. .NET support is not the issue; the official `Neo4j.Driver` package exists.
- Kuzu: believed to be archived since late 2025 (check before reconsidering).
- Memgraph: still needs a server.
