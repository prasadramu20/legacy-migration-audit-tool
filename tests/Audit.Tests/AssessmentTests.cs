using System.Text.Json;
using Audit.Analyzers;
using Audit.Cli;
using Audit.Schema;

namespace Audit.Tests;

public class AssessmentTests
{
    static Node Module(string name, params (string Key, string Value)[] props) =>
        new(NodeType.Module, name, name, props.ToDictionary(p => p.Key, p => p.Value), []);

    static Edge DependsOn(string from, string to) => new(EdgeType.DependsOn, from, to, []);

    static Dictionary<string, IReadOnlyDictionary<string, string>> Assess(
        IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, Dictionary<string, (int, int)>? coverage = null) =>
        Assessment.Assess(nodes, edges, new ScoringOptions(), coverage ?? [], []).Nodes.ToDictionary(n => n.Name, n => n.Props);

    [Fact]
    public void A_cycle_is_one_wave_after_what_it_depends_on()
    {
        var results = Assess(
            [Module("Core"), Module("A"), Module("B"), Module("Web"), Module("Alone")],
            [DependsOn("A", "B"), DependsOn("B", "A"), DependsOn("B", "Core"), DependsOn("Web", "A")]);

        Assert.Equal(["1", "2", "2", "3", "1"], new[] { "Core", "A", "B", "Web", "Alone" }.Select(n => results[n]["wave"]));
        Assert.Equal(results["A"]["cycle"], results["B"]["cycle"]);
        Assert.NotEqual("0", results["A"]["cycle"]);
        Assert.Equal("0", results["Web"]["cycle"]);
        Assert.Equal(("2", "1"), (results["B"]["fanOut"], results["B"]["fanIn"]));
    }

    [Fact]
    public void Cycles_are_found_in_a_long_chain_without_recursion()
    {
        const int Count = 100_000;
        var components = Cycles.Components(["0"], n => [((int.Parse(n) + 1) % Count).ToString()]);

        Assert.Equal(Count, Assert.Single(components).Count);
    }

    [Fact]
    public void An_unknown_input_is_left_out_and_named()
    {
        var results = Assess(
            [Module("Binary"), Module("Source", (Props.Loc, "50000"))], [],
            new() { ["Source"] = (1, 4) });

        // Nothing is known to cost anything for the binary, but what is missing is said.
        Assert.Equal("size, complexity, coverage", results["Binary"]["unknown"]);
        Assert.False(results["Binary"].ContainsKey("coverage"));
        Assert.Equal("25%", results["Source"]["coverage"]);

        // Size at its threshold with no blockers: 0.35 of the 0.75 that is known.
        Assert.Equal("0.47", results["Source"]["effort"]);
        Assert.Equal("M", results["Source"]["effortBand"]);
    }

    [Fact]
    public void Cobertura_counts_a_line_once()
    {
        using var work = new TempEstate();
        var report = work.Write("coverage.xml", """
            <?xml version="1.0"?>
            <!DOCTYPE coverage SYSTEM "http://cobertura.sourceforge.net/xml/coverage-04.dtd">
            <coverage><packages><package name="Shop"><classes>
              <class filename="A.cs"><methods><method><lines><line number="1" hits="1"/></lines></method></methods>
                <lines><line number="1" hits="1"/><line number="2" hits="0"/></lines></class>
              <class filename="A.cs"><lines><line number="2" hits="3"/><line number="3" hits="0"/></lines></class>
            </classes></package></packages></coverage>
            """);

        var (packages, notes) = Coverage.Read([report, Path.Combine(work.Root, "missing.xml")]);

        Assert.Equal((2, 3), packages["shop"]);
        Assert.Equal("Coverage report not read: missing.xml", Assert.Single(notes));
    }

    [Fact]
    public void An_audited_audit_yml_cannot_name_coverage_outside_the_folder()
    {
        using var estate = new TempEstate();
        var config = estate.Write("audit.yml", "coverage: [\"../coverage.xml\"]\n");

        Assert.Throws<InvalidDataException>(() => RuleSettings.CoverageFiles(estate.Root, null));
        Assert.Single(RuleSettings.CoverageFiles(estate.Root, config));
    }

    [Fact]
    public void Bad_scoring_settings_are_refused()
    {
        using var estate = new TempEstate();
        estate.Write("audit.yml", "scoring: { bands: [0.5, 0.2, 0.9] }\n");

        Assert.Throws<InvalidDataException>(() => RuleSettings.Scoring(estate.Root, null));
    }

    [Fact]
    public async Task Run_writes_a_wave_plan_and_sarif()
    {
        using var estate = new TempEstate()
            .Project("Core", "v4.8", "public class Price { public int Of(int n) { if (n > 0 && n < 9) return 1; return 0; } }")
            .Project("Shop", "v4.8", """
                using System.Runtime.Serialization.Formatters.Binary;
                class Store { void Save() { new BinaryFormatter(); } }
                """, """<ProjectReference Include="..\Core\Core.csproj" />""");
        estate.Write("audit.yml", "coverage: [\"coverage.xml\"]\n");
        estate.Write("coverage.xml",
            "<coverage><packages><package name=\"Core\"><classes><class filename=\"Code.cs\"><lines><line number=\"1\" hits=\"1\"/></lines></class></classes></package></packages></coverage>");
        using var work = new TempEstate();
        var outDir = Path.Combine(work.Root, "out");

        Assert.Equal(0, await Commands.Build().Parse(["run", estate.Root, "--db", Path.Combine(work.Root, "audit.db"), "--out", outDir]).InvokeAsync());

        var report = File.ReadAllText(Path.Combine(outDir, "report.md"));
        foreach (var heading in new[] { "Summary", "Inventory", "Risk register", "NFR readiness", "Dependencies and cycles", "Wave plan", "Coverage of the audit" })
            Assert.Contains($"\n## {heading}\n", report);
        Assert.Matches(@"\| 1 \| Core \|.*\| 3\.0 \| 1 \| 0 \| 100% \|", report);
        Assert.Matches(@"\| 2 \| Shop \|.*\| 0 \| 1 \| unknown \| coverage \|", report);
        Assert.Contains("m1 --> m0", report);

        using var sarif = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "report.sarif")));
        var run = sarif.RootElement.GetProperty("runs")[0];
        var result = run.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("ruleId").GetString() == "NET-SER-001");
        var location = result.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.Equal("Shop/Code.cs", location.GetProperty("artifactLocation").GetProperty("uri").GetString());
        Assert.Equal(2, location.GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.NotEmpty(result.GetProperty("partialFingerprints").GetProperty("legacyAudit/v1").GetString()!);
        Assert.Equal("NET-SER-001",
            run.GetProperty("tool").GetProperty("driver").GetProperty("rules")[result.GetProperty("ruleIndex").GetInt32()].GetProperty("id").GetString());
    }
}
