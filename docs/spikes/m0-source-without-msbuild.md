# Spike: Roslyn on old projects without MSBuild

2026-12-11. **Result: it works. How much resolves depends on the reference assemblies.** Code: `spikes/SourceWithoutMSBuild/`.

**Question.** How much can Roslyn resolve from old project files when references are missing?

**Method.** Read `Compile`, `Reference` and `ProjectReference` from the project XML, build a compilation, and look up 17 expected symbols across the four sample projects.

| References supplied | Names resolved / unresolved | Expected symbols: resolved / inferred / name only / missed |
|---|---|---|
| None | 47 / 94 | 0 / 16 / 1 / 0 |
| The .NET 10 runtime as a stand-in | 113 / 36 | 8 / 8 / 1 / 0 |
| .NET Framework reference assemblies | 153 / 4 | 16 / 1 / 0 / 0 |

"Inferred" means the name is unresolved but the file has a `using` for the expected namespace. The one inferred symbol in the last row is the absent vendor type.

**Conclusions**

- No design change is needed before M1. Missing references lower confidence and do not stop the audit.
- The adapter should use Framework reference assemblies when it can find them, and otherwise fall back to `inferred` matching.
- Name-only matching alone cannot attribute inherited members (`Server.MapPath` without `System.Web`).
- The .NET 10 runtime stand-in is not recommended: it adds little for the Windows and web APIs that matter, and modern types can differ from Framework ones.

**Open:** where the tool gets reference assemblies on a user's machine. Options: installed targeting packs, a folder named in `audit.yml`, the NuGet cache, or shipping them (licence terms not checked). Not decided.

**Limits.** The sample is small and clean, so real code will resolve less. `inferred` can be wrong when two namespaces share a type name. Only explicit `Compile` items were read: no wildcards, conditions, imported `.props`/`.targets` or SDK-style projects. Web site projects without a `.csproj` were not covered.
