# Spike: finding blockers in compiled assemblies

2026-12-11. **Result: yes, with Mono.Cecil 0.11.6.** Code: `spikes/AssemblyReading/`.

**Question.** Can we find the blockers from a compiled .NET Framework DLL?

**Found** in the sample DLLs, with no dependency resolution and nothing loaded:

- Assembly references, including the absent `Vendor.Payments`.
- Base types and interfaces (`System.Web.UI.Page`, `MarshalByRefObject`, the vendor base class).
- API use per method: BinaryFormatter, MD5, Remoting, `AppDomain.CreateDomain`, `Thread.Abort`, registry, `HttpContext`, session, file writes.
- COM import flag, attributes (`ServiceContract`), mutable static fields, empty catch blocks.
- File and line from portable PDBs.

**Release build without PDBs:** the same facts, except that no line numbers are available. The only other difference was fewer `nop` instructions.

**Limits**

- No `TargetFrameworkAttribute` on the net35 build. Runtime `Net_2_0` covers 2.0 to 3.5, so the exact version needs another source or is reported as unknown.
- SQL concatenation shows only as `String.Concat` near `SqlCommand` in one method. NFR-SEC-003 needs IL data flow, or is lower precision on binaries.
- Empty catch: tested only for `catch (Exception)` with an empty body.
- The spike read IL operands, base types, interfaces, type attributes and static fields. Types used only in signatures, locals, generic arguments or member attributes were not walked; the adapter must walk them.
- Not tested: Windows (non-portable) PDBs, which most real legacy builds have; obfuscated, mixed-mode or VB.NET assemblies; compiler-generated types (async, lambdas).

**Library choice.** Mono.Cecil, recorded in [decision 0011](../decisions/0011-mono-cecil.md). `System.Reflection.Metadata` was not tried.
