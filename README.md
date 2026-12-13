# Legacy Migration Audit Tool

**Plan a move from .NET Framework 2.0, 3.5 or 4.x to .NET 10, before you change a line of code.**

This open-source tool audits a legacy application estate. It reads C# source, compiled assemblies and configuration, and reports what blocks the migration, where the evidence is, and in what order to move. It is read-only: it assesses and advises, and does not convert or rewrite code. The name is a working title.

- **Works on code that will not build.** Missing packages, old project files and lost source are normal in legacy estates. Where there is no source, it reads the DLLs and EXEs.
- **Evidence behind every finding.** Each names a location and how it was established: `source`, `binary` or `inferred`.
- **A plan, not only a list.** Modules are ordered into migration waves, dependencies first, with relative effort and risk bands.
- **Your code stays on your machine.** Nothing audited is built, loaded or run, and nothing is sent anywhere.
- **Says what it did not check.** Anything that could not be analysed is listed, and unknown is reported as unknown.

**Status: v0.2, .NET only.** Java and JavaScript are planned.

## What it finds

22 migration blocker rules:

| Area | Looks for |
|---|---|
| Web | ASP.NET Web Forms, `System.Web`, ASMX web services |
| Services and communication | WCF server hosting, WCF client code, WCF RIA Services, .NET Remoting, MSMQ |
| Runtime and threading | App domains, `Thread.Abort`, delegate `BeginInvoke`, Windows Workflow Foundation, COM+ (`System.EnterpriseServices`) |
| Data and serialization | LINQ to SQL, `BinaryFormatter` |
| Security | Code Access Security |
| Windows dependencies | COM interop, registry, event log, Directory Services |
| Client | Silverlight |

You can add rules of your own in YAML, for example for an internal framework.

It also lists modules, target frameworks, NuGet packages, third-party DLLs, data stores and endpoints, and shows dependencies and cycles between modules. It suggests candidate seams: groups of types that refer to each other more than to the rest, the widely used types to untangle first, and how far each group depends on the order the code was visited in.

## Example

This is from the report on the [sample estate](samples/legacy-estate) included here, which targets .NET Framework 3.5 to 4.5:

| Wave | Module | Effort | Risk | Blocker findings |
|---|---|---|---|---|
| 1 | Shop.Core | M | M | 6 |
| 2 | Shop.Services | S | S | 1 |
| 2 | Shop.Billing | S | S | 2 |
| 2 | Shop.Web | S | S | 2 |

Each finding says what is affected, where, and what to do about it. Reports are written as Markdown and SARIF, and can be browsed in a local web interface.

## How it works

```mermaid
flowchart LR
  A["C# source<br>DLLs and EXEs<br>configuration"] --> B[".NET adapter"]
  B --> C["One graph<br>(SQLite)"]
  C --> D["Blocker rules<br>waves and scoring"]
  D --> E["Reports<br>web interface"]
```

Parsing and analysis are deterministic: the same input gives the same findings.

## What it can read

| Input | Support |
|---|---|
| .NET Framework 2.0 and later, C# source | Yes |
| Compiled assemblies, with or without source | Yes |
| VB.NET | From compiled assemblies only, untested |
| ASP.NET markup (`.aspx`, `.ascx`, `.master`) | Listed as endpoints. Code written inside them is not read |
| Java, JavaScript | Not yet |

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Commands run from the repository root.

```powershell
dotnet run --project src/Audit.Cli -- run samples/legacy-estate
```

This writes `audit.db` and, in `audit-report/`, the report as Markdown and SARIF. Replace `samples/legacy-estate` with the folder to audit.

The sample is deliberately bad code. To see it audited from binaries as well as source, compile it first:

```powershell
dotnet build samples/build/Shop.Web
```

```powershell
dotnet build samples/build/Shop.Services
```

```powershell
dotnet build samples/build/Shop.Billing
```

**The database and reports describe internal systems. Treat them as confidential.**

## Web interface

