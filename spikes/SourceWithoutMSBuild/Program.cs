// Spike: how much can Roslyn resolve from old project files without MSBuild?
// Throwaway code. Usage: <sample estate dir>
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var estate = args[0];
var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

// project, name as written in source, namespace, expected symbol (type, or type.member)
(string Project, string Name, string Namespace, string Expected)[] expected =
[
    ("Shop.Core", "BinaryFormatter", "System.Runtime.Serialization.Formatters.Binary", "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter"),
    ("Shop.Core", "MD5", "System.Security.Cryptography", "System.Security.Cryptography.MD5"),
    ("Shop.Core", "MarshalByRefObject", "System", "System.MarshalByRefObject"),
    ("Shop.Core", "ChannelServices", "System.Runtime.Remoting.Channels", "System.Runtime.Remoting.Channels.ChannelServices"),
    ("Shop.Core", "TcpChannel", "System.Runtime.Remoting.Channels.Tcp", "System.Runtime.Remoting.Channels.Tcp.TcpChannel"),
    ("Shop.Core", "RemotingConfiguration", "System.Runtime.Remoting", "System.Runtime.Remoting.RemotingConfiguration"),
    ("Shop.Core", "CreateDomain", "System", "System.AppDomain.CreateDomain"),
    ("Shop.Core", "Abort", "System.Threading", "System.Threading.Thread.Abort"),
    ("Shop.Core", "ComImport", "System.Runtime.InteropServices", "System.Runtime.InteropServices.ComImportAttribute"),
    ("Shop.Core", "Registry", "Microsoft.Win32", "Microsoft.Win32.Registry"),
    ("Shop.Core", "SqlCommand", "System.Data.SqlClient", "System.Data.SqlClient.SqlCommand"),
    ("Shop.Web", "Page", "System.Web.UI", "System.Web.UI.Page"),
    ("Shop.Web", "MapPath", "System.Web", "System.Web.HttpServerUtility.MapPath"),
    ("Shop.Services", "ServiceContract", "System.ServiceModel", "System.ServiceModel.ServiceContractAttribute"),
    ("Shop.Billing", "BinaryFormatter", "System.Runtime.Serialization.Formatters.Binary", "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter"),
    ("Shop.Billing", "HttpContext", "System.Web", "System.Web.HttpContext"),
    ("Shop.Billing", "PaymentGatewayBase", "Vendor.Payments", "Vendor.Payments.PaymentGatewayBase"),
];

foreach (var mode in new[] { "none", "runtime", "framework" })
{
    Console.WriteLine($"\n## references: {mode}");
    var built = new Dictionary<string, CSharpCompilation>();
    var totals = new Dictionary<string, int>();
    foreach (var name in new[] { "Shop.Core", "Shop.Web", "Shop.Services", "Shop.Billing" })
    {
        var dir = Path.Combine(estate, name);
        var xml = XDocument.Load(Path.Combine(dir, name + ".csproj")); // DTDs are prohibited by default
        var ns = xml.Root!.Name.Namespace;
        var version = xml.Descendants(ns + "TargetFrameworkVersion").Single().Value;
        var trees = xml.Descendants(ns + "Compile").Select(e => Path.Combine(dir, e.Attribute("Include")!.Value))
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f)).ToList();

        var references = new List<MetadataReference>();
        var missing = new List<string>();
        var wanted = xml.Descendants(ns + "Reference").Select(e => e.Attribute("Include")!.Value.Split(',')[0]).Prepend("mscorlib").ToList();
        if (mode == "runtime")
        {
            var tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
            references.AddRange(tpa.Split(Path.PathSeparator)
                .Where(p => Path.GetFileName(p).StartsWith("System") || Path.GetFileName(p) is "mscorlib.dll" or "netstandard.dll" || Path.GetFileName(p).StartsWith("Microsoft.Win32"))
                .Select(p => MetadataReference.CreateFromFile(p)));
        }
        if (mode == "framework")
        {
            var moniker = "net" + version.TrimStart('v').Replace(".", "");
            var root = Path.Combine(packages, "microsoft.netframework.referenceassemblies." + moniker);
            foreach (var wantedName in wanted)
            {
                var hit = Directory.Exists(root) ? Directory.EnumerateFiles(root, wantedName + ".dll", SearchOption.AllDirectories).FirstOrDefault() : null;
                if (hit is null) missing.Add(wantedName); else references.Add(MetadataReference.CreateFromFile(hit));
            }
        }
        foreach (var p in xml.Descendants(ns + "ProjectReference"))
            references.Add(built[Path.GetFileNameWithoutExtension(p.Attribute("Include")!.Value.Replace('\\', '/'))].ToMetadataReference());

        var compilation = CSharpCompilation.Create(name, trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        built[name] = compilation;

        var resolved = 0; var unresolved = 0;
        var seen = new List<(string Name, string? Full, SyntaxNode Node)>();
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (node.Ancestors().Any(a => a is UsingDirectiveSyntax or BaseNamespaceDeclarationSyntax && !node.Ancestors().OfType<MemberDeclarationSyntax>().Any(m => m is BaseTypeDeclarationSyntax))) continue;
                var info = model.GetSymbolInfo(node);
                var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                if (symbol is IErrorTypeSymbol) symbol = null;
                if (symbol is null) { unresolved++; seen.Add((node.Identifier.Text, null, node)); continue; }
                resolved++;
                var full = symbol switch
                {
                    IMethodSymbol { MethodKind: MethodKind.Constructor } c => c.ContainingType.ToDisplayString(),
                    INamedTypeSymbol t => t.ToDisplayString(),
                    { ContainingType: { } owner } => owner.ToDisplayString() + "." + symbol.Name,
                    _ => symbol.ToDisplayString(),
                };
                seen.Add((node.Identifier.Text, full, node));
            }
        }
        totals["resolved"] = totals.GetValueOrDefault("resolved") + resolved;
        totals["unresolved"] = totals.GetValueOrDefault("unresolved") + unresolved;
        var errors = compilation.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
        Console.WriteLine($"{name} ({version}): names resolved {resolved}, unresolved {unresolved}, compile errors {errors}{(missing.Count > 0 ? ", missing " + string.Join(", ", missing) : "")}");

        foreach (var e in expected.Where(e => e.Project == name))
        {
            var hits = seen.Where(s => s.Name == e.Name).ToList();
            var result =
                hits.Any(h => h.Full == e.Expected) ? "resolved"
                : hits.Any(h => h.Full is null && h.Node.SyntaxTree.GetCompilationUnitRoot().Usings.Any(u => u.Name?.ToString() == e.Namespace)) ? "inferred"
                : hits.Any(h => h.Full is null) ? "name-only"
                : "missed";
            Console.WriteLine($"    {result,-9} {e.Expected}");
            totals[result] = totals.GetValueOrDefault(result) + 1;
        }
    }
    Console.WriteLine("TOTAL " + string.Join(", ", totals.Select(t => $"{t.Key}={t.Value}")));
}
