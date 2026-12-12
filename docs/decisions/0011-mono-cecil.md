# 0011: Mono.Cecil for reading assemblies

2026-12-11. Accepted.

## Decision

The binary path of the .NET adapter uses Mono.Cecil.

## Why

The [M0 spike](../spikes/m0-assembly-reading.md) found every planted blocker with it, including IL call targets and line numbers from portable PDBs.

## Rejected

`System.Reflection.Metadata`: built into .NET, but we would have to write IL instruction decoding ourselves. It was not tried in the spike.

## Revisit if

Cecil fails on real legacy assemblies (Windows PDBs and mixed-mode are untested), or is too slow or memory-hungry at the target scale.
