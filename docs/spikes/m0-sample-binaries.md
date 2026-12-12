# Spike: sample .NET Framework binaries

2026-12-11. **Result: yes.** The .NET 10 SDK compiles the sample to .NET Framework.

**Method.** SDK-style projects in `samples/build/` compile the sample sources and reference `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3. Machine: Windows 11, SDK 10.0.403, no Framework targeting packs found by the build.

| Target | Result |
|---|---|
| net20, net40, net48 (Shop.Core, scratch copy) | builds |
| net35, net40, net45 (the committed build projects) | builds |
| Old-style `.csproj` with `dotnet build` | fails, MSB3644 (reference assemblies not found) |

**Consequences**

- No other method of producing sample binaries is needed.
- `Shop.Billing` is compiled against a stub in `samples/build/Vendor.Payments/`. Analysing its DLL without the stub's DLL gives the "dependency absent" case.
- These binaries come from the modern C# compiler. IL from the compilers of the 2.0 to 4.x era can differ, and this was not tested.
- Non-Windows build was not tested.