Run audits, browse the results, read the in-app Help, and download the report. You also need [Node.js](https://nodejs.org) to build it, once:

```powershell
npm --prefix ui install
```

```powershell
npm --prefix ui run build
```

Then:

```powershell
dotnet run --project src/Audit.Cli -- ui
```

Open the address it prints, with its `?key=` part, and choose **New audit**. It is served to this machine only. It has no sign-in: another user of the machine could read results while it runs, but cannot start an audit without the key.

## Better results

**Reference assemblies.** Source is matched most accurately when the .NET Framework reference assemblies for each project's target framework are available. The tool looks in the NuGet package cache (`Microsoft.NETFramework.ReferenceAssemblies.net48` and so on), then in the installed targeting packs. Without them, matches on framework APIs are marked `inferred`, rules on single members such as `Thread.Abort` can miss, and the report says so.

**Assemblies.** DLLs and EXEs under the audited folder are read too. `bin`, `obj`, `packages` and `node_modules` are skipped unless listed in `binaries`. Third-party DLLs are listed as libraries and not audited; `firstParty` and `thirdParty` correct that.

## Settings

Optional, in `audit.yml` at the top of the audited folder, or passed with `--config`.

```yaml
exclude: ["**/Generated/**"]
binaries: ["**/bin/Release/*.dll"]
firstParty: ["lib/Our.*.dll"]   # DLLs wrongly taken to be third-party libraries
coverage: ["coverage/cobertura.xml"]   # file names, not patterns
rulePacks: ["rules/our-company"]
scoring:
  thresholds: { loc: 50000, complexity: 10, blockerPoints: 40, coupling: 10 }
```

An `audit.yml` found in the audited folder is treated as untrusted: `coverage` and `rulePacks` may only name paths inside that folder. Weights and bands are described in [architecture section 10](docs/architecture.md#10-effort-and-risk-scoring).

## Rule packs

A pack is a folder with `pack.yml` (`id`, `version`) and one YAML file per rule. Packs are data and cannot run code.

```yaml
id: ACME-001
family: blocker
title: Internal message bus
severity: high
match: { usesApi: [Acme.Legacy.Bus] }
```

The built-in rules in [rules/dotnet](rules/dotnet) are examples. The match kinds are listed in [architecture section 9](docs/architecture.md#9-rules-catalogue).

## Add-on packs

A pack adds rules, report formats, report sections, or code that the .NET adapter runs while it reads the estate. Put its folder under `addons/` beside the program, or set `LEGACYAUDIT_ADDONS` to the folder that holds it. A pack can contain DLLs, which run with your rights, so install only packs you trust.

NFR readiness rules and HTML, PDF and Word reports are not part of this repository. Without NFR rules the report says NFR readiness was not assessed.

## Commands

`run` does all three stages, which can also be run on their own: `scan <folder>`, `analyze` and `report --format md|sarif|all`. `ui` serves the web interface. `--help` lists the options.

Exit codes: `0` complete, `2` partial (some units were not analysed), `1` failed.

## Limits

- C# source only. VB.NET is read from compiled assemblies, which is untested.
- Code inside `.aspx`, `.ascx` and `.master` files is not read. Code inside `.asmx`, `.ashx` and `.svc` files is read when it is C# and in a project.
- Solution files are not read, and project conditions and wildcards are not evaluated.
- The code pattern rules are heuristics, and their false positive rate has not been measured. Check findings before acting on them.
- Score weights and thresholds are uncalibrated.
- Candidate seams are suggestions from the shape of the code. Nobody who knows a real application has checked them.
- The SARIF output has not been validated against its schema or loaded into another tool.
- Tried on small samples, one synthetic graph and one open-source application of about 80,000 lines, not yet on a large estate.

## Development

```powershell
dotnet test
```

To work on the interface, run `ui` as above and, beside it, `npm --prefix ui run dev`.

Design: [docs/architecture.md](docs/architecture.md). Decisions: [docs/decisions](docs/decisions). Plan: [docs/plan-v0.1.md](docs/plan-v0.1.md).

## Licence

[Apache-2.0](LICENSE).
