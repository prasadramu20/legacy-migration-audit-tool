# 0003: Out-of-process adapters and a common graph schema

Status: accepted (2026-12-11)

## Decision

Each language adapter is a separate process (discover, extract, emit) that writes versioned JSON Lines in a common schema. The .NET adapter follows the same contract. The schema is defined before any adapter.

Starting point for the schema:

- **Nodes:** Repo, Module, Namespace, Type, Method, Package, ExternalApi, DataStore, Endpoint, Finding, Rule
- **Edges:** CONTAINS, CALLS, DEPENDS_ON, USES_API, READS, WRITES, EXPOSES, INHERITS, IMPLEMENTS
- **Attributes:** stable ID, source location, confidence (source or binary), schema version, scan ID

The edges that link a Finding to its Rule and to the code it concerns still need to be defined.

## Reasons

- Analysis stays independent of language.
- Adapters can be written in the language whose tooling is best.
- Files can be inspected and replayed when debugging.
- An audit must show evidence for every claim.

## Rejected

- In-process .NET plugins: would not work for Java or TypeScript tooling.
- Adapters writing straight to the database: ties every adapter to one store.
