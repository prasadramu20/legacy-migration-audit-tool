using Audit.Adapter.DotNet;
using Audit.Schema;

namespace Audit.Tests;

/// <summary>Estates that are untidy in the ways real ones are.</summary>
public class EstateTests
{
    static AdapterOutput Extract(TempEstate estate) => Extractor.Extract(estate.Root).Output;

    static List<Node> Of(AdapterOutput output, NodeType type) => output.Nodes.Where(n => n.Type == type).ToList();

    static TempEstate TwoClients()
    {
        var estate = new TempEstate();
        foreach (var folder in new[] { "One", "Two" })
        {
            estate.Write($"{folder}/Client.csproj",
                "<Project><PropertyGroup><AssemblyName>Client</AssemblyName></PropertyGroup><ItemGroup><Compile Include=\"A.cs\" /></ItemGroup></Project>");
            estate.Write($"{folder}/A.cs", "namespace Client { class Program { void Run() { } } }");
        }

        return estate;
    }

    [Fact]
    public void Projects_that_share_an_assembly_name_stay_separate_modules()
    {
        using var estate = TwoClients();

        var output = Extract(estate);

        Assert.Equal(["Client (One)", "Client (Two)"], Of(output, NodeType.Module).Select(m => m.Name).Order());
        Assert.Equal(2, Of(output, NodeType.Type).Count);
        Assert.Equal(2, Of(output, NodeType.Method).Count);
    }

    [Theory]
    [InlineData("<TargetFrameworkIdentifier>Silverlight</TargetFrameworkIdentifier>")]
    [InlineData("<ProjectTypeGuids>{A1591282-1198-4647-A2B1-27E5FF5F6F3B};{fae04ec0-301f-11d3-bf4b-00c04f79efbc}</ProjectTypeGuids>")]
    public void A_silverlight_project_is_not_taken_for_net_framework(string property)
    {
        using var estate = new TempEstate();
        estate.Write("App/App.csproj",
            $"<Project><PropertyGroup>{property}<TargetFrameworkVersion>v5.0</TargetFrameworkVersion></PropertyGroup></Project>");

        var module = Assert.Single(Of(Extract(estate), NodeType.Module));

        Assert.Equal("silverlight5.0", module.Props[Props.TargetFramework]);
    }

    [Fact]
    public void A_library_referenced_by_path_is_listed()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }",
            "<Reference Include=\"Acme.Grid\"><HintPath>..\\..\\Shared\\Acme.Grid.dll</HintPath></Reference>");

        var output = Extract(estate);

        var library = Assert.Single(Of(output, NodeType.Package));
        Assert.Equal("Acme.Grid", library.Name);
        Assert.Contains(output.Edges, e => e.Type == EdgeType.DependsOn && e.To == library.Id);
    }

    [Theory]
    [InlineData("lib/xunit.dll", "xunit", true)]
    [InlineData("anywhere/Newtonsoft.Json.dll", "Newtonsoft.Json", true)]
    [InlineData("lib/Acme.Grid.dll", "Acme.Grid", true)]
    [InlineData("lib/Shop.Common.dll", "Shop.Common", false)]
    [InlineData("deployed/Acme.Grid.dll", "Acme.Grid", false)]
    public void A_dll_is_third_party_only_with_a_reason(string file, string name, bool expected) =>
        Assert.Equal(expected, ThirdParty(file, name, new AuditConfig()));

    [Fact]
    public void The_estate_can_claim_a_dll_as_its_own() =>
        Assert.False(ThirdParty("lib/Acme.Grid.dll", "Acme.Grid", new AuditConfig { FirstParty = ["lib/**"] }));

    static bool ThirdParty(string file, string name, AuditConfig config)
    {
        using var estate = new TempEstate().Project("Shop.Web", "v4.8", "class A { }");
        return Extractor.IsThirdParty(estate.Root, config, name, file);
    }
}
