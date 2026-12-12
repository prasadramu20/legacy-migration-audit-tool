# Spikes

Throwaway code that answers a question. Not part of the solution and not production quality. Results are in [docs/spikes/](../docs/spikes/).

Run from the repository root, after building the sample binaries:

```powershell
dotnet build samples/build/Shop.Billing
dotnet run --project spikes/AssemblyReading -- samples/build/Shop.Billing/bin/Debug/net40/Shop.Billing.dll
dotnet run --project spikes/SourceWithoutMSBuild -- samples/legacy-estate
```
