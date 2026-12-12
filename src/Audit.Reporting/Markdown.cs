using System.Net;
using System.Text;

namespace Audit.Reporting;

public static partial class Report
{
    public static string Markdown(ReportModel model)
    {
        // Encodes HTML as well as the characters that would break a table or start a link.
        static string E(string text) => WebUtility.HtmlEncode(text.ReplaceLineEndings(" "))
            .Replace("\\", "\\\\").Replace("|", "\\|").Replace("[", "\\[").Replace("*", "\\*").Replace("_", "\\_").Replace("`", "\\`");
        static string Cell(string text) => string.Join("<br>", text.Split('\n').Select(E));

        var md = new StringBuilder();
        foreach (var block in Content(model))
        {
            switch (block)
            {
                case Heading h:
                    md.Append('#', h.Level).Append(' ').Append(E(h.Text));
                    break;
                case Paragraph p:
                    md.Append(p.Strong ? $"**{E(p.Text)}**" : E(p.Text));
                    break;
                case Table t:
                    md.Append($"| {string.Join(" | ", t.Headers)} |\n|{string.Concat(t.Headers.Select(_ => "---|"))}");
                    foreach (var row in t.Rows) md.Append($"\n| {string.Join(" | ", row.Select(Cell))} |");
                    break;
                case Bullets b:
                    md.AppendJoin('\n', b.Items.Select(i => $"- {E(i)}"));
                    break;
                case Diagram d:
                    md.Append(Mermaid(d));
                    break;
            }

            md.Append("\n\n");
        }

        return md.ToString().TrimEnd('\n') + "\n";
    }

    static string Mermaid(Diagram diagram)
    {
        // Only characters that cannot end a label or the code block are kept from audited names.
        static string Label(string name) => new([.. name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ' ' ? c : '?')]);

        var mermaid = new StringBuilder("```mermaid\nflowchart LR\n");
        for (var i = 0; i < diagram.Nodes.Count; i++) mermaid.Append($"  m{i}[\"{Label(diagram.Nodes[i].Name)}\"]\n");
        foreach (var (from, to) in diagram.Edges) mermaid.Append($"  m{from} --> m{to}\n");
        return mermaid.Append("```").ToString();
    }
}
