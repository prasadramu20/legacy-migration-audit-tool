using Audit.Analyzers;
using Audit.Schema;

namespace Audit.Tests;

public class RuleTests
{
    static readonly IReadOnlyList<Rule> Rules = RulePack.Load(Path.Combine(AppContext.BaseDirectory, "rules", "dotnet")).Rules;

    static Graph G() => new(Rules);

    /// <summary>For every built-in rule, code it must report and code that comes close but it must not.</summary>
    static readonly Dictionary<string, (Func<Graph> Hit, Func<Graph> Miss)> Cases = new()
    {
        ["NET-SER-001"] = (() => G().Uses("System.Runtime.Serialization.Formatters.Binary.BinaryFormatter"), () => G().Uses("Shop.BinaryFormatter")),
        ["NET-WEB-001"] = (() => G().Inherits("System.Web.UI.Page"), () => G().Uses("System.Web.UI.Page")),
        ["NET-WEB-002"] = (() => G().Uses("System.Web.HttpContext.Current"), () => G().Inherits("System.Web.UI.Page").Uses("System.Web.Services.WebService")),
        ["NET-WEB-003"] = (() => G().Inherits("System.Web.Services.WebService"), () => G().Uses("System.Web.HttpContext")),
        ["NET-WCF-001"] = (() => G().Uses("System.ServiceModel.ServiceContractAttribute"), () => G().Uses("System.ServiceModel.ChannelFactory")),
        ["NET-WCF-002"] = (() => G().Uses("System.ServiceModel.ClientBase"), () => G().Uses("System.ServiceModel.ServiceHost")),
        ["NET-RIA-001"] = (() => G().Uses("System.ServiceModel.DomainServices.Server.DomainService"), () => G().Uses("System.ServiceModel.ServiceHost")),
        ["NET-SL-001"] = (() => G().Framework("silverlight5.0"), () => G().Framework("net50")),
        ["NET-RPC-001"] = (() => G().Uses("System.Runtime.Remoting.Channels.Tcp.TcpChannel"), () => G().Uses("System.Runtime.Serialization.DataContractSerializer")),
        ["NET-RPC-002"] = (() => G().Setting("system.runtime.remoting"), () => G().Setting("system.serviceModel/services/service")),
        ["NET-THR-002"] = (() => G().Uses("System.Runtime.Remoting.Messaging.AsyncResult.AsyncDelegate"), () => G().Uses("System.Runtime.Remoting.Messaging.CallContext")),
        ["NET-APP-001"] = (() => G().Uses("System.AppDomain.CreateDomain"), () => G().Uses("System.AppDomain.CurrentDomain")),
        ["NET-THR-001"] = (() => G().Uses("System.Threading.Thread.Abort"), () => G().Uses("System.Threading.Thread.Sleep")),
        ["NET-INT-001"] = (() => G().Uses("System.Runtime.InteropServices.ComImportAttribute"), () => G().Uses("System.Runtime.InteropServices.GuidAttribute")),
        ["NET-ENT-001"] = (() => G().Inherits("System.EnterpriseServices.ServicedComponent"), () => G().Uses("System.ServiceProcess.ServiceBase")),
        ["NET-WF-001"] = (() => G().Uses("System.Workflow.Runtime.WorkflowRuntime"), () => G().Uses("System.WorkflowItem")),
        ["NET-CAS-001"] = (() => G().Uses("System.Security.Permissions.FileIOPermission"), () => G().Uses("System.Security.Principal.WindowsIdentity")),
        ["NET-DAT-001"] = (() => G().Inherits("System.Data.Linq.DataContext"), () => G().Uses("System.Linq.Enumerable")),
        ["NET-WIN-001"] = (() => G().Uses("Microsoft.Win32.Registry"), () => G().Uses("Microsoft.Win32.SafeHandles.SafeFileHandle")),
        ["NET-WIN-002"] = (() => G().Uses("System.Diagnostics.EventLog"), () => G().Uses("System.Diagnostics.EventSource")),
        ["NET-WIN-003"] = (() => G().Uses("System.DirectoryServices.DirectorySearcher"), () => G().Uses("System.IO.DirectoryInfo")),
        ["NET-MSG-001"] = (() => G().Uses("System.Messaging.MessageQueue"), () => G().Uses("System.Net.Mail.MailMessage")),
    };

