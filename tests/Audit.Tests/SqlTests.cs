using Audit.Adapter.DotNet;
using Audit.Schema;

namespace Audit.Tests;

public class SqlTests
{
    static string Repository(params string[] path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "CLAUDE.md"))) folder = folder.Parent;
        return Path.Combine([folder!.FullName, .. path]);
    }

    public static TheoryData<string, string> Corpus()
    {
        var data = new TheoryData<string, string>();
        foreach (var line in File.ReadLines(Repository("tests", "Audit.Tests", "sql-corpus.tsv")))
        {
            var fields = line.Split('\t');
            data.Add(fields[1], fields.ElementAtOrDefault(2) ?? "");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void Tables_are_read_from_whole_and_partial_SQL(string sql, string expected)
    {
        var uses = SqlText.Read(sql.Replace("{?}", SqlText.Hole.ToString())).Select(u => u.Kind switch
        {
            SqlText.Kind.Read => "READS",
            SqlText.Kind.Write => "WRITES",
            _ => "CALLS",
        } + ":" + (u.Prefixed ? "~" : "") + (u.Name ?? "?"));

        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), uses.Order());
    }

    /// <summary>"Type.Method READS table" for every table and procedure use in the graph, "?" where unknown.</summary>
    static List<string> Uses(AdapterOutput output)
    {
        var nodes = output.Nodes.ToDictionary(n => n.Id);
        string Member(string id) => string.Join('.', nodes[id].Name.Split('(')[0].Split('.')[^2..]);

        var found = new List<string>();
        foreach (var edge in output.Edges)
        {
            var to = nodes.GetValueOrDefault(edge.To);
            if (edge.Type is EdgeType.Reads or EdgeType.Writes || edge.Type == EdgeType.Calls && to?.Type == NodeType.Procedure)
                found.Add($"{Member(edge.From)} {edge.Type.ToString().ToUpperInvariant()} {to!.Name}");
            else if (to?.Name is Constructs.UnknownTable or Constructs.UnknownProcedure)
                found.Add($"{Member(edge.From)} ?");
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>The sample's own list, without the mapped classes, which are read from mappings and not from SQL.</summary>
    static List<string> Expected() => File.ReadLines(Repository("samples", "monolith", "expected-tables.tsv"))
        .Select(l => l.Split('\t'))
        .Where(f => !f[0].StartsWith("CustomerStore.", StringComparison.Ordinal))
        .Select(f => f[2] == "?" ? $"{f[0]} ?" : $"{f[0]} {f[1]} {(f[2].StartsWith("dbo.", StringComparison.Ordinal) && f[1] != "CALLS" ? f[2][4..] : f[2].Replace("dbo.", ""))}")
        .Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Every_use_in_the_sample_monolith_is_found_in_source()
    {
        var (output, failed) = Extractor.Extract(Repository("samples", "monolith"));

        Assert.Equal(0, failed);
        Assert.Equal(Expected(), Uses(output));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_use_in_the_sample_monolith_is_found_in_binaries(bool optimize)
    {
        var framework = Path.Combine(
            Environment.GetEnvironmentVariable("NUGET_PACKAGES")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            "microsoft.netframework.referenceassemblies.net48", "1.0.3", "build", ".NETFramework", "v4.8");
        using var estate = new TempEstate();
        var references = new List<string> { Path.Combine(framework, "System.Data.dll"), Path.Combine(framework, "System.Data.Linq.dll") };
        foreach (var project in new[] { "Depot.Common", "Depot.Orders", "Depot.Inventory", "Depot.Reporting" })
        {
            var source = string.Join('\n', Directory.GetFiles(Repository("samples", "monolith", project), "*.cs").Select(File.ReadAllText));
            BinaryTests.Compile(estate, $"deployed/{project}.dll", project, source, references: [.. references], optimize: optimize);
            if (project == "Depot.Common") references.Add(Path.Combine(estate.Root, "deployed", "Depot.Common.dll"));
        }

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(0, failed);
        Assert.Equal(Expected(), Uses(output));
    }
}
