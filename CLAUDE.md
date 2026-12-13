# Legacy Migration Audit Tool

Working title. A product name will be chosen before publishing.

## What this is

An open-source, read-only **audit** tool for legacy application estates. It analyses source and binaries, builds one graph across technology stacks, and reports blockers, risks, NFR readiness indicators and a migration wave plan.

| Stack | From | Towards | Release |
|---|---|---|---|
| .NET | Framework 2.x onwards | .NET 10 (default, configurable) | v0.1 |
| Java | Legacy Java / app server | Spring Boot | v0.3 |
| Frontend | JavaScript | TypeScript | v0.4 |

What should set it apart: several stacks in one graph, evidence behind every finding, and it works on code that will not build.

## Non-goals

- It does not convert, rewrite or modify audited code. It gives remediation advice only.
- The LLM never parses code or creates findings. It only narrates them.
- It does not validate runtime behaviour (load, latency, failover, penetration testing) or a finished migration.

## Principles

- Parsing and analysis are deterministic.
- Every finding carries evidence: location and confidence (source or binary).
- Analyzers never need to know which language the code was written in.
- Unknown is reported as unknown (for example, test coverage with no coverage report).
- Source code does not leave the machine by default.
- Never commit client code. Test data is public or written for this project.

## Architecture

```
Source repos / binaries
        |
   Language adapters          separate processes: .NET, Java, TS/JS
        |  versioned JSON Lines in a common schema
        v
   Graph store (interface)    SQLite first, Neo4j later
        |
   Analyzers (C#)             blockers, waves, scoring, seams
        |
   LLM layer (v0.4)           summaries and plan narrative
        |
   Reports (v0.1) / local web UI (v0.2)
```

Core: C# on .NET 10, command line first.

The detailed design (schema, adapter protocol, storage, analyzers, security) is in [docs/architecture.md](docs/architecture.md). Read it before design or implementation work. Items marked "(proposed)" there are not yet agreed.

## Decisions

Details and rejected alternatives are in `docs/decisions/`. Add a new record when a decision changes; do not silently rewrite an old one.

| # | Decision |
|---|---|
| [0001](docs/decisions/0001-audit-only.md) | Audit only, read-only |
| [0002](docs/decisions/0002-core-in-dotnet.md) | Core in C# on .NET 10 |
| [0003](docs/decisions/0003-adapters-and-schema.md) | Out-of-process adapters, common graph schema, JSON Lines |
| [0004](docs/decisions/0004-sqlite-first.md) | SQLite first, Neo4j later |
| [0005](docs/decisions/0005-algorithms-in-csharp.md) | Graph algorithms in C#, not in the store |
| [0006](docs/decisions/0006-rules-and-scoring.md) | YAML rules, transparent scoring in S/M/L/XL bands |
| [0007](docs/decisions/0007-llm-narrates-only.md) | LLM narrates only; provider swappable; no source sent by default |
| [0008](docs/decisions/0008-reports-ui-licence.md) | HTML report first, React later, Apache-2.0 |
| [0009](docs/decisions/0009-nfr-readiness.md) | NFR readiness as a second rule family, with no pass/fail score |
| [0010](docs/decisions/0010-enterprise-readiness.md) | Fingerprints, SARIF and rule packs in v0.1; triage and CI mode in v0.4 |
| [0011](docs/decisions/0011-mono-cecil.md) | Mono.Cecil for reading assemblies |
| [0012](docs/decisions/0012-ui-in-v0.2.md) | Web UI moves to v0.2; Java and later releases move down one |
| [0013](docs/decisions/0013-run-audits-from-ui.md) | Audits can be started from the web UI, with a key printed by `ui` |
| [0014](docs/decisions/0014-module-identity-and-libraries.md) | Projects sharing an assembly name stay separate; third-party DLLs are listed, not audited |
| [0015](docs/decisions/0015-core-and-add-on-packs.md) | Open core; NFR rules and HTML, PDF and Word reports are a private add-on pack |
| [0016](docs/decisions/0016-decomposition-readiness.md) | Decomposition readiness: table usage and seams in the core, the service report in a pack ([plan](docs/plan-decomposition.md)); partly changed by 0017 |
| [0017](docs/decisions/0017-table-usage-in-a-pack.md) | Table usage is an add-on pack, plugged into the .NET adapter and the report |

## Roadmap

Estimates assume 40 hours a week. They are rough; revisit them after v0.1.

