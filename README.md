# Legacy Migration Audit Tool

[![Licence: Apache-2.0](https://img.shields.io/badge/licence-Apache--2.0-blue.svg)](LICENSE) ![Target: .NET 10](https://img.shields.io/badge/target-.NET%2010-512bd4.svg)

**Plan a move from .NET Framework 2.0, 3.5 or 4.x to .NET 10, before you change a line of code.**

This open-source tool audits a legacy application estate. It reads C# source, compiled assemblies, and configuration to report what blocks the migration, where the evidence is, and in what order to move. It is read-only: it assesses and advises, and does not convert or rewrite code.

- **Works on code that will not build.** Missing packages, old project files, and lost source are normal in legacy estates. Where there is no source, it reads the DLLs and EXEs.
- **Evidence behind every finding.** Each finding names a location and how it was established: `source`, `binary`, or `inferred`.
- **A plan, not just a list.** Modules are ordered into migration waves, dependencies first, with relative effort and risk bands.
- **Your code stays on your machine.** Nothing audited is built, loaded, or run, and by default no source code or data leaves your machine.
- **Transparent coverage.** Anything that could not be analysed is explicitly listed, and unknown is reported as unknown.

> **Status: v0.2 (.NET only).** Java and JavaScript adapters are on the roadmap. This repository is the open core; optional add-on packs are separate (see [Add-on packs](#add-on-packs)).
>
> **Limitations:** blocker rules are heuristic, so review findings in context. Inline code in `.aspx`, `.ascx` and `.master` files is not parsed, and `.sln` files and MSBuild conditions are not evaluated. See [Current scope](#current-scope--roadmap).

![The local web interface: overview of the sample estate audit](docs/images/ui-preview.png)

---

## What it finds

22 built-in migration blocker rules:

| Area | Looks for |
|---|---|
| Web | ASP.NET Web Forms, `System.Web`, ASMX web services |
| Services and communication | WCF server hosting, WCF client code, WCF RIA Services, .NET Remoting, MSMQ |
| Runtime and threading | App domains, `Thread.Abort`, delegate `BeginInvoke`, Windows Workflow Foundation, COM+ (`System.EnterpriseServices`) |
| Data and serialization | LINQ to SQL, `BinaryFormatter` |
| Security | Code Access Security |
| Windows dependencies | COM interop, registry, event log, Directory Services |
| Client | Silverlight |

You can add custom rules in YAML (for example, to flag an internal legacy framework).

It also inventories modules, target frameworks, NuGet packages, third-party DLLs, data stores, and endpoints, and maps dependencies and cycles between modules. It suggests candidate seams: groups of types that refer to each other more than to the rest, widely used types to untangle first, and how stable each grouping is.

## Example output

Running the audit against the included [sample estate](samples/legacy-estate) (.NET Framework 3.5 to 4.5) produces a wave plan:

| Wave | Module | Effort | Risk | Blocker findings |
|---|---|---|---|---|
| 1 | Shop.Core | M | M | 6 |
| 2 | Shop.Services | S | S | 1 |
| 2 | Shop.Billing | S | S | 2 |
| 2 | Shop.Web | S | S | 2 |

Each finding identifies what is affected, the exact location, how it was established (`source`, `binary`, or `inferred`), and the recommended migration path. Reports are generated as **Markdown** and **SARIF**, and can be explored interactively in the local web interface.

A finding from the same run (Markdown report), shortened:

| Severity | Rule | What | Where | Evidence | Advice |
|---|---|---|---|---|---|
| High | NET-WCF-001 | WCF server hosting is not built into modern .NET | `Shop.Services.IOrderService` uses `System.ServiceModel.ServiceContractAttribute` | `Shop.Services/OrderService.svc.cs:6` (source); `deployed/Shop.Services.dll` (binary) | Host with the CoreWCF packages, or move to gRPC or an HTTP API. |

## How it works

```mermaid
flowchart LR
  A["C# source<br>DLLs and EXEs<br>configuration"] --> B[".NET adapter"]
  B --> C["One graph<br>(SQLite)"]
  C --> D["Blocker rules<br>waves and scoring"]
  D --> E["Reports<br>web interface"]
```

Parsing and analysis are deterministic: the same input always produces the same findings.

## What it can read

| Input | Support |
|---|---|
| .NET Framework 2.0 and later, C# source | Yes |
| Compiled assemblies (DLL/EXE), with or without source | Yes |
| VB.NET | Compiled assemblies only (experimental) |
| ASP.NET markup (`.aspx`, `.ascx`, `.master`) | Listed as endpoints; inline code is not parsed |
| Java, JavaScript | Planned |

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Run from the repository root:

```powershell
dotnet run --project src/Audit.Cli -- run samples/legacy-estate
```

This creates `audit.db` and writes the Markdown and SARIF reports to `audit-report/`. Replace `samples/legacy-estate` with the folder you want to audit.

To see the sample audited from compiled binaries as well as source, build the sample projects first:

```powershell
dotnet build samples/build/Shop.Web
dotnet build samples/build/Shop.Services
dotnet build samples/build/Shop.Billing
```

> **Security note:** The generated database and reports describe your internal systems. Treat them as confidential.

## Web interface

Run audits, browse results, read the in-app Help, and download reports locally. Requires [Node.js](https://nodejs.org) for the one-time UI build:

```powershell
npm --prefix ui install
npm --prefix ui run build
```

Then start the server:

```powershell
dotnet run --project src/Audit.Cli -- ui
```

Open the URL printed in the terminal (including its `?key=` token) and select **New audit**. The server binds to localhost only.

## Getting the best results

**Reference assemblies.** Source matching is most accurate when the .NET Framework reference assemblies for each project's target framework are available. The tool checks the NuGet package cache (`Microsoft.NETFramework.ReferenceAssemblies.net48`, etc.) and installed targeting packs. Without them, framework API matches are marked `inferred`, single-member rules such as `Thread.Abort` may miss, and the report notes the gap.

**Assemblies.** DLLs and EXEs under the audited folder are scanned automatically. `bin`, `obj`, `packages`, and `node_modules` are skipped unless specified under `binaries`. Third-party DLLs are listed as libraries and excluded from audits; use `firstParty` and `thirdParty` to override classification.

## Configuration

Place an optional `audit.yml` at the root of the audited folder, or pass one via `--config`:

```yaml
exclude: ["**/Generated/**"]
binaries: ["**/bin/Release/*.dll"]
firstParty: ["lib/Our.*.dll"]       # DLLs mistakenly classified as third-party
coverage: ["coverage/cobertura.xml"] # file names, not glob patterns
rulePacks: ["rules/our-company"]
scoring:
  thresholds: { loc: 50000, complexity: 10, blockerPoints: 40, coupling: 10 }
```

An `audit.yml` inside the audited folder is treated as untrusted: `coverage` and `rulePacks` may only reference paths inside that folder. Scoring weights and bands are documented in [architecture section 10](docs/architecture.md#10-effort-and-risk-scoring).

## Custom rule packs

A rule pack is a folder containing `pack.yml` (`id`, `version`) and one YAML file per rule. Packs are pure data and cannot execute code:

```yaml
id: ACME-001
family: blocker
title: Internal message bus
severity: high
match: { usesApi: [Acme.Legacy.Bus] }
```

See [rules/dotnet](rules/dotnet) for built-in examples and [architecture section 9](docs/architecture.md#9-rules-catalogue) for supported match kinds.

## Add-on packs

Add-on packs extend the tool with custom rules, report formats, report sections, or .NET adapter hooks. Place pack folders under `addons/` next to the executable, or set `LEGACYAUDIT_ADDONS`. Because add-ons can contain DLLs that run with your permissions, only install packs you trust.

The open-source core ships the blocker rules and the Markdown and SARIF reports. NFR readiness rules and richer report formats are not part of it; when NFR rules are absent, the report says NFR readiness was not assessed.

## Commands

`run` executes all three stages, which can also be invoked individually:
- `scan <folder>`
- `analyze`
- `report --format md|sarif|all`
- `ui`

Run `--help` for all options. Exit codes: `0` complete, `2` partial (some units could not be analysed), `1` failed.

## Current scope & roadmap

This tool is in active development (v0.2). Here is what to expect today:

- **Languages:** C# source and compiled .NET assemblies are supported. VB.NET from compiled binaries is experimental.
- **ASP.NET markup:** Code inside `.asmx`, `.ashx`, and `.svc` files is read when it is C# and part of a project. Inline code inside `.aspx`, `.ascx`, and `.master` files is not yet parsed.
- **Project parsing:** `.sln` files, MSBuild conditions, and wildcards are not yet evaluated.
- **Rules & scoring:** Blocker rules are heuristic and scoring weights are initial baselines—review findings in context, and feel free to tune thresholds via `audit.yml`.
- **Candidate seams:** Suggested based on structural coupling in the dependency graph. Real-world feedback on seam quality is welcome in GitHub Issues.
- **Validation:** Tested on the sample estates, synthetic graphs, and BlogEngine.NET (an open-source application of about 80k lines). On that real code some findings were false positives, which is why findings should be reviewed in context. Formal SARIF schema validation and large-estate benchmarks are upcoming.

## Development

```powershell
dotnet test
```

For UI development, run `ui` as above alongside `npm --prefix ui run dev`.

- Design: [docs/architecture.md](docs/architecture.md)
- Decisions: [docs/decisions](docs/decisions)
- Plan: [docs/plan-v0.1.md](docs/plan-v0.1.md)

## Questions and contact

Bug reports, false-positive feedback, and PRs are welcome in [Issues](https://github.com/prasadramu20/legacy-migration-audit-tool/issues).

For other enquiries, including help with a migration assessment, contact Prasad R at prasadramu20@gmail.com or on [LinkedIn](https://www.linkedin.com/in/prasad-ramu-bangalore/).

## Licence

[Apache-2.0](LICENSE).