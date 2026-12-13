using System.Data.Common;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Audit.Schema;

namespace Audit.Adapter.DotNet;

/// <summary>
/// Configuration, markup and package lists. Only names and a fixed set of attributes are kept:
/// no connection string, application setting value or password is ever written to the graph.
/// </summary>
static partial class ConfigExtractor
{
    /// <returns>The number of files that could not be read.</returns>
    public static int Extract(
        string root, AuditConfig config, IReadOnlyDictionary<string, ProjectFile> projects, ModuleKeys keys,
        GraphBuilder graph, List<Diagnostic> diagnostics)
    {
        var failed = 0;

        // The project whose folder holds a file, nearest first. Without one it belongs to the root.
        var folders = projects.Values.GroupBy(p => Path.GetDirectoryName(p.Path)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        (string Id, string Assembly) Owner(string path)
        {
            for (var folder = Path.GetDirectoryName(path); folder is not null && folder.Length >= root.Length; folder = Path.GetDirectoryName(folder))
                if (folders.TryGetValue(folder, out var project))
                    return (GraphBuilder.ModuleId(keys.Of(project).Key), keys.Of(project).Key);

            var repo = graph.Node(NodeType.Repo, Identity.NodeId(NodeType.Repo, "."), Path.GetFileName(root),
                new Evidence(".", 0, 0, Confidence.Source));
            return (repo, "");
        }

        foreach (var project in projects.Values)
            foreach (var (id, version) in project.Packages)
                Package(graph, GraphBuilder.ModuleId(keys.Of(project).Key), id, version, "project file",
                    new Evidence(Discovery.Relative(root, project.Path), 1, 1, Confidence.Source));

        foreach (var path in Discovery.Files(root, "*").Order(StringComparer.OrdinalIgnoreCase))
        {
            var file = Discovery.Relative(root, path);
            if (config.Excludes(file)) continue;

            var name = Path.GetFileName(path).ToLowerInvariant();
            var extension = Path.GetExtension(name);
            try
            {
                if (name is "web.config" or "app.config" || name.EndsWith(".exe.config") || name.EndsWith(".dll.config"))
                    Configuration(graph, Owner(path).Id, Load(path), file);
                else if (name == "packages.config")
                {
                    var owner = Owner(path).Id;
                    foreach (var package in Load(path).Root!.Elements("package"))
                        if (package.Attribute("id")?.Value is { } id)
                            Package(graph, owner, id, package.Attribute("version")?.Value ?? "unknown", "packages.config", At(file, package));
                }
                else if (extension is ".aspx" or ".ascx" or ".master" or ".asmx" or ".svc" or ".ashx")
                    Markup(graph, Owner(path), path, file);
            }
            catch (XmlException e)
            {
                // The parser's message can quote the file, and the file can hold secrets.
                failed++;
                diagnostics.Add(new Diagnostic("error", file, $"Not valid XML at line {e.LineNumber}; not analysed."));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed++;
                diagnostics.Add(new Diagnostic("error", file, $"Not analysed: {e.Message}"));
            }
        }

        return failed;
    }

    static XDocument Load(string path)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(path, settings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    static Evidence At(string file, XObject element)
    {
        var line = (IXmlLineInfo)element;
        return new Evidence(file, line.LineNumber, line.LinePosition, Confidence.Source);
    }

    static void Package(GraphBuilder graph, string owner, string id, string version, string source, Evidence at)
    {
        var node = graph.Node(NodeType.Package, Identity.NodeId(NodeType.Package, "nuget", id.ToLowerInvariant(), version), id, at,
            (Props.Version, version), (Props.Source, source));
        graph.Edge(EdgeType.DependsOn, owner, node, at);
    }

    static void Configuration(GraphBuilder graph, string owner, XDocument xml, string file)
    {
        // Sections can sit directly under the root or inside <location> elements.
        IEnumerable<XElement> Sections(string name) => xml.Root!.DescendantsAndSelf().Where(e => e.Name.LocalName == name);

        void Setting(XElement element, string path, string? key, bool secret, params (string, string)[] values)
        {
            var name = key is null ? path : $"{path} {key}";
            var props = new List<(string, string)>(values) { (Props.Element, path) };
            if (secret) props.Add((Props.ContainsSecret, "true"));
            var id = graph.Node(NodeType.Setting, Identity.NodeId(NodeType.Setting, owner, file.ToLowerInvariant(), name), name,
                At(file, element), [.. props]);
            graph.Edge(EdgeType.Contains, owner, id, At(file, element));
        }

        foreach (var add in Sections("connectionStrings").Elements("add"))
        {
            if (add.Attribute("name")?.Value is not { } name) continue;
            var (database, secret) = Connection(add.Attribute("connectionString")?.Value ?? "");
            var props = new List<(string, string)> { (Props.Provider, add.Attribute("providerName")?.Value ?? "unknown") };
            if (database is not null) props.Add((Props.Database, database));
            if (secret) props.Add((Props.ContainsSecret, "true"));

            var store = graph.Node(NodeType.DataStore, Identity.NodeId(NodeType.DataStore, owner, name), name, At(file, add), [.. props]);
            graph.Edge(EdgeType.DependsOn, owner, store, At(file, add));
            if (secret) Setting(add, "connectionStrings/add", name, true);
        }

        foreach (var add in Sections("appSettings").Elements("add"))
        {
            if (add.Attribute("key")?.Value is not { } key) continue;
            var value = add.Attribute("value")?.Value ?? "";
            if (value.Length > 0 && (SecretName().IsMatch(key) || Connection(value).Secret))
                Setting(add, "appSettings/add", key, true);
        }

        // Attributes with a fixed set of values, safe to keep. One setting per element holds them all.
        void Switches(string path, IEnumerable<XElement> elements, params string[] attributes)
        {
            foreach (var element in elements)
            {
                var values = attributes.Where(a => element.Attribute(a) is not null)
                    .Select(a => (a, element.Attribute(a)!.Value)).ToArray();
                if (values.Length > 0) Setting(element, path, null, false, values);
            }
        }

        IEnumerable<XElement> Web(string section) => Sections("system.web").Elements(section);
        Switches("system.web/compilation", Web("compilation"), "debug");
        Switches("system.web/customErrors", Web("customErrors"), "mode");
        Switches("system.web/sessionState", Web("sessionState"), "mode", "cookieless");
        Switches("system.web/authentication", Web("authentication"), "mode");
        Switches("system.web/authentication/forms", Web("authentication").Elements("forms"), "requireSSL", "cookieless");
        Switches("system.web/trust", Web("trust"), "level");
        Switches("system.web/pages", Web("pages"), "validateRequest", "enableViewStateMac", "enableEventValidation", "viewStateEncryptionMode");
        Switches("system.web/httpRuntime", Web("httpRuntime"), "requestValidationMode", "enableHeaderChecking");
        Switches("system.web/httpCookies", Web("httpCookies"), "requireSSL", "httpOnlyCookies");
        Switches("system.web/trace", Web("trace"), "enabled");
        Switches("system.webServer/directoryBrowse", Sections("system.webServer").Elements("directoryBrowse"), "enabled");

        foreach (var (parent, section) in new[] { ("system.web", "httpModules"), ("system.web", "httpHandlers"), ("system.webServer", "modules"), ("system.webServer", "handlers") })
            foreach (var add in Sections(parent).Elements(section).Elements("add"))
                Setting(add, $"{parent}/{section}", add.Attribute("name")?.Value ?? add.Attribute("type")?.Value, false,
                    ("type", add.Attribute("type")?.Value ?? ""));

        foreach (var machineKey in Sections("system.web").Elements("machineKey"))
            Setting(machineKey, "system.web/machineKey", null,
                new[] { "validationKey", "decryptionKey" }.Any(a => machineKey.Attribute(a)?.Value is { } v && !v.StartsWith("AutoGenerate")),
                [.. new[] { "validation", "decryption" }.Where(a => machineKey.Attribute(a) is not null)
                    .Select(a => (a, machineKey.Attribute(a)!.Value))]);

        foreach (var identity in Sections("system.web").Elements("identity"))
            Setting(identity, "system.web/identity", null, identity.Attribute("password") is not null,
                ("impersonate", identity.Attribute("impersonate")?.Value ?? "false"));

        foreach (var remoting in Sections("system.runtime.remoting"))
            Setting(remoting, "system.runtime.remoting", null, false);

        foreach (var service in Sections("system.serviceModel").Elements("services").Elements("service"))
        {
            if (service.Attribute("name")?.Value is not { } name) continue;
            Setting(service, "system.serviceModel/services/service", name, false);
            foreach (var endpoint in service.Elements("endpoint"))
            {
                var binding = endpoint.Attribute("binding")?.Value ?? "";
                var contract = endpoint.Attribute("contract")?.Value ?? "";
                Setting(endpoint, "system.serviceModel/services/service/endpoint", $"{name} {contract} {binding}", false,
                    ("binding", binding), ("contract", contract));
            }
        }
    }

    /// <summary>The database name, and whether there is a password. Nothing else leaves this method.</summary>
    static (string? Database, bool Secret) Connection(string text)
    {
        try
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = text };

            // Entity Framework nests the real connection string inside its own.
            if (builder.TryGetValue("provider connection string", out var inner) && inner is string nested)
                return Connection(nested);

            var database = new[] { "Initial Catalog", "Database" }
                .Select(k => builder.TryGetValue(k, out var v) ? v as string : null)
                .FirstOrDefault(v => v is not null);
            var secret = new[] { "Password", "Pwd", "AccountKey", "SharedAccessKey" }
                .Any(k => builder.TryGetValue(k, out var v) && v is string { Length: > 0 });
            return (database, secret);
        }
        catch (ArgumentException)
        {
            // Not in connection string form. Look for a password anyway.
            return (null, SecretInText().IsMatch(text));
        }
    }

