using Audit.Adapter.DotNet;
using Audit.Schema;

namespace Audit.Tests;

/// <summary>The code patterns both paths must recognise, and agree on.</summary>
public class ConstructTests
{
    const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Runtime.InteropServices;
        using System.Threading.Tasks;

        namespace Shop
        {
            static class Log { public static void Write(Exception e) { } }

            public class Bad
            {
                public static Dictionary<string, int> Cache = new Dictionary<string, int>();
                const string ApiKey = "Zz9Zz9Zz9";

                public void Swallow() { try { Work(); } catch (Exception) { } }
                public void Hide() { try { Work(); } catch (Exception) { Work(); } }
                public string Query(string id) { return "SELECT Name FROM Item WHERE Id = '" + id + "'"; }
                public string Interpolated(string id) { return $"delete from Item where Id = {id}"; }
                public string Mixed(string prefix, string id) { return $"SELECT Name FROM {prefix}Item WHERE Id = {id}"; }
                public string Ordered(string prefix, string order) { return "SELECT Name FROM " + prefix + "Item ORDER BY " + order; }
                public void Append(string path) { using (var file = new System.IO.StreamWriter(path)) { } }
                public void Wrap(System.IO.FileStream stream) { using var file = new System.IO.StreamWriter(stream, System.Text.Encoding.UTF8); }
                public string Connect() { return "Server=a;Password=Zz9Zz9Zz9"; }
                public void Ignore() { try { Work(); } catch (Exception e) { Work(); } }
                void Work() { }
            }

            [System.CodeDom.Compiler.GeneratedCode("tool", "1")]
            public class Resources { static object cached; public static void Set() { cached = new object(); } }

            public class Fine
            {
                static readonly int Limit = 3;
                const string PasswordField = "password";
                const string Hint = "Password=";

                public void Rethrow() { try { Work(); } catch (Exception) { throw; } }
                public void Report() { try { Work(); } catch (Exception e) { Log.Write(e); } }
                Exception _last;
                public void Keep() { try { Work(); } catch (Exception e) { _last = e; } }
                public void Pass() { try { Work(); } catch (Exception e) { Handle(e); } }
                public string Read() { try { Work(); return ""; } catch (Exception e) { return e.Message; } }
                void Handle(Exception e) { }
                public async Task Later() { await Task.Delay(Limit); }
                public string Query() { return "SELECT Name FROM Item " + "WHERE Id = 1"; }
                public string Title(string name) { return "Select a file: " + name; }
                public string Prefixed(string prefix, string parm) { return $"SELECT Name FROM {prefix}Item WHERE Id = {parm}Id"; }
                public string Added(string prefix) { return "delete from " + prefix + "Item where Active = 1"; }
                public string Formatted(string prefix, string parm) { return string.Format("SELECT Name FROM {0}Item WHERE Id = {1}Id", prefix, parm); }
                public void Buffer() { using var text = new System.IO.StreamWriter(new System.IO.MemoryStream()); }
                public void Send(Request request) { using (var text = new System.IO.StreamWriter(request.GetRequestStream())) { } }
                public void Post(Request request) { var body = request.GetRequestStream(); var text = new System.IO.StreamWriter(body, System.Text.Encoding.UTF8); }
                void Work() { }
            }

            public class Request { public System.IO.Stream GetRequestStream() { return null; } }

            [ComImport, Guid("00000000-1111-2222-3333-444444444444")]
            public interface IPrinter { void Print(); }
        }
        """;

    static List<string> Found(AdapterOutput output)
    {
        var names = output.Nodes.ToDictionary(n => n.Id, n => n.Name);
        return output.Edges.Where(e => e.Type == EdgeType.Has)
            .Select(e => $"{names[e.To]} {names[e.From].Split('(')[0].Split('.', 2)[1]}")
            .Order(StringComparer.Ordinal).ToList();
    }

    static readonly string[] Expected =
    [
        "emptyCatch Bad.Swallow",
        "fileWriter Bad.Append",
        "fileWriter Bad.Wrap",
        "hardcodedSecret Bad",
        "hardcodedSecret Bad.Connect",
        "silentCatch Bad.Hide",
        "silentCatch Bad.Ignore",
        "sqlConcatenation Bad.Interpolated",
        "sqlConcatenation Bad.Mixed",
        "sqlConcatenation Bad.Ordered",
        "sqlConcatenation Bad.Query",
        "staticMutableState Bad",
    ];

    static bool UsesComImport(AdapterOutput output) => output.Edges.Any(e => e.Type == EdgeType.UsesApi
        && output.Nodes.Single(n => n.Id == e.To).Name.Contains("ComImport"));

    [Fact]
    public void Source_shows_the_patterns_and_never_a_secret_value()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source);

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Equal(Expected, Found(output));
        Assert.True(UsesComImport(output));
        var written = new StringWriter();
        JsonLines.Write(written, output);
        Assert.DoesNotContain("Zz9", written.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_binary_shows_the_same_patterns(bool optimize)
    {
        using var estate = new TempEstate();
        BinaryTests.Compile(estate, "Shop.dll", "Shop", Source, optimize: optimize);

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Equal(Expected, Found(output));
        Assert.True(UsesComImport(output));
    }

    [Fact]
    public void A_module_with_unresolved_references_is_partial_until_its_binary_is_read()
    {
        const string Reference = "<Reference Include=\"Vendor.Missing\" />";
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }", Reference);
        var (partial, _) = Extractor.Extract(estate.Root);
        Assert.Equal("partial", partial.Nodes.Single(n => n.Type == NodeType.Module).Props[Props.Analysis]);

        BinaryTests.Compile(estate, "Shop.dll", "Shop", "class A { }");
        var (complete, _) = Extractor.Extract(estate.Root);
        Assert.False(complete.Nodes.Single(n => n.Type == NodeType.Module).Props.ContainsKey(Props.Analysis));
    }
}
