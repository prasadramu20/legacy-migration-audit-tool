namespace Audit.Reporting;

/// <summary>
/// A way of writing the report. Markdown and SARIF are built in; an add-on supplies more by having
/// a public class that implements this, with a constructor that takes nothing.
/// </summary>
public interface IReportFormat
{
    /// <summary>Also the file extension, such as "md".</summary>
    string Id { get; }

    string Name { get; }

    /// <summary>What the format is good for, in a sentence.</summary>
    string Use { get; }

    string ContentType { get; }

    /// <summary>True if a browser can show it in the page, and so print it.</summary>
    bool Preview { get; }

    byte[] Write(ReportModel model);
}

public sealed record ReportFormat(
    string Id, string Name, string Use, string ContentType, Func<ReportModel, byte[]> Writer, bool Preview = false) : IReportFormat
{
    public byte[] Write(ReportModel model) => Writer(model);

    public static IReadOnlyList<IReportFormat> BuiltIn { get; } =
    [
        new ReportFormat("md", "Markdown", "For a wiki or repository.", "text/markdown; charset=utf-8",
            m => System.Text.Encoding.UTF8.GetBytes(Report.Markdown(m))),
        new ReportFormat("sarif", "SARIF", "Findings only, for other tools.", "application/sarif+json",
            m => System.Text.Encoding.UTF8.GetBytes(Report.Sarif(m))),
    ];
}