    public static TheoryData<string> RuleIds => new(Rules.Select(r => r.Id));

    [Fact]
    public void Every_built_in_rule_has_a_test_case() => Assert.Equal(Cases.Keys.Order(), Rules.Select(r => r.Id).Order());

    [Theory, MemberData(nameof(RuleIds))]
    public void A_rule_matches_what_it_describes(string rule) => Assert.Single(Cases[rule].Hit().Findings(rule));

    [Theory, MemberData(nameof(RuleIds))]
    public void A_rule_does_not_match_what_only_comes_close(string rule) => Assert.Empty(Cases[rule].Miss().Findings(rule));

    [Fact]
    public void A_match_on_an_unresolved_name_is_inferred()
    {
        var finding = Assert.Single(G().Unresolved(EdgeType.Inherits, "Page", "System.Web.UI.Page").Findings("NET-WEB-001"));

        Assert.Equal(Confidence.Inferred, Assert.Single(finding.Evidence).Confidence);
    }

    // A file's usings make System.Web.Widget a candidate for any unknown name in it.
    [Fact]
    public void A_namespace_pattern_needs_a_resolved_name() =>
        Assert.Empty(G().Unresolved(EdgeType.UsesApi, "Widget", "System.Web.Widget").Findings("NET-WEB-002"));

    [Fact]
    public void A_namespace_pattern_matches_a_name_written_in_full()
    {
        var finding = Assert.Single(G().Unresolved(EdgeType.UsesApi, "System.Web.Widget").Findings("NET-WEB-002"));

        Assert.Equal(Confidence.Inferred, Assert.Single(finding.Evidence).Confidence);
    }

    [Fact]
    public void An_exception_applies_to_a_name_written_in_full() =>
        Assert.Empty(G().Unresolved(EdgeType.UsesApi, "System.Web.HttpUtility.Widget").Findings("NET-WEB-002"));

    [Fact]
    public void HttpUtility_is_still_there() =>
        Assert.Empty(G().Uses("System.Web.HttpUtility.ParseQueryString").Findings("NET-WEB-002"));

    [Fact]
    public void An_asynchronous_delegate_call_is_not_remoting() =>
        Assert.Empty(G().Uses("System.Runtime.Remoting.Messaging.AsyncResult.AsyncDelegate").Findings("NET-RPC-001"));

    [Fact]
    public void Several_apis_in_one_place_are_one_finding()
    {
        var finding = Assert.Single(G().Uses("System.Web.HttpContext", 3).Uses("System.Web.HttpRequest", 9).Findings("NET-WEB-002"));

        Assert.Equal(2, finding.Evidence.Count);
        Assert.Equal("System.Web.HttpContext, System.Web.HttpRequest", finding.Props["match"]);
    }

    [Fact]
    public void A_contract_in_generated_client_code_is_not_server_hosting() => Assert.Empty(
        G().Uses("System.ServiceModel.ServiceContractAttribute").Uses("System.CodeDom.Compiler.GeneratedCodeAttribute")
            .Findings("NET-WCF-001"));

    [Fact]
    public void A_contract_declared_by_a_client_is_not_server_hosting() => Assert.Empty(
        G().Uses("System.ServiceModel.ServiceContractAttribute").Uses("System.ServiceModel.ChannelFactory").Findings("NET-WCF-001"));

    [Fact]
    public void A_module_that_hosts_and_calls_is_still_hosting() => Assert.Single(
        G().Uses("System.ServiceModel.ServiceContractAttribute").Uses("System.ServiceModel.ChannelFactory")
            .Uses("System.ServiceModel.ServiceHost").Findings("NET-WCF-001"));

