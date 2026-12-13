using Audit.Schema;

namespace Audit.Reporting;

/// <summary>
/// A part of the report that an add-on writes from the graph, by having a public class that implements this,
/// with a constructor that takes nothing. It appears in every format that renders the report's blocks.
/// </summary>
public interface IReportSection
{
    string Id { get; }

    /// <summary>Whether it belongs with the dependencies and seams: after them in a report, and on their page.</summary>
    bool BesideDependencies => false;

    IReadOnlyList<Report.Block> Write(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges);
}

public static partial class Report
{
    /// <summary>The section that answers which code uses which table. No add-on must not read as no sharing.</summary>
    public const string TableSection = "tables";

    static List<Block> Added(
        IReadOnlyList<IReportSection> sections, bool besideDependencies, IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var blocks = new List<Block>();
        if (!besideDependencies && !sections.Any(s => s.Id == TableSection))
        {
            blocks.Add(new Heading(2, "Table usage"));
            blocks.Add(new Paragraph("Not assessed: which code reads and writes which table is supplied by an add-on pack."));
        }

        foreach (var section in sections.Where(s => s.BesideDependencies == besideDependencies).OrderBy(s => s.Id, StringComparer.Ordinal))
            blocks.AddRange(section.Write(nodes, edges));
        return blocks;
    }
}