- **v0.1 (about 4 weeks):** common schema, .NET adapter (C# source and compiled assemblies), SQLite store, 15-20 blocker rules, about 10 NFR rules (scalability, observability, security), config file and connection usage, wave plan report (HTML and Markdown), SARIF export, stable finding fingerprints, external rule packs, small Web Forms + WCF sample.
- **v0.2 (not estimated):** local web UI in React (`legacyaudit ui`) with Help, report download as PDF, Word, Markdown, HTML and SARIF, and printing.
- **v0.3 (about 3 weeks):** Java adapter (source and bytecode, Maven and Gradle), seam detection (Louvain, betweenness), Struts or Spring 3 sample.
- **v0.4 (about 4 weeks):** JS/TS adapter with a "type-ability" score, LLM narrative layer, jQuery sample.
- **v0.5 (not estimated):** finding triage, baseline and trend, CI mode, CSV export.
- **Later:** Neo4j store, VB.NET source, database analysis, cross-application view and more (see architecture, section 18).
- **Not planned for now:** single sign-on, role-based access, multi-tenancy, hosted service.

The v0.1 milestone plan is in [docs/plan-v0.1.md](docs/plan-v0.1.md). M0 (spike results in `docs/spikes/`), M1 (thin end to end), M2 (binaries and config), M3 (rules) and M4 (analysis and reports) and M5 (finish) are done, which completes the v0.1 plan. The v0.2 web interface ([0012](docs/decisions/0012-ui-in-v0.2.md)) is implemented. The roadmap items above include what now ships in the private add-on pack ([0015](docs/decisions/0015-core-and-add-on-packs.md)), expected beside this repository as `../legacy-migration-audit-pack`; run its tests after changing the report model, the analyzers or the shared test helpers. The tables pack (`../legacy-migration-audit-tables-pack`, [0017](docs/decisions/0017-table-usage-in-a-pack.md)) also depends on the adapter's extension interface.

## Assumptions

Not yet verified. Correct them here when they turn out to be wrong.

- Target scale is about 1 million lines and 100 projects, and SQLite with in-memory analysis can handle it. A synthetic graph of that size works (M5); extraction from that much code is not measured.
- What held on the small M0 sample also holds on real estates: Mono.Cecil gives enough detail when source will not build, and Roslyn is useful when references are missing.
- The v0.1 wave plan includes effort and risk bands, from the metrics available at that point.
- The repository is public at https://github.com/prasadramu20/legacy-migration-audit-tool (from 2026-12-11).

## Open questions

- Product name.
- Which release gets dead code, orphaned modules and layering violations? (Cycle detection is needed in v0.1 for waves.)
- Where the tool gets .NET Framework reference assemblies on a user's machine.
- Louvain in C#: use a library or write it?
- Java and Maven were not on PATH on the development machine (December 2026); needed for v0.3.

## Environment

Windows 11, PowerShell. Present: .NET SDK 10, Node, Docker Desktop, Git.

Run from the repository root:

```powershell
dotnet build            # solution: src, adapters, tests
dotnet test
npm --prefix ui run build   # web interface into ui/dist, copied beside the CLI on the next dotnet build
dotnet run --project src/Audit.Cli -- ui   # runs and reads audits; open the printed address, with its key
dotnet run --project src/Audit.Cli -- run samples/legacy-estate   # writes audit.db and audit-report/
dotnet build samples/build/Shop.Billing   # sample binaries, copied to legacy-estate/deployed; also Shop.Web and Shop.Services
```

`samples/` and `spikes/` are outside the solution. `samples/legacy-estate/` is deliberately bad code and must not build as it stands.

## Initial design (as first proposed)

Kept for history. Where it differs from the decisions above, **the decisions win**: the store is SQLite first (not Neo4j), and graph algorithms run in C# (not Cypher).

> Source repos / binaries → Language adapters (plugins: .NET, Java, TS/JS; emit a common schema) → Graph store (Neo4j; nodes + edges) → Analyzers (Cypher + algorithms; hotspots, seams, blockers) → LLM layer (summaries, plan; narrates findings, never parses) → Reports + UI (wave plan, risk register, diagrams)

**Common graph schema.** Define it before any adapter. Nodes: Repo, Module, Namespace, Type, Method, Package, ExternalApi, DataStore, Endpoint. Edges: CONTAINS, CALLS, DEPENDS_ON, USES_API, READS/WRITES, EXPOSES. Every adapter maps to this, so the analysis never needs to know the language.

**Adapters.** Each one is a plugin with a small interface (discover, extract, emit).

- .NET: Roslyn for source. For old Framework 2.x/3.5 code that won't compile on a modern machine, add a second path that reads compiled assemblies with Mono.Cecil or System.Reflection.Metadata. Legacy estates often can't be built, so this fallback is what makes the tool useful in real life.
- Java: JavaParser or Spoon for source, and ASM or jdeps for bytecode. Read Maven and Gradle files for dependencies.
- JS to TS: the TypeScript compiler API (it can analyze JS with allowJs) and tree-sitter. Add a "type-ability" score per module to show how hard the conversion will be.

**Analyzers.** This is where the value is.

- Migration blockers, matched against a rules catalogue. For .NET: System.Web, Web Forms, WCF, Remoting, AppDomains, GAC, COM interop, BinaryFormatter. For Java: EJB, JSF, JAX-WS, javax→jakarta, app-server-specific APIs.
- Seams for a strangler-fig approach, found with community detection (Louvain) and betweenness centrality on the graph. This is a good use of graph algorithms and the part most worth showing off.
- Dead code and orphaned modules, plus cycles and layering violations.
- Migration waves: a topological order of the dependency graph, so leaf modules go first.
- Effort and risk scoring per module, from size, complexity, blocker count and test coverage.

**LLM layer.** It writes the plain-language findings, drafts the wave plan and suggests how to split a module. Parsing stays deterministic, which also keeps the tool credible and cheaper to run. Make the provider swappable (OpenAI-compatible endpoint or local model) so people can run it without Azure or Gemini accounts.

**Initial choices.**

- Neo4j Community in docker compose, with the graph store behind an interface. Memgraph or a Kuzu/SQLite fallback would let people try it with zero setup.
- Write it in .NET (C#). Roslyn is native to it, and it matches the author's strengths. The Java and TS adapters can run as small sidecar processes that emit JSON in the common schema. A polyglot adapter protocol is a good architecture story in itself.
- Include a sample legacy estate as test data: a tiny Web Forms and WCF app, a Struts or Spring 3 app, and a jQuery app. That gives the demo something to show without needing anyone's real code.

**Initial scope.**

- v0.1: .NET adapter only (Framework to .NET 10), the graph, the blocker rules and a wave plan report. Ship it.
- v0.2: Java adapter and the seam detection.
- v0.3: JS/TS adapter, the LLM narrative layer and a small UI.
