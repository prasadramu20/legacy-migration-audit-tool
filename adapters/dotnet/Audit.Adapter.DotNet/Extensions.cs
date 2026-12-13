using System.Reflection;
using Audit.Schema;
using Diagnostic = Audit.Schema.Diagnostic;
using Microsoft.CodeAnalysis;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Audit.Adapter.DotNet;

/// <summary>
/// Code an add-on pack runs while the adapter reads the estate, to record what the core does not. One instance
/// serves one scan: it sees every source file first, then every compiled method,
/// and is then told that all of it has been read.
/// </summary>
public interface IDotNetExtension
{
    void Source(SyntaxTree tree, SemanticModel model, ISourceContext context);

    /// <summary>Called for each method with a body, including the ones the compiler wrote for lambdas and async.</summary>
    void Method(MethodDefinition method, IMethodContext context);

    /// <summary>Called once, after all code has been read: for what can only be told from the whole estate.</summary>
    void Complete(IEstateContext context) { }
}

public interface IEstateContext
{
    IExtensionGraph Graph { get; }

    /// <summary>
    /// The files matching a pattern that the audit does not leave out, each with the path evidence names it by.
    /// </summary>
    IEnumerable<(string FullPath, string File)> Files(string pattern);

    /// <summary>Reports something that could not be read.</summary>
    void Warn(string file, string message);
}

/// <summary>What an extension may add to the graph.</summary>
public interface IExtensionGraph
{
    string Node(NodeType type, string id, string name, Evidence evidence);
    void Edge(EdgeType type, string from, string to, Evidence evidence);

    /// <summary>Records that code has a construct.</summary>
    void Has(string owner, string construct, Evidence evidence);
}

public interface ISourceContext
{
    IExtensionGraph Graph { get; }

    /// <summary>The node the core records this code against: its method, else its type, else the module.</summary>
    string Owner(SyntaxNode node);

    Evidence At(Location location);
}

public interface IMethodContext
{
    IExtensionGraph Graph { get; }

    /// <summary>The node the core records this method against.</summary>
    string Owner { get; }

    /// <summary>The node of the type that holds it.</summary>
    string Type { get; }

    /// <summary>Where an instruction is, with its line where symbols give one.</summary>
    Evidence At(Instruction instruction);
}

public static class Extensions
{
    /// <summary>
    /// The extensions in Audit.Extract.*.dll, one folder per pack. The DLLs are run, so the folder is one the
    /// user controls, never the audited one.
    /// </summary>
    /// <exception cref="InvalidDataException">A pack cannot be loaded.</exception>
    public static IReadOnlyList<IDotNetExtension> Load(string? folder)
    {
        var found = new List<IDotNetExtension>();
        if (folder is null || !Directory.Exists(folder)) return found;

        foreach (var file in Directory.EnumerateDirectories(Path.GetFullPath(folder)).Order(StringComparer.Ordinal)
            .SelectMany(pack => Directory.EnumerateFiles(pack, "Audit.Extract.*.dll").Order(StringComparer.Ordinal)))
        {
            try
            {
                found.AddRange(Assembly.LoadFrom(file).GetExportedTypes()
                    .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IDotNetExtension).IsAssignableFrom(t))
                    .OrderBy(t => t.FullName, StringComparer.Ordinal)
                    .Select(t => (IDotNetExtension)Activator.CreateInstance(t)!));
            }
            catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or ReflectionTypeLoadException or MissingMethodException)
            {
                throw new InvalidDataException($"Add-on could not be loaded: {file}. Rebuild it against this version. {e.Message}", e);
            }
        }

        return found;
    }
}

sealed class EstateContext(string root, AuditConfig config, IExtensionGraph graph, List<Diagnostic> diagnostics) : IEstateContext
{
    public IExtensionGraph Graph => graph;

    public IEnumerable<(string FullPath, string File)> Files(string pattern) =>
        Discovery.Files(root, pattern).Select(p => (FullPath: p, File: Discovery.Relative(root, p)))
            .Where(f => !config.Excludes(f.File)).OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase);

    public void Warn(string file, string message) => diagnostics.Add(new Diagnostic("warning", file, message));
}

/// <summary>The extensions of one scan. One that fails is reported and does not stop the audit.</summary>
sealed class Extending(IReadOnlyList<IDotNetExtension> extensions, List<Diagnostic> diagnostics)
{
    readonly HashSet<IDotNetExtension> _failed = [];

    public bool Any => extensions.Count > 0;

    public void Run(string unit, Action<IDotNetExtension> call)
    {
        foreach (var extension in extensions)
        {
            try { call(extension); }
            catch (Exception e)
            {
                if (_failed.Add(extension))
                    diagnostics.Add(new Diagnostic("error", unit,
                        $"The add-on {extension.GetType().Assembly.GetName().Name} failed, so what it records is incomplete: {e.Message}"));
            }
        }
    }
}
