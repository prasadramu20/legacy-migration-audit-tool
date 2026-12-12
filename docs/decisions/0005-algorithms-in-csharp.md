# 0005: Graph algorithms in C#

Status: accepted (2026-12-11)

## Decision

Load the graph into memory and run cycle detection, wave ordering, community detection and centrality in C#.

Waves: collapse each strongly connected component into one unit, then order the resulting acyclic graph so that leaf dependencies go first.

## Reasons

- The store stays swappable.
- No dependency on Neo4j plugins.
- Algorithms can be unit tested without a database.
- Legacy code usually has cycles, so a plain topological sort is not enough.

## Rejected

- Cypher plus Neo4j Graph Data Science.
