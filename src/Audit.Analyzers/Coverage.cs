using System.Xml;
using System.Xml.Linq;

namespace Audit.Analyzers;

/// <summary>Line coverage from Cobertura reports, by package name, which for .NET is the assembly name.</summary>
public static class Coverage
{
    /// <returns>Covered and total lines per package, and what could not be read.</returns>
    public static (IReadOnlyDictionary<string, (int Covered, int Total)> Packages, IReadOnlyList<string> Notes) Read(
        IEnumerable<string> files)
    {
        // A line is covered if any report, or any class sharing the file, saw it run.
        var lines = new Dictionary<string, Dictionary<(string File, int Line), bool>>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();

        foreach (var file in files)
        {
            // Cobertura files name a DTD. It is skipped, never fetched.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            XDocument xml;
            try
            {
                using var reader = XmlReader.Create(file, settings);
                xml = XDocument.Load(reader);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
            {
                notes.Add($"Coverage report not read: {Path.GetFileName(file)}");
                continue;
            }

            if (xml.Root?.Name.LocalName != "coverage")
            {
                notes.Add($"Not a Cobertura report: {Path.GetFileName(file)}");
                continue;
            }

            foreach (var package in xml.Descendants("package"))
            {
                var name = (string?)package.Attribute("name") ?? "";
                if (!lines.TryGetValue(name, out var seen)) lines[name] = seen = [];
                foreach (var type in package.Descendants("class"))
                {
                    var source = (string?)type.Attribute("filename") ?? "";
                    foreach (var line in type.Descendants("line"))
                    {
                        if (!int.TryParse((string?)line.Attribute("number"), out var number)) continue;
                        var hit = long.TryParse((string?)line.Attribute("hits"), out var hits) && hits > 0;
                        seen[(source, number)] = seen.GetValueOrDefault((source, number)) || hit;
                    }
                }
            }
        }

        return (lines.Where(p => p.Value.Count > 0).ToDictionary(
            p => p.Key, p => (p.Value.Values.Count(hit => hit), p.Value.Count), StringComparer.OrdinalIgnoreCase), notes);
    }
}
