# Architecture and Design

Legacy Migration Audit Tool (working title). Last updated 2026-12-11. Milestones M1 to M5 ([plan](plan-v0.1.md)) and the v0.2 web interface are implemented; later releases are not.

**How to read this.** Sections describe the design. Items marked **(proposed)** are detail added beyond what has been agreed; treat them as open to change until implemented or recorded in `decisions/`. Unmarked items follow the accepted decisions or the initial design.

## Contents

1. [Purpose and scope](#1-purpose-and-scope)
2. [Quality goals and constraints](#2-quality-goals-and-constraints)
3. [System overview](#3-system-overview)
4. [Graph schema](#4-graph-schema)
5. [Adapter protocol](#5-adapter-protocol)
6. [Adapters](#6-adapters)
7. [Storage](#7-storage)
8. [Analyzers](#8-analyzers)
9. [Rules catalogue](#9-rules-catalogue)
10. [Effort and risk scoring](#10-effort-and-risk-scoring)
11. [LLM layer](#11-llm-layer)
12. [Reports and UI](#12-reports-and-ui)
13. [Command line](#13-command-line)
14. [Security and privacy](#14-security-and-privacy)
15. [Errors and partial results](#15-errors-and-partial-results)
16. [Testing](#16-testing)
17. [Solution layout](#17-solution-layout)
18. [Roadmap](#18-roadmap)
19. [Risks](#19-risks)
20. [Open questions](#20-open-questions)

## 1. Purpose and scope

A read-only audit of a legacy application estate. It answers:

- What is there? (repositories, modules, dependencies, data stores, endpoints)
- What blocks migration, and where is the evidence?
- Which non-functional risks does the code show?
- Where can the system be split safely?
- In what order should modules move, and how large is each step?

| Stack | Source | Target | Release |
|---|---|---|---|
| .NET | Framework 2.x onwards | .NET 10 by default, configurable | v0.1 |
| Java | Legacy Java and app server | Spring Boot | v0.3 |
| Frontend | JavaScript | TypeScript | v0.4 |

**Out of scope:** converting or modifying code, running audited code, validating runtime behaviour or a finished migration, person-day estimates, and (for now) VB.NET source and stored procedure analysis.

## 2. Quality goals and constraints

| Goal | What it means here |
|---|---|
| Works on unbuildable code | A failed build or missing reference lowers confidence; it does not stop the audit |
| Evidence | Every finding points to a location and states its confidence |
| Reproducible | Same input, configuration and version give the same findings |
| Language independent analysis | Analyzers read only the common schema |
| Easy to try | No Docker or database server needed |
| Private | Source stays on the machine by default |
| Scale | About 1 million lines and 100 projects (unverified assumption) |

Constraints: one developer at about 40 hours a week; Windows 11 development machine; Apache-2.0 licence.

## 3. System overview

```mermaid
flowchart TD
    IN[Source repos and binaries] --> A1[".NET adapter (v0.1)"]
    IN --> A2["Java adapter (v0.3)"]
    IN --> A3["JS/TS adapter (v0.4)"]
    A1 --> J[Versioned JSON Lines]
    A2 --> J
    A3 --> J
    J --> ING[Ingest: validate, merge]
    ING --> S[("Graph store: SQLite first, Neo4j later")]
    S --> AN[Analyzers in C#]
    RC[YAML rules] --> AN
    AN --> S
    S --> R["HTML and Markdown reports (v0.1)"]
    S --> API["ASP.NET Core, loopback only (v0.2)"]
    API --> UI[React UI]
    S --> LLM["LLM narrative, optional (v0.4)"]
    LLM --> R
```

### Pipeline

| Stage | Input | Output |
|---|---|---|
| Discover | Root folder and configuration | List of units (solutions, projects, assemblies) |
| Extract | Units | JSON Lines files |
| Ingest | JSON Lines | Validated, merged graph in the store |
| Analyze | Graph and rules | Findings, scores, waves |
| Report | Graph and findings | HTML and Markdown |

**(proposed)** Each stage can be rerun on its own, so analysis and reports do not require re-extraction.

## 4. Graph schema

The schema is the contract between adapters and everything else. It is defined before any adapter.

### Nodes

| Node | Meaning | Key attributes **(proposed)** |
|---|---|---|
| Repo | A scanned root | path, commit if available |
| Module | A deployable or buildable unit: project, assembly, jar, package | name, targetFramework, loc, outputType |
| Namespace | Namespace or Java package | qualifiedName |
| Type | Class, interface, struct, enum | qualifiedName, typeKind, loc, complexity |
| Method | Method, constructor, function | signature, loc, complexity |
| Package | Third-party dependency | ecosystem, name, version |
| ExternalApi | Platform or library API used | qualifiedName |
| DataStore | Database or other store | provider, redacted name |
| Table | A table or view named by code, one node per name across the estate (schema 1.5). Filled by an add-on | name |
| Procedure | A stored procedure or package call named by code (schema 1.5). Filled by an add-on | name |
| Endpoint | Exposed entry point: page, service, route | protocol, route or contract |
| Setting | A configuration entry that matters to migration or NFR rules | element, selected attributes, containsSecret |
| Finding | One rule match | severity, message, confidence |
| Rule | A catalogue entry | ruleId, version, family, category, pack |
| Construct | A code pattern an adapter recognises, one node per pattern | name |
| Assessment | Wave, metrics and scores of a module, and one for the estate (schema 1.3). Written by analysis | wave, cycle, effort, risk, fanIn, fanOut, coverage |

### Edges

| Edge | From → To |
|---|---|
| CONTAINS | Repo → Module → Namespace → Type → Method |
| CALLS | Method → Method; Type or Method → Procedure |
| DEPENDS_ON | Module → Module or Package; Type → Type |
| INHERITS | Type → Type |
| IMPLEMENTS | Type → Type (interface) |
| REFERENCES | Type → Type, between the estate's own types: a field, parameter, variable, new object or member used (schema 1.6) |
| USES_API | Type or Method → ExternalApi |
| READS, WRITES | Type or Method → Table |
| EXPOSES | Module or Type → Endpoint |
| VIOLATES **(proposed)** | Finding → Rule |
| AFFECTS **(proposed)** | Finding → any code node; Assessment → Module |
| HAS | Module, Type or Method → Construct, with the locations |

### Constructs

Some things rules look for are not uses of an API. Each adapter recognises them in its own language and reports them as `HAS` edges, so analyzers stay language independent (added in schema 1.2).

| Construct | Meaning |
|---|---|
| `emptyCatch` | A catch block with nothing in it |
| `silentCatch` | A catch block that neither throws, uses the exception nor calls something that looks like logging |
| `staticMutableState` | A writable static field, or a read-only one holding a mutable collection |
| `sqlConcatenation` | SQL text with a value joined into it by concatenation, formatting or interpolation. Part of a name, such as a table prefix, is not a value |
| `fileWriter` | A writer opened on a file, or on a stream not known to lead somewhere else, such as a network connection or memory |
| `hardcodedSecret` | A password or key in a literal. The value is never recorded |

These are name and text heuristics: they can miss cases and can be wrong. A module whose source could not all be read, and that has no binary, carries `analysis: partial`.

### Identity **(proposed)**

- A node ID is a hash of its kind and logical key: assembly or artifact, qualified name and, for methods, parameter types. File paths and line numbers are not part of it.
- The same ID from source and from a binary refers to the same thing. Ingest merges them and prefers source for location and metrics.
- Type and method keys are written as compiled metadata names them (``Ns.Outer+Inner`1``, `Ns.Type::Method(System.String)`), by both paths.
- IDs are stable across scans, which makes comparing two scans possible later. Rows are keyed by `(scanId, id)`.

### Evidence and confidence

| Confidence | Meaning |
|---|---|
| `source` | Resolved from source code |
| `binary` | Read from compiled metadata or IL |
| `inferred` **(proposed)** | Matched by name only, because a reference could not be resolved |

Location is a file with line and column, or an assembly with type and method for binaries.

### Versioning **(proposed)**

The schema uses `major.minor`. Adding optional attributes raises the minor version. Removing or changing meaning raises the major version, and ingest rejects a major version it does not know.

## 5. Adapter protocol

Each adapter is a separate process with three operations: **discover, extract, emit**. The .NET adapter uses the same contract as the others.

### Invocation **(proposed)**

```
<adapter> describe
<adapter> discover --root <dir> --config <file>
<adapter> extract  --root <dir> --config <file> --out <file.jsonl>
```

- `describe` returns name, version, languages and supported schema versions.
- Data goes to the output file. Logs go to stderr.
- Exit codes: `0` complete, `2` partial (some units failed), other values failed.

### Records **(proposed)**

```json
{"kind":"manifest","schema":"1.0","adapter":"dotnet","adapterVersion":"0.1.0"}
{"kind":"node","type":"Type","id":"t:9f2c","props":{"qualifiedName":"Shop.Web.CartPage","loc":212},"evidence":{"file":"Web/Cart.aspx.cs","line":12,"confidence":"source"}}
{"kind":"edge","type":"INHERITS","from":"t:9f2c","to":"x:system.web.ui.page","evidence":{"file":"Web/Cart.aspx.cs","line":12,"confidence":"source"}}
{"kind":"diagnostic","level":"warning","unit":"Web.csproj","message":"Reference not resolved: Vendor.Controls"}
{"kind":"end","nodes":1,"edges":1,"diagnostics":1}
```

As implemented in M1, the data of a `node`, `edge` or `diagnostic` record is nested under a property of that name, and every node and edge carries a list of evidence. A type that cannot be resolved is an `ExternalApi` node marked `unresolved`, with the qualified names the file's `using` directives allow in `candidates`; a rule that matches one of them reports `inferred` confidence.

The closing `end` record lets ingest detect a truncated file. An edge may name a node that appears later or in another file, so ingest resolves references after loading everything.

## 6. Adapters

### 6.1 .NET (v0.1)

Two paths feed one graph.

```mermaid
flowchart TD
    D[Discover .sln, .csproj, .dll, .exe] --> Q{C# source available?}
    Q -- yes --> R[Roslyn: syntax and semantic model]
    Q -- no or incomplete --> B[Assembly reader: metadata and IL]
    D --> C[Config and markup scanner]
    R --> E[Emit JSON Lines]
    B --> E
    C --> E
```

**Source path**

- Roslyn extracts types, members, calls, inheritance, attributes and complexity.
- **(proposed)** Read project XML directly and build the compilation from it, without running MSBuild. This handles old project formats and avoids executing build targets (see section 14).
- Unresolved references leave symbols unknown. The adapter records them as `inferred` and logs a diagnostic.

**Binary path**

- Mono.Cecil ([0011](decisions/0011-mono-cecil.md)) reads references, types, attributes and IL call targets.
- Assemblies are read as files and never loaded for execution.
- PDB files, when present, add a file name and line to the location. The build machine's full path is not kept.
- Lambdas, iterators and async methods are attributed to the method that was written.
- `System.*` and `Microsoft.*` assemblies are skipped. When two files hold the same assembly name, the first by path is read and the other is reported. Projects that share an assembly name stay separate modules, and third-party DLLs are listed as libraries instead of audited ([0014](decisions/0014-module-identity-and-libraries.md)).
- `bin`, `obj`, `packages` and `node_modules` are not searched unless `audit.yml` lists files there under `binaries`.

**Configuration and markup**

| File | Extracted |
|---|---|
| `web.config`, `app.config` | Connection strings (redacted), WCF services and bindings, remoting, HTTP modules and handlers, authentication mode |
| `.aspx`, `.ascx`, `.master` | Web Forms pages and controls |
| `.asmx`, `.svc` | Web service endpoints |
| `packages.config`, `PackageReference` | Package dependencies |

Settings become `Setting` nodes under their module, connection strings `DataStore` nodes (name, provider, database name), markup files `Endpoint` nodes. A file belongs to the project whose folder holds it, otherwise to the `Repo` node. Values of application settings and connection strings are never stored, nor are server or user names.

**Data access (v0.1):** connection configuration and use of data APIs (ADO.NET, LINQ to SQL, Entity Framework). Which code reads and writes which table is supplied by an add-on pack ([0017](decisions/0017-table-usage-in-a-pack.md)), through the adapter's `IDotNetExtension` and the report's `IReportSection`.

**Not yet covered:** VB.NET source. VB.NET assemblies are still readable through the binary path.

### 6.2 Java (v0.3)

- JavaParser or Spoon for source (to be chosen); ASM or jdeps for bytecode.
- Maven `pom.xml` and Gradle files for dependencies. **(proposed)** Parse them statically; do not run the build. Dynamic Gradle scripts will give incomplete results, reported as diagnostics.
- Descriptors such as `web.xml`, `ejb-jar.xml` and Struts or Spring XML.
- Runs as a sidecar process. Needs a JDK, which is not installed on the development machine.

### 6.3 JavaScript / TypeScript (v0.4)

- TypeScript compiler API with `allowJs`, plus tree-sitter for files it handles poorly.
- Handles ES modules, CommonJS, AMD and global scripts, which jQuery-era code often uses.
- **Type-ability score** per module: how hard conversion will be. **(proposed)** Signals: share of values with inferable types, dynamic property access, `eval`, `with`, prototype mutation, reliance on globals, existing JSDoc.

## 7. Storage

SQLite first, behind an interface. Neo4j later ([0004](decisions/0004-sqlite-first.md)). Tests use SQLite in-memory.

### Interface **(proposed)**

```csharp
public interface IGraphStore
{
    Task<ScanId> BeginScanAsync(ScanInfo info, CancellationToken ct);
    Task AddNodesAsync(ScanId scan, IEnumerable<Node> nodes, CancellationToken ct);
    Task AddEdgesAsync(ScanId scan, IEnumerable<Edge> edges, CancellationToken ct);
    IAsyncEnumerable<Node> GetNodesAsync(ScanId scan, NodeFilter filter, CancellationToken ct);
    IAsyncEnumerable<Edge> GetEdgesAsync(ScanId scan, EdgeFilter filter, CancellationToken ct);
}
```

No SQL or Cypher appears in the interface.

### SQLite schema **(proposed)**

```sql
CREATE TABLE scan (
  id TEXT PRIMARY KEY, started_utc TEXT NOT NULL,
  tool_version TEXT NOT NULL, schema_version TEXT NOT NULL, config_json TEXT
);
CREATE TABLE node (
  scan_id TEXT NOT NULL REFERENCES scan(id),
  id TEXT NOT NULL, type TEXT NOT NULL, name TEXT NOT NULL, props_json TEXT,
  PRIMARY KEY (scan_id, id)
);
CREATE TABLE edge (
  scan_id TEXT NOT NULL REFERENCES scan(id),
  from_id TEXT NOT NULL, type TEXT NOT NULL, to_id TEXT NOT NULL, props_json TEXT,
  PRIMARY KEY (scan_id, from_id, type, to_id)
);
CREATE TABLE evidence (
  scan_id TEXT NOT NULL, subject_id TEXT NOT NULL,
  file TEXT, line INTEGER, col INTEGER, member TEXT, confidence TEXT NOT NULL
);
CREATE INDEX ix_node_type ON node (scan_id, type);
CREATE INDEX ix_edge_to ON edge (scan_id, to_id, type);
CREATE INDEX ix_evidence_subject ON evidence (scan_id, subject_id);
```

`subject_id` is a node ID, or a key built from an edge's from, type and to.

## 8. Analyzers

Analyzers load the graph into memory and run in C# ([0005](decisions/0005-algorithms-in-csharp.md)).

| Analyzer | Method | Release |
|---|---|---|
| Metrics | Size, complexity, fan-in, fan-out per module and type | v0.1 |
| Blockers | Match rules against nodes, edges and configuration | v0.1 |
| NFR readiness | Match NFR rules, section 9 | v0.1 (starter set) |
| Cycles | Strongly connected components (Tarjan, iterative **(proposed)**) | v0.1 |
| Migration waves | Topological order of the condensed graph | v0.1 |
| Scoring | Weighted formula, section 10 | v0.1 |
| Seams | Louvain communities and betweenness centrality | built |
| Hotspots | **(proposed)** High complexity combined with high fan-in | not assigned |
| Dead code, orphaned modules | Unreachable from endpoints and entry points | not assigned |
| Layering violations | Dependencies against configured layers | not assigned |

### Migration waves

1. Build the module dependency graph.
2. Collapse each cycle into one unit.
3. A unit with no internal dependencies is in wave 1. Every other unit is one wave after its latest dependency.
4. Within a wave, order by risk, lowest first.

Cycles are listed in the report as work to untangle, since their modules must move together.

**(proposed)** Waves express dependency order only. Some migrations also need multi-targeting or a strangler facade, which the report should state and not imply that order alone is enough.

### Seams

- Points are the estate's own types, nested ones counted with their holder, and the tables they use where the graph holds them. Test modules are left out.
- A link's weight is the number of different calls, base types and references between two types; using a table adds a link.
- Widely used types and tables are set aside before grouping and listed as what to untangle first.
- Louvain (our own, in C#) visits points in a fixed order. It is run again in four other orders with fixed seeds, and each group reports the share of its pairs that stayed together.
- Betweenness (Brandes) is sampled from at most 399 starting points; it lists types that connect groups.
- At most 20 groups of four or more types are listed. Seams are suggestions, and the report says so.

### Dead code caveat

Reflection, configuration-driven loading, dependency injection and markup bindings hide real usage. Report these as **candidates**, never as safe to delete.

## 9. Rules catalogue

Rules are YAML ([0006](decisions/0006-rules-and-scoring.md)):

```yaml
id: NET-SER-001
version: 1
family: blocker           # blocker | nfr
title: BinaryFormatter is not available on modern .NET
category: serialization
appliesTo: { language: dotnet, targetAtLeast: "9.0" }
match:
  usesApi: [System.Runtime.Serialization.Formatters.Binary.BinaryFormatter]
severity: blocker         # blocker | high | medium | low
effort: M
remediation: Replace with System.Text.Json or another safe serializer, and plan for data already persisted.
```

| Match | Looks at |
|---|---|
| `usesApi` | APIs used, called, inherited or implemented |
| `inherits` | Base types and interfaces only |
| `except` | Names the two above leave out |
| `unlessUses` | Leaves out a type or method that also uses one of these, such as generated client code |
| `unlessClientOnly` | Leaves out what a module declares and does not implement, where it only calls services (`calls`) and hosts none (`hosts`, endpoints, configuration) |
| `targetFramework` | Beginnings of a module's target framework |
| `construct` | `HAS` edges |
| `configElement` | `Setting` nodes: `element`, optionally `attribute` with `values`, or `secret: true` |
| `absent` | Web or service modules with none of the listed `api` or `package` names |

- Several kinds may be set on one rule; `absent` stands alone.
- A name ending `.*` matches a namespace. It applies to resolved references, and to unresolved ones only where the code writes the namespace out, as designer files do. A short unresolved name could belong to any imported namespace, so rules also list the common type names.
- `per: type` on a rule reports once for each outermost type, however many of its methods match.
- `scope: web` limits a rule to code that runs in a web or service process: modules with an endpoint or `system.web` configuration, and what they depend on.
- An absence is not concluded for a module that is partly analysed; the report lists it as not assessed.
- One finding per rule, affected node and match kind. The names that matched are shown with it.
- An unknown property in a rule file is an error.
- Each built-in rule has one matching and one non-matching test case.

### Candidate .NET rules for v0.1

| Area | Why it matters on .NET 10 | Direction |
|---|---|---|
| System.Web | Not available | ASP.NET Core equivalents |
| Web Forms | Not supported | Rewrite UI (Razor, Blazor or SPA) |
| ASMX services | Not supported | ASP.NET Core API or CoreWCF |
| WCF server | Not built in | CoreWCF, gRPC or REST |
| .NET Remoting | Not supported | gRPC or HTTP |
| AppDomain creation | Not supported | AssemblyLoadContext or processes |
| BinaryFormatter | Removed from .NET 9 | Another serializer |
| GAC references | No GAC for modern .NET | NuGet or local references |
| COM interop | Windows only | Isolate or replace |
| EnterpriseServices (COM+) | Largely unsupported | Replace |
| Workflow Foundation | Not included | Third-party port or redesign |
| Code Access Security | Not supported | OS or process isolation |
| `Thread.Abort` | Throws | Cooperative cancellation |
| LINQ to SQL | No modern successor from Microsoft | Entity Framework Core |
| Windows-only APIs (registry, event log) | Limits cross-platform hosting | Abstract or keep on Windows |

Each entry must be checked against Microsoft's documentation when the rule is written.

**Java (v0.3):** EJB, JSF, JAX-WS, `javax` → `jakarta`, app-server-specific APIs.

### NFR readiness rules

A second rule family ([0009](decisions/0009-nfr-readiness.md)) with `family: nfr` and a category. These are indicators from static analysis, not proof of runtime behaviour.

| Category | Indicators | What it cannot tell | Release |
|---|---|---|---|
| Scalability | In-process session state, static mutable state, local file writes, sticky-session assumptions | Behaviour under load | v0.1 (part) |
| Observability | Swallowed exceptions, logging framework in use, no tracing or metrics | Whether telemetry is useful | v0.1 (part) |
| Security | Hardcoded secrets, weak cryptography, SQL built from strings, vulnerable packages | Real exploitability | v0.1 (part) |
| Availability | Missing timeouts, retries and health checks; single-server dependencies | Uptime or failover | later |
| Performance | Blocking on async work, database calls inside loops | Latency or throughput | later |
| Maintainability | Complexity, coupling, cycles, coverage (v0.1 metrics); duplication, oversized types, outdated packages | Whether the team can work with it | metrics v0.1, rest later |

This repository holds the engine for this family and no rules in it; they come in an add-on pack ([0015](decisions/0015-core-and-add-on-packs.md)). The Release column says what that pack covers.

Rules for reporting:

- Show findings per category and what was **not assessed**. No pass/fail score.
- **(proposed)** NFR findings do not change effort bands or wave order, which stay based on migration blockers and metrics.
- **(proposed)** A secret finding records the location only, never the value.
- **(proposed)** Absence indicators are raised only for fully analysed modules.
- **(proposed)** Several indicators need method bodies. On the binary path some will be less precise or unavailable, and the report says which.

**Imports (release not assigned):** SARIF from other scanners and dependency vulnerability data. **(proposed)** Any online vulnerability lookup is opt-in, because it sends package names outside the machine.

### Rule packs (v0.1)

([0010](decisions/0010-enterprise-readiness.md)) Rules load from the built-in pack and from external folders, each with a version.

**(proposed)**

- A pack is a folder with `pack.yml` (`id`, `version`) and rule files. `audit.yml` lists extra folders under `rulePacks`, relative to that file. The `audit.yml` found in the audited folder is untrusted and may only name folders inside it; one passed with `--config` may name any.
- Packs are data only and cannot run code.
- A duplicate rule ID is an error, not an override.
- The report lists the packs and versions used.

### Finding fingerprint (v0.1)

A fingerprint identifies the same finding across scans, which triage and baselines will need.

**(proposed)**

- Hash of rule ID, the affected node ID and a match key (for example the API used or the configuration setting name).
- Excludes scan ID, line numbers, message text and rule version.
- Never includes a secret value.
- One finding per fingerprint; repeated matches in the same member add evidence locations.
- Renaming or moving the code gives a new fingerprint. This is a known limit.

## 10. Effort and risk scoring

Scores are relative and explainable, shown as S, M, L, XL.

Formula, per module, with each input scaled to 0–1:

```
effort = 0.35*size + 0.25*complexity + 0.40*blockerWeight
risk   = 0.40*blockerWeight + 0.25*coupling + 0.20*complexity + 0.15*(1 - coverage)
```

- `blockerWeight` combines blocker count and severity. NFR findings are not included.
- If coverage is unknown, drop that term, rescale the other weights and label the score "coverage unknown".
- Scale against fixed thresholds, not the estate's own maximum, so that scans can be compared.
- Weights and band limits are configurable under `scoring` in `audit.yml`. They are starting guesses and need calibration on real estates.
- The report shows the inputs beside each band.
- Any unknown input (size, complexity or coverage) is treated as coverage is: dropped, the rest rescaled, and named in the report.

| Input | Scaled as | Default limit |
|---|---|---|
| size | lines / limit | 50,000 lines |
| complexity | (average cyclomatic complexity per method − 1) / (limit − 1) | 10 |
| blockerWeight | points / limit, with blocker 8, high 4, medium 2, low 1 per finding | 40 points |
| coupling | (modules used by + modules using) / limit | 10 |

Bands: S below 0.25, M below 0.5, L below 0.75, otherwise XL.

```yaml
scoring:
  effort: { size: 0.35, complexity: 0.25, blockers: 0.40 }
  risk: { blockers: 0.40, coupling: 0.25, complexity: 0.20, coverage: 0.15 }
  thresholds: { loc: 50000, complexity: 10, blockerPoints: 40, coupling: 10 }
  bands: [0.25, 0.5, 0.75]
```

Coverage is imported from Cobertura reports (JaCoCo with the Java adapter). The analyze stage reads the files listed under `coverage`, which the `audit.yml` found in the audited folder may only name inside that folder. A package is matched to the module of the same name, and a line counts once however many reports or classes name it.

## 11. LLM layer

Optional, v0.4 ([0007](decisions/0007-llm-narrates-only.md)).

- **Does:** summarise findings in plain language, draft the wave plan narrative, suggest module splits.
- **Does not:** parse code, create findings or set scores.
- **(proposed)** Interface `INarrator` with an OpenAI-compatible implementation and a no-op default.
- **(proposed)** Input is structured JSON of findings, metrics and names. Output is checked so that it only cites finding and module IDs that exist, and generated text is labelled as such in the report.
- **(proposed)** Names and comments from audited code are untrusted input and could carry prompt injection. The model gets no tools and its output is treated as text only.

## 12. Reports and UI

### Reports

Markdown and SARIF are built in. Add-on packs can supply more formats through `IReportFormat` ([0015](decisions/0015-core-and-add-on-packs.md)). Markdown, and any added document format, come from one description of the content. Sections:

1. Summary: estate size, blocker counts, largest risks
2. Inventory: modules, frameworks, packages, data stores, endpoints
3. Risk register: findings by severity with evidence and remediation
4. NFR readiness: findings per category, and what was not assessed
5. Dependencies and cycles, with a diagram
6. Wave plan with effort and risk bands
7. Coverage of the audit: what could not be analysed, and the confidence mix

The Markdown diagram is Mermaid. No diagram is drawn for more than 150 modules.

### Web interface (v0.2)

([0012](decisions/0012-ui-in-v0.2.md)) `legacyaudit ui [--db audit.db] [--port 5180]` serves a React and TypeScript app (`ui/`, built with Vite) from an ASP.NET Core host (`src/Audit.Web`).

- Views: overview, findings, inventory, dependencies by wave, wave plan, audit coverage, report and export, help.
- API: `/api/scans`, `/api/scans/{id}`, `/api/scans/{id}/report.{format}`, with `/api/formats` listing the formats installed. A scan that was not analysed answers 409.
- Audits ([0013](decisions/0013-run-audits-from-ui.md)): `POST /api/audits` starts one, `GET /api/audits` gives its state and `GET /api/folders` lists folders. All three need the key `ui` prints. No other method but GET is accepted.
- Loopback only; other `Host` names are refused. A content security policy keeps the app from loading anything else.
- Preview and printing are offered when an installed format can be shown in a browser.

### SARIF export (v0.1)

- SARIF 2.1.0, with the finding fingerprint in `partialFingerprints`.
- Severity maps as: `blocker` and `high` to `error`, `medium` to `warning`, `low` to `note`.
- Evidence from a binary has no file and line, so it uses logical locations. Some consumers, GitHub code scanning among them, may not display these.

## 13. Command line

**(proposed)**; `legacyaudit` is a placeholder name.

```
legacyaudit scan <root> [--config audit.yml] [--db audit.db]
legacyaudit analyze [--scan <id>]
legacyaudit report [--scan <id>] [--format md|sarif|all] [--out <dir>]
legacyaudit run <root>            # all three
```

```yaml
# audit.yml (proposed)
target: net10.0
exclude: ["**/bin/**", "**/obj/**", "**/node_modules/**"]
binaries: ["lib/**/*.dll"]
coverage: ["coverage/cobertura.xml"]
rulePacks: ["rules/our-company"]
llm: { enabled: false }
```

The default binary search must not be defeated by the `bin` exclusion: **(proposed)** `binaries` patterns take priority over `exclude`.

## 14. Security and privacy

Audited code is untrusted and often confidential. **(proposed)** except where noted.

| Risk | Measure |
|---|---|
| Code runs during analysis | No build, MSBuild evaluation, Gradle or npm scripts. Assemblies are read, never loaded (agreed: read-only) |
| Secrets in configuration | Store only a redacted data store name; never store passwords or full connection strings |
| Source leaves the machine | LLM off by default; findings and names only when enabled (agreed) |
| Hostile XML | Disable DTDs and external entities |
| Script injection in reports | Encode all names and strings written to HTML |
| Paths escaping the scan root | Resolve and check paths; do not follow links outside the root |
| Sensitive output | Warn that the database and reports describe internal systems |

No telemetry.

## 15. Errors and partial results

- One broken file or project never stops the scan.
- Every skipped or partly analysed unit produces a diagnostic, and the report lists them.
- Missing data is shown as unknown, never as zero. An absence of findings in an unanalysed module must not look like a clean result.

## 16. Testing

| Level | Covers |
|---|---|
| Unit | Algorithms, scoring, rule matching on hand-built graphs |
| Adapter golden files | Sample input → expected JSON Lines |
| Contract | Every adapter's output validates against the schema |
| Store | The same suite runs against SQLite and, later, Neo4j |
| End to end | Sample estate → report |

**Sample estate:** a small Web Forms + WCF application (v0.1), a Struts or Spring 3 application (v0.3), a jQuery application (v0.4), all written for this project or public. SDK-style projects in `samples/build/` compile the .NET Framework sample for the binary path.

## 17. Solution layout

**(proposed)**

```
src/
  Audit.Schema/          node and edge contracts, JSON Lines reader and writer
  Audit.Store/           IGraphStore
  Audit.Store.Sqlite/
  Audit.Analyzers/
  Audit.Reporting/
  Audit.Web/             local host for the web interface
  Audit.Cli/
adapters/
  dotnet/
  java/                  v0.3
  typescript/            v0.4
ui/                      v0.2
rules/dotnet/
samples/
tests/
docs/
```

Dependencies point towards `Audit.Schema`. Analyzers and reporting depend on `Audit.Store`, not on SQLite.

## 18. Roadmap

Rough estimates at 40 hours a week.

| Release | Content | Estimate |
|---|---|---|
| v0.1 | Schema, .NET adapter, SQLite store, 15–20 blocker rules, about 10 NFR rules, waves, scoring, HTML and Markdown report, SARIF export, finding fingerprints, external rule packs, sample | 4 weeks |
| v0.2 | Web interface with help, PDF and Word reports, printing | not estimated |
| v0.3 | Java adapter, seams, sample | 3 weeks |
| v0.4 | JS/TS adapter, LLM narrative, sample | 4 weeks |
| v0.5 | Finding triage, baseline and trend, CI mode, CSV export | not estimated |
| Later | Neo4j store, VB.NET source, database analysis, more NFR rules, runtime evidence import, business context, cross-application view, Git history, dependency risk, incremental scans, signed releases with SBOM and offline installer, published rule accuracy | |

**(proposed)** v0.1 order, built end to end early:

1. Week 1: schema, finding fingerprint, JSON Lines, SQLite store, thin source adapter, a minimal report.
2. Week 2: binary path, config and markup scanning, rules and rule packs.
3. Week 3: cycles, waves, scoring, full report, SARIF export.
4. Week 4: NFR starter rules, sample, documentation.

v0.1 is done when a scan of the sample estate, including a part that does not build, produces a report with evidence-backed findings and a wave plan.

## 19. Risks

| Risk | Effect | Response |
|---|---|---|
| Binary analysis gives too little detail | Weak results on unbuildable code | Test it in week 1 with a spike |
| Missing references in old source | Wrong or missed matches | Mark `inferred`; use binaries to fill gaps |
| Four weeks is too short for v0.1 | Slip | Cut rule count or Markdown output before cutting the binary path |
| Dynamic behaviour hides dependencies | Wrong waves or dead code | State limits in the report |
| SQLite and memory limits at scale | Slow or failed analysis | Generate a large synthetic graph early |
| NFR results read as proof of quality | False confidence | Call them indicators and list what was not assessed |
| Overlap with existing tools | Low adoption | Focus on multiple stacks, evidence and unbuildable code |

## 20. Open questions

- Product name.
- Release for dead code, orphaned modules, layering violations and hotspots.
- Where the tool gets .NET Framework reference assemblies on a user's machine ([spike](spikes/m0-source-without-msbuild.md)).
- JavaParser or Spoon.
- Louvain: library or own implementation.
