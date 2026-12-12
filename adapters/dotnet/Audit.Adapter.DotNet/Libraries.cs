using Audit.Schema;

namespace Audit.Adapter.DotNet;

/// <summary>
/// Which DLLs are other people's, and the libraries a project refers to by path. A DLL without source
/// is often the estate's own code, so being a DLL is never the reason: it has to be a well known
/// library, or lie in a library folder and not be named like the projects around it.
/// </summary>
static class Libraries
{
    static readonly string[] Folders =
        ["lib", "libs", "library", "libraries", "vendor", "vendors", "thirdparty", "third-party", "third_party", "3rdparty",
         "external", "externals", "dependencies", "packages"];

    /// <summary>A name matches itself and anything under it, as xunit matches xunit.extensions.</summary>
    static readonly string[] WellKnown =
        ["Newtonsoft.Json", "xunit", "nunit", "Moq", "Rhino.Mocks", "log4net", "NLog", "Serilog", "Common.Logging", "Elmah",
         "EntityFramework", "NHibernate", "Dapper", "Castle", "Autofac", "Ninject", "StructureMap", "AutoMapper", "RestSharp",
         "ICSharpCode.SharpZipLib", "Ionic.Zip", "itextsharp", "EPPlus", "NPOI", "Quartz", "AjaxControlToolkit", "Antlr3.Runtime",
         "WebGrease", "Telerik", "DevExpress", "Infragistics", "CrystalDecisions", "MySql.Data", "Npgsql",
         "Oracle.DataAccess", "Oracle.ManagedDataAccess"];

    /// <returns>Why a DLL is taken to be a third-party library, or null for the estate's own code.</returns>
    public static string? ThirdParty(string name, string file, AuditConfig config, ModuleKeys keys)
    {
        if (keys.IsProject(name) || config.IsFirstParty(file)) return null;
        if (config.IsThirdParty(file)) return "listed under thirdParty";
        if (WellKnown.Any(w => name.Equals(w, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(w + ".", StringComparison.OrdinalIgnoreCase))) return "a well known library";

        if (!file.Split('/')[..^1].Any(f => Folders.Contains(f, StringComparer.OrdinalIgnoreCase))) return null;

        // Shop.Common.dll beside Shop.Web is the estate's own, wherever it is kept.
        var first = name.Split('.')[0];
        return keys.Assemblies.Any(a => a.Split('.')[0].Equals(first, StringComparison.OrdinalIgnoreCase)) ? null : "kept in a library folder";
    }

    public static string Add(GraphBuilder graph, string name, string version, string source, Evidence at, string? framework = null)
    {
        var props = new List<(string, string)> { (Props.Version, version), (Props.Kind, Props.Library), (Props.Source, source) };
        if (framework is not null) props.Add((Props.TargetFramework, framework));
        return graph.Node(NodeType.Package, Identity.NodeId(NodeType.Package, "dll", name.ToLowerInvariant(), version), name, at, [.. props]);
    }

    /// <summary>References by path to DLLs that were not read, and that no package list already names.</summary>
    public static void FromProjects(
        string root, IReadOnlyDictionary<string, ProjectFile> projects, ModuleKeys keys, IReadOnlySet<string> read, GraphBuilder graph)
    {
        foreach (var project in projects.Values)
        {
            var module = GraphBuilder.ModuleId(keys.Of(project).Key);
            var at = new Evidence(Discovery.Relative(root, project.Path), 1, 1, Confidence.Source);

            foreach (var hint in project.HintPaths)
            {
                var name = Path.GetFileNameWithoutExtension(hint);
                if (keys.IsProject(name) || read.Contains(name) || IsFramework(name)) continue;

                var path = hint.Replace('\\', '/');
                if (graph.Packages(module).Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || path.Contains($"/packages/{p}.", StringComparison.OrdinalIgnoreCase))) continue;

                graph.Edge(EdgeType.DependsOn, module, Add(graph, name, "unknown", "referenced by path, not read", at), at);
            }
        }
    }

    static bool IsFramework(string name) => name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
}