    static void Markup(GraphBuilder graph, (string Id, string Assembly) owner, string path, string file)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var protocol = extension switch
        {
            ".aspx" => "webforms",
            ".ascx" => "webforms-control",
            ".master" => "webforms-master",
            ".asmx" => "asmx",
            ".ashx" => "ashx",
            _ => "wcf",
        };

        var text = File.ReadAllText(path);
        var directive = Directive().Match(text);
        var named = ClassAttribute().Match(directive.Value);
        var line = directive.Success ? text.AsSpan(0, directive.Index).Count('\n') + 1 : 1;
        var at = new Evidence(file, line, 1, Confidence.Source);

        var endpoint = graph.Node(NodeType.Endpoint, Identity.NodeId(NodeType.Endpoint, owner.Id, file.ToLowerInvariant()), file, at,
            (Props.Protocol, protocol), (Props.Route, file));

        // A control or master page is part of pages, not an entry point of its own.
        if (extension is ".ascx" or ".master") { graph.Edge(EdgeType.Contains, owner.Id, endpoint, at); return; }

        var type = named.Success ? Names.TypeId(owner.Assembly, named.Groups[1].Value.Split(',')[0].Trim()) : null;
        graph.Edge(EdgeType.Exposes, type is not null && graph.FromSource(type) ? type : owner.Id, endpoint, at);
    }

    [GeneratedRegex(@"password|passwd|pwd|secret|token|api[-_.]?key|account[-_.]?key|private[-_.]?key", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"(password|pwd)\s*=\s*[^;\s]", RegexOptions.IgnoreCase)]
    private static partial Regex SecretInText();

    [GeneratedRegex(@"<%@.*?%>", RegexOptions.Singleline)]
    private static partial Regex Directive();

    [GeneratedRegex(@"\b(?:Inherits|Class|Service)\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ClassAttribute();
}