    [Fact]
    public void Client_code_is_reported_once_for_its_outermost_type()
    {
        var finding = Assert.Single(G()
            .UsesFromNested("Add", "System.ServiceModel.ClientBase").UsesFromNested("Subtract", "System.ServiceModel.ClientBase")
            .Findings("NET-WCF-002"));

        Assert.Single(finding.Evidence);
    }

    // Rules about what is missing are in no built-in pack, so one is written here.
    static Graph Absence(out TempEstate folder)
    {
        folder = new TempEstate();
        folder.Write("pack.yml", Pack);
        folder.Write("a.yml",
            "id: TEST-ABSENT\nfamily: nfr\ntitle: t\nseverity: low\nscope: web\nmatch: { absent: { api: [log4net.*], package: [Serilog] } }\n");
        return new Graph(RulePack.Load(folder.Root).Rules);
    }

    [Fact]
    public void An_absence_is_reported_for_a_web_module()
    {
        var graph = Absence(out var folder);
        using (folder) Assert.Single(graph.Web().Findings("TEST-ABSENT"));
    }

    [Fact]
    public void An_absence_is_not_concluded_from_code_that_was_partly_read()
    {
        var graph = Absence(out var folder);
        using var _ = folder;

        var (nodes, _2) = graph.Web().Partial().Match();

        Assert.DoesNotContain(nodes, n => n.Type == NodeType.Finding);
        Assert.Equal("App", nodes.Single(n => n.Name == "TEST-ABSENT").Props["notAssessed"]);
    }

    [Fact]
    public void A_named_package_counts_against_an_absence()
    {
        var graph = Absence(out var folder);
        using (folder) Assert.Empty(graph.Web().Package("Serilog").Findings("TEST-ABSENT"));
    }

    [Fact]
    public void The_fingerprint_ignores_line_numbers() =>
        Assert.Equal(
            G().Inherits("System.Web.UI.Page", 3).Findings("NET-WEB-001").Single().Props["fingerprint"],
            G().Inherits("System.Web.UI.Page", 40).Findings("NET-WEB-001").Single().Props["fingerprint"]);

    const string Pack = "id: p\nversion: 1\n";
    static string RuleFile(string id, string match = "{ usesApi: [A] }") =>
        $"id: {id}\nfamily: blocker\ntitle: t\nseverity: low\nmatch: {match}\n";

    [Fact]
    public void A_duplicate_rule_id_is_an_error_within_and_across_packs()
    {
        using var folder = new TempEstate();
        folder.Write("one/pack.yml", Pack);
        folder.Write("one/a.yml", RuleFile("R"));
        folder.Write("two/pack.yml", Pack);
        folder.Write("two/a.yml", RuleFile("R"));
        string[] both = [Path.Combine(folder.Root, "one"), Path.Combine(folder.Root, "two")];

        Assert.Throws<InvalidDataException>(() => RulePack.LoadAll(both));

        folder.Write("one/b.yml", RuleFile("R"));
        Assert.Throws<InvalidDataException>(() => RulePack.Load(both[0]));
    }

    [Theory]
    [InlineData("{ }")]
    [InlineData("{ usesAip: [A] }")]
    [InlineData("{ configElement: [{ element: a, values: [b] }] }")]
    [InlineData("{ absent: { api: [A] } }")]
    public void A_rule_that_could_never_work_is_rejected(string match)
    {
        using var folder = new TempEstate();
        folder.Write("pack.yml", Pack);
        folder.Write("a.yml", RuleFile("R", match));

        Assert.Throws<InvalidDataException>(() => RulePack.Load(folder.Root));
    }

    [Fact]
    public void Only_a_settings_file_the_user_passes_can_name_a_pack_outside_the_audited_folder()
    {
        using var estate = new TempEstate();
        var found = estate.Write("audit.yml", "rulePacks: [\"../elsewhere\"]\n");

        Assert.Throws<InvalidDataException>(() => RuleSettings.PackFolders(estate.Root, null));
        Assert.Single(RuleSettings.PackFolders(estate.Root, found));
    }
}
