using Audit.Cli;

namespace Audit.Tests;

public class RunTests
{
    [Fact]
    public async Task Run_scans_a_small_project_and_writes_encoded_reports()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", """
            using System.Collections.Generic;
            using System.Runtime.Serialization.Formatters.Binary;
            class Store { void Save(List<int> items) { new BinaryFormatter(); } }
            """);
        using var work = new TempEstate();
        var db = Path.Combine(work.Root, "audit.db");
        var outDir = Path.Combine(work.Root, "out");

        var code = await Commands.Build().Parse(["run", estate.Root, "--db", db, "--out", outDir]).InvokeAsync();

        Assert.Equal(0, code);
        var md = File.ReadAllText(Path.Combine(outDir, "report.md"));
        Assert.Contains("NET-SER-001", md.Replace("\\", ""));
        Assert.Contains("List&lt;int&gt;", md);
        Assert.DoesNotContain("List<int>", md);
        Assert.Contains("Shop/Code.cs:3 (source)", md);
        Assert.Contains("Not assessed: no NFR rules were installed.", md);

        // Analysis can be rerun on its own without duplicating findings.
        Assert.Equal(0, await Commands.Build().Parse(["analyze", "--db", db]).InvokeAsync());
        Assert.Equal(0, await Commands.Build().Parse(["report", "--db", db, "--out", outDir]).InvokeAsync());
        Assert.Contains("Migration blockers (1)", File.ReadAllText(Path.Combine(outDir, "report.md")));
    }

    [Fact]
    public async Task A_scan_that_was_not_analyzed_is_not_reported_as_clean()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        using var work = new TempEstate();
        var db = Path.Combine(work.Root, "audit.db");
        string[] report = ["report", "--db", db, "--out", Path.Combine(work.Root, "out")];

        Assert.Equal(0, await Commands.Build().Parse(["scan", estate.Root, "--db", db]).InvokeAsync());
        Assert.Equal(1, await Commands.Build().Parse(report).InvokeAsync());

        // Analyzed with no match is a different thing, and is reported.
        Assert.Equal(0, await Commands.Build().Parse(["analyze", "--db", db]).InvokeAsync());
        Assert.Equal(0, await Commands.Build().Parse(report).InvokeAsync());
        Assert.Contains("No finding from the 22 rules checked", File.ReadAllText(Path.Combine(work.Root, "out", "report.md")));
    }

    [Fact]
    public async Task A_pack_listed_in_audit_yml_is_applied_and_named_in_the_report()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { Acme.Legacy.Bus _bus; }");
        estate.Write("audit.yml", "rulePacks: [\"rules/acme\"]\n");
        estate.Write("rules/acme/pack.yml", "id: acme\nversion: 3\n");
        estate.Write("rules/acme/bus.yml",
            "id: ACME-001\nfamily: blocker\ntitle: Internal bus\nseverity: high\nmatch: { usesApi: [Acme.Legacy.Bus] }\n");
        using var work = new TempEstate();
        var outDir = Path.Combine(work.Root, "out");

        Assert.Equal(0, await Commands.Build().Parse(["run", estate.Root, "--db", Path.Combine(work.Root, "audit.db"), "--out", outDir]).InvokeAsync());

        var report = File.ReadAllText(Path.Combine(outDir, "report.md"));
        Assert.Contains("ACME-001", report);
        Assert.Contains("acme 3, builtin-dotnet 0.4.0", report);
    }

    [Fact]
    public async Task A_file_compiled_into_two_modules_is_listed_once()
    {
        const string Source = "class Shared { void Save() { new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter(); } }";
        using var estate = new TempEstate().Project("Server", "v4.8", Source);
        estate.Write("Client/Client.csproj",
            "<Project><PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup><ItemGroup><Compile Include=\"..\\Server\\Code.cs\" /></ItemGroup></Project>");
        using var work = new TempEstate();
        var outDir = Path.Combine(work.Root, "out");

        Assert.Equal(0, await Commands.Build().Parse(["run", estate.Root, "--db", Path.Combine(work.Root, "audit.db"), "--out", outDir]).InvokeAsync());

        var report = File.ReadAllText(Path.Combine(outDir, "report.md"));
        Assert.Contains("Migration blockers (1)", report);
        Assert.Contains("in Client, Server", report);
    }

    [Fact]
    public async Task A_missing_folder_or_database_fails()
    {
        var missing = Path.Combine(Path.GetTempPath(), "audit-no-such-folder");

        Assert.Equal(1, await Commands.Build().Parse(["run", missing]).InvokeAsync());
        Assert.Equal(1, await Commands.Build().Parse(["analyze", "--db", missing]).InvokeAsync());
    }
}
