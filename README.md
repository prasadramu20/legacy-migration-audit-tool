# Legacy Migration Audit Tool

A read-only audit of legacy application estates. It reads source, compiled assemblies and configuration, builds one graph, and reports what blocks a migration, where the evidence is, and in what order to move. The name is a working title.

**Status: v0.2, .NET only** (Framework 2.x onwards, towards .NET 10), with a web interface. Java and JavaScript are planned.

- Works on code that will not build.
- Every finding names a location and how it was established: `source`, `binary` or `inferred`.
- Nothing audited is built, loaded or run, and nothing leaves the machine.
- It does not change code. It gives remediation advice only.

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

## What is reported

- Inventory: modules, target frameworks, packages, data stores, endpoints.
- Migration blockers (22 rules), such as Web Forms, Remoting, `BinaryFormatter` and AppDomains.
- Module dependencies, cycles and a wave plan with relative effort and risk bands.
- What could not be analysed.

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

A pack adds rules or report formats. Put its folder under `addons/` beside the program, or set `LEGACYAUDIT_ADDONS` to the folder that holds it. A pack can contain DLLs, which run with your rights, so install only packs you trust.

NFR readiness rules and HTML, PDF and Word reports are not part of this repository. Without NFR rules the report says NFR readiness was not assessed.

## Commands

`run` does all three stages, which can also be run on their own: `scan <folder>`, `analyze` and `report --format md|sarif|all`. `ui` serves the web interface. `--help` lists the options.

Exit codes: `0` complete, `2` partial (some units were not analysed), `1` failed.

## Limits

- C# source only. VB.NET is read from compiled assemblies, which is untested.
- Code inside `.aspx`, `.ascx` and `.master` files is not read. Code inside `.asmx`, `.ashx` and `.svc` files is read when it is C# and in a project.
- Solution files are not read, and project conditions and wildcards are not evaluated.
- The code pattern rules are heuristics, and their false positive rate on real code is unknown.
- Score weights and thresholds are uncalibrated.
- The SARIF output has not been validated against its schema or loaded into another tool.
- Tested on small samples and one synthetic graph, not yet on a real estate.

## Development

```powershell
dotnet test
```

To work on the interface, run `ui` as above and, beside it, `npm --prefix ui run dev`.

Design: [docs/architecture.md](docs/architecture.md). Decisions: [docs/decisions](docs/decisions). Plan: [docs/plan-v0.1.md](docs/plan-v0.1.md).

## Licence

[Apache-2.0](LICENSE).
