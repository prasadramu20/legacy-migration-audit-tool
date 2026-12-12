using System.Text.Json;
using System.Text.Json.Serialization;

namespace Audit.Schema;

public sealed record AdapterOutput(
    string Adapter,
    string AdapterVersion,
    IReadOnlyList<Node> Nodes,
    IReadOnlyList<Edge> Edges,
    IReadOnlyList<Diagnostic> Diagnostics);

public static class SchemaVersion
{
    public const int Major = 1;
    public const int Minor = 4;
    public static readonly string Current = $"{Major}.{Minor}";
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ManifestRecord), "manifest")]
[JsonDerivedType(typeof(NodeRecord), "node")]
[JsonDerivedType(typeof(EdgeRecord), "edge")]
[JsonDerivedType(typeof(DiagnosticRecord), "diagnostic")]
[JsonDerivedType(typeof(EndRecord), "end")]
abstract record JsonRecord;
sealed record ManifestRecord(string Schema, string Adapter, string AdapterVersion) : JsonRecord;
sealed record NodeRecord(Node Node) : JsonRecord;
sealed record EdgeRecord(Edge Edge) : JsonRecord;
sealed record DiagnosticRecord(Diagnostic Diagnostic) : JsonRecord;
sealed record EndRecord(int Nodes, int Edges, int Diagnostics) : JsonRecord;

/// <summary>The adapter protocol: one record per line, opened by a manifest and closed by an end record.</summary>
public static class JsonLines
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public static void Write(TextWriter writer, AdapterOutput output)
    {
        void Line(JsonRecord record) => writer.Write(JsonSerializer.Serialize(record, Options) + "\n");

        Line(new ManifestRecord(SchemaVersion.Current, output.Adapter, output.AdapterVersion));
        foreach (var node in output.Nodes) Line(new NodeRecord(node));
        foreach (var edge in output.Edges) Line(new EdgeRecord(edge));
        foreach (var diagnostic in output.Diagnostics) Line(new DiagnosticRecord(diagnostic));
        Line(new EndRecord(output.Nodes.Count, output.Edges.Count, output.Diagnostics.Count));
    }

    /// <exception cref="InvalidDataException">The file is malformed, truncated or of an unknown major version.</exception>
    public static AdapterOutput Read(TextReader reader)
    {
        ManifestRecord? manifest = null;
        EndRecord? end = null;
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        var diagnostics = new List<Diagnostic>();
        var number = 0;

        while (reader.ReadLine() is { } line)
        {
            number++;
            if (line.Length == 0) continue;
            if (end is not null) throw new InvalidDataException($"Line {number}: data after the end record.");

            JsonRecord record;
            try
            {
                record = JsonSerializer.Deserialize<JsonRecord>(line, Options)
                    ?? throw new InvalidDataException($"Line {number}: empty record.");
            }
            catch (Exception e) when (e is JsonException or NotSupportedException)
            {
                throw new InvalidDataException($"Line {number}: not a valid record.", e);
            }

            if (manifest is null)
            {
                manifest = record as ManifestRecord
                    ?? throw new InvalidDataException("The first record must be the manifest.");
                if (manifest.Schema.Split('.')[0] != SchemaVersion.Major.ToString())
                    throw new InvalidDataException($"Unsupported schema version {manifest.Schema}.");
                continue;
            }

            switch (record)
            {
                case NodeRecord n: nodes.Add(n.Node); break;
                case EdgeRecord e: edges.Add(e.Edge); break;
                case DiagnosticRecord d: diagnostics.Add(d.Diagnostic); break;
                case EndRecord e: end = e; break;
                default: throw new InvalidDataException($"Line {number}: unexpected manifest.");
            }
        }

        if (manifest is null || end is null) throw new InvalidDataException("The file is truncated: no end record.");
        if (end.Nodes != nodes.Count || end.Edges != edges.Count || end.Diagnostics != diagnostics.Count)
            throw new InvalidDataException("The end record does not match the number of records read.");

        return new AdapterOutput(manifest.Adapter, manifest.AdapterVersion, nodes, edges, diagnostics);
    }
}
