# Spikes

Throwaway code that answers a question. Not part of the solution and not production quality. Results are in [docs/spikes/](../docs/spikes/).

Run from the repository root, after building the sample binaries:

```powershell
dotnet build samples/build/Shop.Billing
dotnet run --project spikes/AssemblyReading -- samples/build/Shop.Billing/bin/Debug/net40/Shop.Billing.dll
dotnet run --project spikes/SourceWithoutMSBuild -- samples/legacy-estate
dotnet run --project spikes/SqlReading -- corpus spikes/SqlReading/corpus.tsv
dotnet run --project spikes/SqlReading -- source samples/monolith --show
dotnet run --project spikes/Seams -- <source folder of an application> 8
```

The binaries spike needs the sample monolith built first:

```powershell
foreach ($p in "Common","Orders","Inventory","Reporting") { dotnet build samples/monolith/Depot.$p }
```

```powershell
dotnet run --project spikes/SqlInBinaries -- samples/monolith/expected-tables.tsv samples/monolith (Get-ChildItem samples/monolith/*/bin/Debug/net48/Depot.*.dll | Sort-Object Name -Unique).FullName
```
