using Audit.Schema;

namespace Audit.Tests;

public class SchemaTests
{
    static readonly Evidence At = new("a/Code.cs", 3, 5, Confidence.Source);

    static AdapterOutput Sample() => new("dotnet", "0.1.0",
        [new Node(NodeType.Type, "t:1", "Shop.A", new Dictionary<string, string> { ["qualifiedName"] = "Shop.A" }, [At])],
        [new Edge(EdgeType.Inherits, "t:1", "x:1", [At])],
        [new Diagnostic("warning", "a.csproj", "Reference not resolved: V")]);

    static string Written()
    {
        var writer = new StringWriter();
        JsonLines.Write(writer, Sample());
        return writer.ToString();
    }

    static AdapterOutput Read(string text) => JsonLines.Read(new StringReader(text));

    [Fact]
    public void JsonLines_round_trips()
    {
        var output = Read(Written());

        Assert.Equal("Shop.A", Assert.Single(output.Nodes).Props["qualifiedName"]);
        Assert.Equal(At, Assert.Single(Assert.Single(output.Edges).Evidence));
        Assert.Equal(Sample().Diagnostics, output.Diagnostics);
    }

    [Fact]
    public void A_truncated_file_is_rejected()
    {
        var lines = Written().TrimEnd('\n').Split('\n');
        Assert.Throws<InvalidDataException>(() => Read(string.Join('\n', lines[..^1])));
        Assert.Throws<InvalidDataException>(() => Read(string.Join('\n', lines.Where((_, i) => i != 1))));
    }

    [Fact]
    public void An_unknown_major_version_is_rejected_and_a_newer_minor_is_not()
    {
        string As(string version) => Written().Replace($"\"schema\":\"{SchemaVersion.Current}\"", $"\"schema\":\"{version}\"");

        Assert.Throws<InvalidDataException>(() => Read(As("2.0")));
        Assert.Single(Read(As("1.7")).Nodes);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"kind\":\"node\"}")]
    [InlineData("{\"kind\":\"mystery\"}")]
    public void A_malformed_record_is_rejected(string line) =>
        Assert.Throws<InvalidDataException>(() => Read(line + "\n"));

    [Fact]
    public void Ids_and_fingerprints_depend_only_on_the_logical_key()
    {
        Assert.Equal(Identity.NodeId(NodeType.Type, "A", "N.T"), Identity.NodeId(NodeType.Type, "A", "N.T"));
        Assert.NotEqual(Identity.NodeId(NodeType.Type, "A", "N.T"), Identity.NodeId(NodeType.Type, "B", "N.T"));
        Assert.NotEqual(Identity.NodeId(NodeType.Type, "ab", "c"), Identity.NodeId(NodeType.Type, "a", "bc"));
        Assert.NotEqual(Identity.Fingerprint("R1", "t:1", "Api"), Identity.Fingerprint("R2", "t:1", "Api"));
    }
}
