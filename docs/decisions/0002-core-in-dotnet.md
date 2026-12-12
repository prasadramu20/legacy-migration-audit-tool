# 0002: Core in C# on .NET 10

Status: accepted (2026-12-11)

## Decision

Write the core, analyzers, reports and .NET adapter in C# on .NET 10, as a command line tool first.

## Reasons

- Roslyn is native to .NET.
- It matches the author's strengths.
- .NET 10 is a long-term support release.

## Rejected

- Java or TypeScript core: weaker fit for the first adapter.
