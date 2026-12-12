# v0.1 plan

Saved 2026-12-11. **M0 to M5 done.** Design is in [architecture.md](architecture.md).

## Done means

One command scans the sample estate, including a part that does not build, and produces HTML, Markdown and SARIF reports with evidence-backed findings and a wave plan.

## Milestones

| Milestone | Days | Work | Done when |
|---|---|---|---|
| M0: Setup and spikes | 3 | Solution skeleton, `LICENSE`, `.gitignore`, first sample code, three spikes | Each spike has a written result |
| M1: Thin end to end | 4 | Schema, JSON Lines, fingerprints, SQLite store, basic source adapter, 2 rules, plain report | `run` works on a small project |
| M2: Binaries and config | 4 | Assembly reader, merging source and binary results, config and markup scanning, secret redaction | The unbuildable sample part yields findings |
| M3: Rules | 4 | Rule engine, rule packs, 15–20 blocker rules, about 10 NFR rules | Each rule has a matching and a non-matching test |
| M4: Analysis and reports | 3 | Cycles, waves, scoring, Cobertura import, full HTML and Markdown reports, SARIF | Reports contain every planned section |
| M5: Finish | 2 | README, finished sample, large synthetic graph test, fixes | "Done means" passes |

Total: 20 working days, with almost no slack.

## Spikes in M0

| Spike | Question | If it fails |
|---|---|---|
| Assembly reading | Can we find the blockers from a compiled .NET Framework DLL? | Revise the design before M1 |
| Source without MSBuild | How much can Roslyn resolve from old project files when references are missing? | Revise the design before M1 |
| Sample binaries | Can the .NET 10 SDK compile the sample to .NET Framework using Microsoft's reference assembly package? (Expected yes, unverified) | Find another way to produce sample binaries |

## M0 results

| Spike | Result |
|---|---|
| [Assembly reading](spikes/m0-assembly-reading.md) | Yes, with Mono.Cecil |
| [Source without MSBuild](spikes/m0-source-without-msbuild.md) | Works; resolution depends on Framework reference assemblies |
| [Sample binaries](spikes/m0-sample-binaries.md) | Yes |

No design change is needed before M1.

## M1 results

`legacyaudit run samples/legacy-estate` gives three evidence-backed findings (two uses of `BinaryFormatter`, one Web Forms page) in HTML and Markdown. With .NET Framework reference assemblies they have `source` confidence; without them `inferred`, and each gap is listed.

Left for later milestones:

- No `discover` of solutions or assemblies, no `audit.yml`, and no `--config` or `--target` (target is fixed at .NET 10).
- Rules support `usesApi` and `inherits` only. External rule packs come in M3.
- A method call on an unresolved type (for example `worker.Abort()` with no reference assemblies) is not recorded, so member-level rules need references.
- Roslyn reports an unresolved base as a class, so a missing interface is recorded as INHERITS.
- Project conditions, imports, properties and wildcard `Compile` items are not evaluated.
- Calls are recorded between methods and constructors only, not property accessors.
- Projects that share an assembly name are merged into one module, with a warning in the report.

## M2 results

`legacyaudit run samples/legacy-estate`, after building the sample binaries into `deployed/`, gives three findings, each with both source and binary evidence. The same DLLs scanned without any source give the same three rules with `binary` confidence. The missing `Vendor.Payments.dll` is listed as not analysed. Connection strings, `web.config` settings, markup files and `packages.config` are in the graph; no rule uses the settings until M3.

- Assemblies are found anywhere under the root except `bin`, `obj`, `packages` and `node_modules`. `audit.yml` (`binaries`, `exclude`) and `--config` change this.
- Source and binary results merge through type and method IDs built from metadata names ([architecture](architecture.md#identity-proposed)).

Left for later:

- No solution (`.sln`) discovery and no `--target`.
- Third-party assemblies lying outside `packages` are analysed like the estate's own. Exclude them in `audit.yml`.
- A method whose parameter types do not resolve in source is matched to its binary form by name and parameter count only. Overloads that this cannot tell apart appear twice.
- Windows (non-portable) PDBs, VB.NET, mixed-mode and obfuscated assemblies are untested.
- A target framework is unknown for assemblies built for 3.5 or earlier.
- The report lists data stores, endpoints and packages, but not which module uses each.

## M3 results

18 blocker rules and 10 NFR rules, in pack `builtin-dotnet` 0.2.0. A scan of the sample estate, with its binaries built, gives 11 blocker findings and 12 NFR findings, listed separately in the report. External rule packs load from `audit.yml`.

Left for later:

- `NET-WEB-003` (ASMX) is not checked against Microsoft documentation, and `NET-MSG-001` (MSMQ) only against a Q&A answer.
- No rule for GAC references, and project `COMReference` items are not read.
- Without .NET Framework reference assemblies, rules on members (`Thread.Abort`, `AppDomain.CreateDomain`, file writes) do not match.
- The code pattern heuristics are tested on small cases only; their false positive rate on real code is unknown.
- Writable static auto-properties are not reported as static state.
- The report's other planned sections come in M4.

## M4 results

`legacyaudit run samples/legacy-estate` writes HTML, Markdown and SARIF reports with the seven sections of [architecture section 12](architecture.md#12-reports-and-ui). On the sample, `Shop.Core` is in wave 1 and the other three modules in wave 2, with no cycles. Cycles, waves, scoring and Cobertura import are tested on small cases.

Left for later:

- Metrics are per module only. Type-level size, complexity, fan-in and fan-out are not computed.
- Complexity from a binary is counted from IL, so it can differ from source. Lambdas, iterators and async bodies in a binary are not counted. Property accessors are not counted by either path.
- Size is unknown for a module read only from a binary.
- Coverage is matched to a module by Cobertura package name, which must be the assembly name. Reports from tools that name packages otherwise are listed as unmatched. `coverage` takes file names, not patterns.
- Score weights and thresholds are uncalibrated guesses.
- The SARIF output has not been validated against the SARIF schema or loaded into a consumer.
- Cycles are found between modules only. Namespace and type cycles are not reported.

## M5 results

"Done means" passes: `legacyaudit run samples/legacy-estate` scans the sample, including `Shop.Billing`, which does not build as it stands, and writes HTML, Markdown and SARIF reports with 23 findings and a wave plan. This was also checked on a clean copy of the repository on the development machine. The root `README.md` is written.

A synthetic graph of 100 modules, about 1 million lines, 110,000 nodes and 510,000 edges takes about 30 seconds to store, analyze and report on the development machine (debug build), down from 56 seconds before bulk inserts reused their commands and SQLite had a larger page cache. It is a test in `ScaleTests.cs`.

Left for later:

- The synthetic test does not cover extraction: parsing 1 million lines of source or reading large assemblies is not measured, and neither is memory use.
- The synthetic graph has about 100 findings. Report size and time with thousands of findings are not measured.
- Not tried on a real estate, or on a machine without the .NET Framework reference assemblies in its NuGet cache.

## Defaults

Applied when M0 was started on 2026-12-11.

- Assembly library: Mono.Cecil, confirmed by the first spike ([decision 0011](decisions/0011-mono-cecil.md)).
- Other libraries: Roslyn, `Microsoft.Data.Sqlite`, YamlDotNet, System.CommandLine, xUnit.
- Placeholder name: `LegacyAudit`.
- Commits: one or more per milestone on a local branch. Nothing is pushed.

## If we fall behind

Cut in this order: Markdown report, Cobertura import, then some blocker rules. Keep the binary path and evidence.
