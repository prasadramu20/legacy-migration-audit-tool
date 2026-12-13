using Audit.Adapter.DotNet;
using Audit.Schema;

namespace Audit.Tests;

public class ConfigTests
{
    [Fact]
    public void Security_switches_of_one_element_are_kept_together_and_keys_are_not()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        estate.Write("Shop/Web.config", """
            <configuration><system.web>
              <httpCookies requireSSL="false" httpOnlyCookies="false" />
              <machineKey validationKey="0123456789ABCDEF" validation="SHA1" />
            </system.web></configuration>
            """);

        var nodes = Extractor.Extract(estate.Root).Output.Nodes;

        var cookies = nodes.Single(n => n.Name == "system.web/httpCookies");
        Assert.Equal("false", cookies.Props["requireSSL"]);
        Assert.Equal("false", cookies.Props["httpOnlyCookies"]);
        var key = nodes.Single(n => n.Name == "system.web/machineKey");
        Assert.Equal("SHA1", key.Props["validation"]);
        Assert.DoesNotContain(key.Props.Values, v => v.Contains("0123456789", StringComparison.Ordinal));
    }

    const string Secret = "Hunter2Hunter2";

    const string WebConfig = $"""
        <configuration>
          <connectionStrings>
            <add name="Shop" providerName="System.Data.SqlClient" connectionString="Server=db01;Database=ShopDb;User Id=sa;Password={Secret}" />
            <add name="Model" providerName="System.Data.EntityClient" connectionString="metadata=res://*;provider connection string=&quot;Data Source=db01;Initial Catalog=ModelDb;Pwd={Secret}&quot;" />
            <add name="Trusted" connectionString="Server=db01;Database=Other;Integrated Security=true" />
          </connectionStrings>
          <appSettings>
            <add key="ApiKey" value="{Secret}" />
            <add key="PageSize" value="20" />
          </appSettings>
          <system.web>
            <sessionState mode="InProc" />
            <compilation debug="true" />
          </system.web>
          <system.serviceModel><services><service name="Shop.OrderService">
            <endpoint binding="basicHttpBinding" contract="Shop.IOrderService" />
          </service></services></system.serviceModel>
        </configuration>
        """;

    [Fact]
    public void Configuration_is_recorded_without_any_secret_value()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "class A { }");
        estate.Write("Shop/Web.config", WebConfig);

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(0, failed);
        var stores = output.Nodes.Where(n => n.Type == NodeType.DataStore).ToDictionary(n => n.Name);
        Assert.Equal("ShopDb", stores["Shop"].Props[Props.Database]);
        Assert.Equal("ModelDb", stores["Model"].Props[Props.Database]);
        Assert.Equal("true", stores["Model"].Props[Props.ContainsSecret]);
        Assert.False(stores["Trusted"].Props.ContainsKey(Props.ContainsSecret));

        var settings = output.Nodes.Where(n => n.Type == NodeType.Setting).ToList();
        Assert.Contains(settings, n => n.Name == "appSettings/add ApiKey");
        Assert.DoesNotContain(settings, n => n.Name.Contains("PageSize"));
        Assert.Equal("InProc", settings.Single(n => n.Name == "system.web/sessionState").Props["mode"]);
        Assert.Contains(settings, n => n.Props[Props.Element] == "system.serviceModel/services/service/endpoint");

        // Nothing written by the adapter may hold the password or the server.
        var written = new StringWriter();
        JsonLines.Write(written, output);
        Assert.DoesNotContain(Secret, written.ToString());
        Assert.DoesNotContain("db01", written.ToString());
    }

    [Fact]
    public void Broken_or_hostile_configuration_is_reported_without_quoting_it()
    {
        using var estate = new TempEstate();
        estate.Write("a/web.config", $"<configuration><add password=\"{Secret}\"");
        estate.Write("b/web.config", "<!DOCTYPE c [<!ENTITY a \"b\">]><configuration>&a;</configuration>");

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(2, failed);
        Assert.DoesNotContain(output.Diagnostics, d => d.Message.Contains(Secret));
    }

    [Fact]
    public void Markup_and_package_lists_become_endpoints_and_packages()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", "namespace Shop { class CartPage { } }",
            "<PackageReference Include=\"Dapper\"><Version>2.0.0</Version></PackageReference>");
        estate.Write("Shop/Cart.aspx", "<%-- c --%>\n<%@ Page Language=\"C#\" Inherits=\"Shop.CartPage\" %>");
        estate.Write("Shop/Menu.ascx", "<%@ Control Language=\"C#\" %>");
        estate.Write("Shop/packages.config", "<packages><package id=\"Newtonsoft.Json\" version=\"6.0.8\" /></packages>");

        var (output, _) = Extractor.Extract(estate.Root);

        var endpoints = output.Nodes.Where(n => n.Type == NodeType.Endpoint).ToDictionary(n => n.Name);
        Assert.Equal("webforms", endpoints["Shop/Cart.aspx"].Props[Props.Protocol]);
        var exposes = Assert.Single(output.Edges, e => e.Type == EdgeType.Exposes);
        Assert.Equal("Shop.CartPage", output.Nodes.Single(n => n.Id == exposes.From).Name);
        Assert.Equal(["Dapper", "Newtonsoft.Json"], output.Nodes.Where(n => n.Type == NodeType.Package).Select(n => n.Name).Order());
    }
}
