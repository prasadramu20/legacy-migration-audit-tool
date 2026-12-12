using Audit.Cli;

namespace Audit.Tests;

public class RunTests
{
    [Fact]
    public async Task Nfr_categories_without_an_installed_rule_are_named_as_not_assessed()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        using var work = new TempEstate();
        work.Write("addons/one/rules/nfr/pack.yml", "id: one\nversion: 1.0\n");
        work.Write("addons/one/rules/nfr/ONE.yml", """
            id: ONE
            version: 1
            family: nfr
            title: A writer is opened
            category: custom
            appliesTo: { language: dotnet }
            match:
              construct: [fileWriter]
            severity: low
            effort: S
            remediation: None.
            """);
        var outDir = Path.Combine(work.Root, "out");

        var code = await Commands.Build(Path.Combine(work.Root, "addons"))
            .Parse(["run", estate.Root, "--db", Path.Combine(work.Root, "audit.db"), "--out", outDir]).InvokeAsync();

        Assert.Equal(0, code);
        Assert.Contains("No rules were installed for scalability, observability, security, availability, performance, maintainability.",
            File.ReadAllText(Path.Combine(outDir, "report.md")));
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Findings_of_one_rule_in_one_place_share_rows_and_keep_every_line(bool compiled)
    {
        // One finding for each method, which is more than one row takes.
        var source = "class Store {\n" + string.Join("\n", Enumerable.Range(1, 12).Select(i =>
            $"void M{i:00}() {{ new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter(); }}")) + "\n}";
        using var estate = new TempEstate();
        if (compiled) BinaryTests.Compile(estate, "Shop.dll", "Shop", source);
        else estate.Project("Shop", "v4.8", source);
        using var work = new TempEstate();
        var outDir = Path.Combine(work.Root, "out");

        Assert.Equal(0, await Commands.Build().Parse(["run", estate.Root, "--db", Path.Combine(work.Root, "audit.db"), "--out", outDir]).InvokeAsync());

        var report = File.ReadAllText(Path.Combine(outDir, "report.md")).Replace("\\", "");
        Assert.Contains("Migration blockers (12)", report);
        Assert.Contains("(8 findings)", report);
        Assert.Contains("(4 findings)", report);
        Assert.Equal(2, report.Split('\n').Count(l => l.Contains("| NET-SER-001 |")));
        for (var i = 1; i <= 12; i++) Assert.Contains($"Store.M{i:00}()", report);
        if (!compiled) Assert.Contains("Shop/Code.cs:2, 3, 4, 5, 6, 7, 8, 9 (source)", report);
    }

    [Fact]
    public async Task A_missing_folder_or_database_fails()
    {
        var missing = Path.Combine(Path.GetTempPath(), "audit-no-such-folder");

        Assert.Equal(1, await Commands.Build().Parse(["run", missing]).InvokeAsync());
        Assert.Equal(1, await Commands.Build().Parse(["analyze", "--db", missing]).InvokeAsync());
    }
}
