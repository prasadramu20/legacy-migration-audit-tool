using Audit.Adapter.DotNet;
using Audit.Analyzers;
using Audit.Schema;

namespace Audit.Tests;

public class AdapterTests
{
    const string Source = """
        using System.IO;
        using System.Runtime.Serialization.Formatters.Binary;
        using System.Web.UI;

        namespace Shop
        {
            public class CartPage : Page
            {
                public void Save(Stream stream) { new BinaryFormatter().Serialize(stream, Name()); }
                string Name() { return "cart"; }
            }
        }
        """;

    static List<Node> Findings(AdapterOutput output)
    {
        var rules = RulePack.Load(Path.Combine(AppContext.BaseDirectory, "rules", "dotnet")).Rules;
        return Blockers.Match(output.Nodes, output.Edges, rules).Nodes.Where(n => n.Type == NodeType.Finding).ToList();
    }

    [Fact]
    public void With_reference_assemblies_findings_have_source_confidence()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source, "<Reference Include=\"System.Web\" />");

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(0, failed);
        Assert.Empty(output.Diagnostics);
        var findings = Findings(output);
        Assert.Equal(["NET-SER-001", "NET-WEB-001"], findings.Select(f => f.Props["ruleId"]).Order());
        Assert.All(findings, f => Assert.All(f.Evidence, e => Assert.Equal(Confidence.Source, e.Confidence)));
        var call = Assert.Single(output.Edges, e => e.Type == EdgeType.Calls);
        Assert.Contains(output.Nodes, n => n.Id == call.To && n.Name == "Shop.CartPage.Name()");
    }

    [Fact]
    public void Without_reference_assemblies_findings_are_inferred_and_the_gap_is_reported()
    {
        // No reference assemblies exist for .NET Framework 1.1 on any machine.
        using var estate = new TempEstate().Project("Shop", "v1.1", Source);

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Contains(output.Diagnostics, d => d.Message.StartsWith("No reference assemblies"));
        var findings = Findings(output);
        Assert.Equal(["NET-SER-001", "NET-WEB-001"], findings.Select(f => f.Props["ruleId"]).Order());
        Assert.All(findings, f => Assert.All(f.Evidence, e => Assert.Equal(Confidence.Inferred, e.Confidence)));
    }

    const string Service = """
        <%@ WebService Language="C#" Class="Updater" %>
        using System.Web.Services;

        public class Updater : WebService
        {
            [WebMethod]
            public string Check() { return ""; }
        }
        """;

    [Fact]
    public void Code_written_inside_a_web_service_file_is_analysed()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }", "<Reference Include=\"System.Web.Services\" />");
        estate.Write("Shop/upgrade/Updater.asmx", Service);
        // The code is behind this one, so there is nothing more to read.
        estate.Write("Shop/Other.asmx", """<%@ WebService Language="C#" CodeBehind="Other.asmx.cs" Class="Other" %>""");

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Empty(output.Diagnostics);
        var findings = Findings(output).Where(f => f.Props["ruleId"] == "NET-WEB-003").ToList();
        Assert.NotEmpty(findings);
        Assert.All(findings.SelectMany(f => f.Evidence), e => Assert.Equal("Shop/upgrade/Updater.asmx", e.File));
        var method = Assert.Single(output.Nodes, n => n.Type == NodeType.Method);
        Assert.Equal(7, method.Evidence[0].Line);
        var type = Assert.Single(output.Nodes, n => n.Type == NodeType.Type && n.Name == "Updater");
        Assert.Contains(output.Edges, e => e.Type == EdgeType.Exposes && e.From == type.Id);
    }

    [Fact]
    public void Inline_code_that_cannot_be_read_is_reported()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        estate.Write("Shop/Basic.asmx", "<%@ WebService Language=\"VB\" Class=\"Basic\" %>\nPublic Class Basic\nEnd Class");
        estate.Write("site/Loose.ashx", "<%@ WebHandler Language=\"C#\" Class=\"Loose\" %>\npublic class Loose { }");

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Contains(output.Diagnostics, d => d.Message.StartsWith("2 .asmx, .ashx or .svc files"));
    }

    [Fact]
    public void A_broken_project_is_reported_and_the_rest_is_scanned()
    {
        using var estate = new TempEstate().Project("Good", "v4.8", "class A { }");
        estate.Write("Bad/Bad.csproj", "<Project>");
        // DTDs are refused, so a hostile project cannot expand entities.
        estate.Write("Evil/Evil.csproj", "<!DOCTYPE p [<!ENTITY a \"b\">]><Project>&a;</Project>");
        estate.Write("loose/Orphan.cs", "class B { }");

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(2, failed);
        Assert.Single(output.Nodes, n => n.Type == NodeType.Module);
        Assert.Contains(output.Diagnostics, d => d.Message.StartsWith("1 C# files belong to no project"));
    }

    [Fact]
    public void Projects_sharing_an_assembly_name_are_named_with_their_folders()
    {
        using var estate = new TempEstate();
        estate.Write("one/One.csproj", "<Project><PropertyGroup><AssemblyName>Common</AssemblyName></PropertyGroup></Project>");
        estate.Write("two/Two.csproj", "<Project><PropertyGroup><AssemblyName>Common</AssemblyName></PropertyGroup></Project>");

        var (output, _) = Extractor.Extract(estate.Root);

        Assert.Equal(["Common (one)", "Common (two)"], output.Nodes.Where(n => n.Type == NodeType.Module).Select(n => n.Name).Order());
    }

    [Fact]
    public void Source_outside_the_scan_root_is_not_read()
    {
        using var estate = new TempEstate();
        estate.Write("outside/Secret.cs", "class Secret { }");
        estate.Write("root/P/P.csproj", """<Project><ItemGroup><Compile Include="..\..\outside\Secret.cs" /></ItemGroup></Project>""");

        var (output, _) = Extractor.Extract(Path.Combine(estate.Root, "root"));

        Assert.DoesNotContain(output.Nodes, n => n.Name == "Secret");
        Assert.Contains(output.Diagnostics, d => d.Message.StartsWith("Source file outside the scan root"));
    }
}
